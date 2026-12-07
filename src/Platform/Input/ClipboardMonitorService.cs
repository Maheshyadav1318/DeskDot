using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using DeskDot.Core.Engine;
using DeskDot.Core.Security;
using DeskDot.Platform.Interop;
using DeskDot.Platform.Monitoring;

namespace DeskDot.Platform.Input;

public sealed class ClipboardMonitorService : IDisposable
{
    private const int MaxTextChars = 512 * 1024;
    private const int MaxImageBytes = 10 * 1024 * 1024;
    private const int MaxFileDropEntries = 100;

    private static readonly ConcurrentDictionary<nint, ClipboardMonitorService> s_instances = new();

    private readonly ManualResetEventSlim _readySignal = new(false);
    private readonly object _blocklistLock = new();
    private List<string> _blocklist;
    private Thread? _staThread;
    private nint _hwnd;
    private uint _fmtExcludeMonitor;
    private uint _fmtCanIncludeInHistory;
    private uint _fmtPng;
    private volatile bool _isPaused;
    private bool _disposed;

    public ClipboardMonitorService(IEnumerable<string> initialBlocklist)
    {
        ArgumentNullException.ThrowIfNull(initialBlocklist);
        _blocklist = [.. initialBlocklist];
    }

    public event EventHandler<ClipboardCapturedEvent>? ClipboardCaptured;

    public event EventHandler<string>? ListenerStatusChanged;

    public bool IsPaused
    {
        get => _isPaused;
        set => _isPaused = value;
    }

    public void UpdateBlocklist(IEnumerable<string> blockedProcesses)
    {
        ArgumentNullException.ThrowIfNull(blockedProcesses);
        lock (_blocklistLock)
        {
            _blocklist = [.. blockedProcesses];
        }
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_staThread is not null)
        {
            return;
        }

