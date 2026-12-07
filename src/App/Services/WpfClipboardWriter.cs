using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using DeskDot.Core.Engine;
using DeskDot.Core.Modules;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDataObject = System.Windows.DataObject;

namespace DeskDot.App.Services;

public sealed class WpfClipboardWriter : IClipboardWriter
{
    public bool TrySetClipboard(ClipboardHistoryItemViewModel item, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(item);
        errorMessage = null;

        try
        {
            if (!TryBuildDataObject(item, out WpfDataObject? dataObject, out errorMessage) || dataObject is null)
            {
                return false;
            }

            WpfClipboard.SetDataObject(dataObject, copy: true);
            return true;
        }
        catch (ExternalException ex)
        {
            errorMessage = $"Windows clipboard is busy: {ex.Message}";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public static bool TryBuildDataObject(
        ClipboardHistoryItemViewModel item,
        out WpfDataObject? dataObject,
        out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(item);
        dataObject = null;
        errorMessage = null;

        switch (item.Kind)
        {
            case ClipboardPayloadKind.FileDrop:
            {
                StringCollection files = [];
                foreach (string path in item.FilePaths)
                {
                    if (File.Exists(path) || Directory.Exists(path))
                    {
                        files.Add(path);
                    }
                }

                if (files.Count == 0)
                {
                    errorMessage = "Referenced file(s) no longer exist on disk.";
                    return false;
                }

                WpfDataObject obj = new();
                obj.SetFileDropList(files);
                dataObject = obj;
                return true;
            }

            case ClipboardPayloadKind.Image:
            {
                if (item.ImageBytes is not { Length: > 0 })
                {
                    errorMessage = "Image payload is empty.";
                    return false;
                }

                BitmapSource? bitmap = DecodeBitmapSource(item.ImageBytes);
                if (bitmap is null)
                {
                    errorMessage = "Unable to decode stored image payload.";
                    return false;
                }

                WpfDataObject obj = new();
                obj.SetImage(bitmap);
                dataObject = obj;
                return true;
            }

            default:
            {
                if (string.IsNullOrEmpty(item.TextContent))
                {
                    errorMessage = "Text payload is empty.";
                    return false;
                }

                WpfDataObject obj = new();
                obj.SetData(WpfDataFormats.UnicodeText, item.TextContent);
                dataObject = obj;
                return true;
            }
        }
    }

    public static BitmapSource? DecodeBitmapSource(byte[] imageBytes)
    {
        try
        {
            using MemoryStream ms = new(imageBytes, writable: false);
            BitmapDecoder decoder = BitmapDecoder.Create(
                ms,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);

            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            BitmapFrame frame = decoder.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException)
        {
            return null;
        }
    }
}