        _staThread = new Thread(RunMessageLoop)
        {
            IsBackground = true,
            Name = "DeskDot.ClipboardListener",
        };
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.Start();
        _readySignal.Wait(TimeSpan.FromSeconds(3));
    }

    private unsafe void RunMessageLoop()
    {
        string className = $"DeskDotClipboardMsg_{Environment.ProcessId}_{Environment.CurrentManagedThreadId}";
        nint hInstance = Kernel32.GetModuleHandleW(null);

        _fmtExcludeMonitor = User32.RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
        _fmtCanIncludeInHistory = User32.RegisterClipboardFormatW("CanIncludeInClipboardHistory");
        _fmtPng = User32.RegisterClipboardFormatW("PNG");

        fixed (char* classPtr = className)
        {
            Win32WndClassExW wndClass = new()
            {
                cbSize = (uint)sizeof(Win32WndClassExW),
                lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&NativeWndProc,
                hInstance = hInstance,
                lpszClassName = classPtr,
            };

            ushort atom = User32.RegisterClassExW(ref wndClass);
            if (atom == 0)
            {
                ListenerStatusChanged?.Invoke(this, $"Clipboard class registration failed ({Marshal.GetLastPInvokeError()})");
                _readySignal.Set();
                return;
            }

            try
            {
                _hwnd = User32.CreateWindowExW(
                    0,
                    classPtr,
                    classPtr,
                    0,
                    0,
                    0,
                    0,
                    0,
                    User32.HwndMessage,
                    nint.Zero,
                    hInstance,
                    nint.Zero);

                if (_hwnd == nint.Zero)
                {
                    ListenerStatusChanged?.Invoke(this, $"Clipboard message window failed ({Marshal.GetLastPInvokeError()})");
                    _readySignal.Set();
                    return;
                }

                s_instances[_hwnd] = this;

                if (!User32.AddClipboardFormatListener(_hwnd))
                {
                    ListenerStatusChanged?.Invoke(this, $"AddClipboardFormatListener failed ({Marshal.GetLastPInvokeError()})");
                }
                else
                {
                    ListenerStatusChanged?.Invoke(this, "Clipboard listener active");
                }

                _readySignal.Set();

                while (User32.GetMessageW(out Win32Msg msg, nint.Zero, 0, 0) > 0)
                {
                    User32.TranslateMessage(ref msg);
                    User32.DispatchMessageW(ref msg);
                }
            }
            finally
            {
                if (_hwnd != nint.Zero)
                {
                    s_instances.TryRemove(_hwnd, out _);
                    _hwnd = nint.Zero;
                }

                User32.UnregisterClassW(classPtr, hInstance);
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint NativeWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (s_instances.TryGetValue(hwnd, out ClipboardMonitorService? instance))
        {
            if (msg == User32.WmClipboardUpdate)
            {
                instance.OnClipboardUpdated(hwnd);
                return nint.Zero;
            }

            if (msg == User32.WmDestroy)
            {
                User32.RemoveClipboardFormatListener(hwnd);
                User32.PostQuitMessage(0);
                return nint.Zero;
            }
        }

        return User32.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void OnClipboardUpdated(nint listenerHwnd)
    {
        if (_isPaused || _disposed)
        {
            return;
        }

        nint ownerHwnd = User32.GetClipboardOwner();
        if (ownerHwnd == nint.Zero)
        {
            ownerHwnd = User32.GetForegroundWindow();
        }

        string? sourceProcess = ProcessNameResolver.ResolveProcessStem(ownerHwnd);

        // Retry briefly on dedicated STA thread if another app momentarily holds clipboard open.
        bool opened = false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (User32.OpenClipboard(listenerHwnd))
            {
                opened = true;
                break;
            }

            Thread.Sleep(25);
        }

        if (!opened)
        {
            return;
        }

        try
        {
            bool hasExclude = _fmtExcludeMonitor != 0 && User32.IsClipboardFormatAvailable(_fmtExcludeMonitor);
            bool? canIncludeInHistory = ReadCanIncludeInHistoryFlag();

            List<string> blocklistSnapshot;
            lock (_blocklistLock)
            {
                blocklistSnapshot = [.. _blocklist];
            }

            ClipboardCaptureMetadata metadata = new(hasExclude, canIncludeInHistory, sourceProcess);
            if (ClipboardPolicyEvaluator.Evaluate(metadata, blocklistSnapshot) != ClipboardFilterDecision.Allow)
            {
                return;
            }

            ClipboardCapturedEvent? captured = ExtractSupportedPayload(sourceProcess);
            if (captured is not null)
            {
                ClipboardCaptured?.Invoke(this, captured);
            }
        }
        finally
        {
            User32.CloseClipboard();
        }
    }

    private unsafe bool? ReadCanIncludeInHistoryFlag()
    {
        if (_fmtCanIncludeInHistory == 0 || !User32.IsClipboardFormatAvailable(_fmtCanIncludeInHistory))
        {
            return null;
        }

        nint handle = User32.GetClipboardData(_fmtCanIncludeInHistory);
        if (handle == nint.Zero)
        {
            return null;
        }

        nuint size = Kernel32.GlobalSize(handle);
        if (size < 4)
        {
            return null;
        }

        nint ptr = Kernel32.GlobalLock(handle);
        if (ptr == nint.Zero)
        {
            return null;
        }

        try
        {
            int flag = *(int*)ptr;
            return flag != 0;
        }
        finally
        {
            Kernel32.GlobalUnlock(handle);
        }
    }

    private ClipboardCapturedEvent? ExtractSupportedPayload(string? sourceProcess)
    {
        DateTimeOffset nowUtc = DateTimeOffset.UtcNow;

        if (User32.IsClipboardFormatAvailable(User32.CfHDrop))
        {
            IReadOnlyList<string> files = ReadFileDropList();
            if (files.Count > 0)
            {
                return new ClipboardCapturedEvent(
                    ClipboardPayloadKind.FileDrop,
                    TextContent: null,
                    ImagePngBytes: null,
                    FilePaths: files,
                    SourceProcessName: sourceProcess,
                    CapturedAtUtc: nowUtc);
            }
        }

        if (_fmtPng != 0 && User32.IsClipboardFormatAvailable(_fmtPng))
        {
            byte[]? pngBytes = ReadGlobalBytes(_fmtPng, MaxImageBytes);
            if (pngBytes is { Length: > 0 })
            {
                return new ClipboardCapturedEvent(
                    ClipboardPayloadKind.Image,
                    TextContent: null,
                    ImagePngBytes: pngBytes,
                    FilePaths: null,
                    SourceProcessName: sourceProcess,
                    CapturedAtUtc: nowUtc);
            }
        }

        if (User32.IsClipboardFormatAvailable(User32.CfDib))
        {
            byte[]? bmpBytes = ReadDibAsBmpBytes();
            if (bmpBytes is { Length: > 0 })
            {
                return new ClipboardCapturedEvent(
                    ClipboardPayloadKind.Image,
                    TextContent: null,
                    ImagePngBytes: bmpBytes,
                    FilePaths: null,
                    SourceProcessName: sourceProcess,
                    CapturedAtUtc: nowUtc);
            }
        }

        if (User32.IsClipboardFormatAvailable(User32.CfUnicodeText))
        {
            string? text = ReadUnicodeText();
            if (!string.IsNullOrWhiteSpace(text))
            {
                ClipboardPayloadKind kind = IsHttpUrl(text)
                    ? ClipboardPayloadKind.Link
                    : ClipboardPayloadKind.Text;

                return new ClipboardCapturedEvent(
                    kind,
                    TextContent: text,
                    ImagePngBytes: null,
                    FilePaths: null,
                    SourceProcessName: sourceProcess,
                    CapturedAtUtc: nowUtc);
            }
        }

        return null;
    }

    private static string? ReadUnicodeText()
    {
        nint handle = User32.GetClipboardData(User32.CfUnicodeText);
        if (handle == nint.Zero)
        {
            return null;
        }

        nint ptr = Kernel32.GlobalLock(handle);
        if (ptr == nint.Zero)
        {
            return null;
        }

        try
        {
            string? text = Marshal.PtrToStringUni(ptr);
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            return text.Length > MaxTextChars ? text[..MaxTextChars] : text;
        }
        finally
        {
            Kernel32.GlobalUnlock(handle);
        }
    }

    private static unsafe IReadOnlyList<string> ReadFileDropList()
    {
        nint hDrop = User32.GetClipboardData(User32.CfHDrop);
        if (hDrop == nint.Zero)
        {
            return [];
        }

        uint count = Shell32.DragQueryFileW(hDrop, uint.MaxValue, null, 0);
        if (count == 0)
        {
            return [];
        }

        int limit = (int)Math.Min(count, MaxFileDropEntries);
        List<string> files = new(limit);
        char* pathBuffer = stackalloc char[1024];

        for (uint i = 0; i < limit; i++)
        {
            uint len = Shell32.DragQueryFileW(hDrop, i, pathBuffer, 1024);
            if (len > 0 && len < 1024)
            {
                files.Add(new string(pathBuffer, 0, (int)len));
            }
        }

        return files;
    }

    private static unsafe byte[]? ReadGlobalBytes(uint format, int maxSize)
    {
        nint handle = User32.GetClipboardData(format);
        if (handle == nint.Zero)
        {
            return null;
        }

        nuint size = Kernel32.GlobalSize(handle);
        if (size == 0 || size > (nuint)maxSize)
        {
            return null;
        }

        nint ptr = Kernel32.GlobalLock(handle);
        if (ptr == nint.Zero)
        {
            return null;
        }

        try
        {
            byte[] data = new byte[(int)size];
            Marshal.Copy(ptr, data, 0, data.Length);
            return data;
        }
        finally
        {
            Kernel32.GlobalUnlock(handle);
        }
    }

    private static byte[]? ReadDibAsBmpBytes()
    {
        byte[]? dib = ReadGlobalBytes(User32.CfDib, MaxImageBytes);
        if (dib is null || dib.Length < 40)
        {
            return null;
        }

        // Prepend BITMAPFILEHEADER (14 bytes) so WPF BitmapDecoder decodes CF_DIB directly.
        int headerSize = BitConverter.ToInt32(dib, 0);
        if (headerSize < 12 || headerSize > dib.Length)
        {
            return null;
        }

        int colorsUsed = headerSize >= 36 ? BitConverter.ToInt32(dib, 32) : 0;
        ushort bitCount = headerSize >= 16 ? BitConverter.ToUInt16(dib, 14) : (ushort)0;
        if (colorsUsed == 0 && bitCount is > 0 and <= 8)
        {
            colorsUsed = 1 << bitCount;
        }

        int paletteBytes = Math.Max(0, colorsUsed) * 4;
        int pixelOffset = 14 + headerSize + paletteBytes;
        int totalSize = 14 + dib.Length;

        byte[] bmp = new byte[totalSize];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.TryWriteBytes(bmp.AsSpan(2, 4), totalSize);
        BitConverter.TryWriteBytes(bmp.AsSpan(10, 4), pixelOffset);
        Buffer.BlockCopy(dib, 0, bmp, 14, dib.Length);
        return bmp;
    }

    private static bool IsHttpUrl(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Contains('\n', StringComparison.Ordinal) || trimmed.Length > 2048)
        {
            return false;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) &&
               (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hwnd != nint.Zero)
        {
            User32.PostMessageW(_hwnd, User32.WmClose, nint.Zero, nint.Zero);
            User32.PostMessageW(_hwnd, User32.WmDestroy, nint.Zero, nint.Zero);
        }

        if (_staThread is not null && _staThread.IsAlive)
        {
            _staThread.Join(TimeSpan.FromSeconds(2));
        }

        _readySignal.Dispose();
    }
}
