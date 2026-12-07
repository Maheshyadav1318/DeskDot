using System;
using System.ComponentModel;
using System.Diagnostics;
using DeskDot.Core.Modules;

namespace DeskDot.App.Services;

public sealed class ShellExternalUriLauncher : IExternalUriLauncher
{
    public bool TryOpenHttpUri(Uri uri, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(uri);
        errorMessage = null;

        if (!uri.IsAbsoluteUri ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            errorMessage = "Only http:// and https:// links can be opened.";
            return false;
        }

        try
        {
            ProcessStartInfo startInfo = new(uri.AbsoluteUri)
            {
                UseShellExecute = true,
            };
            Process.Start(startInfo);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            errorMessage = $"Failed to open browser: {ex.Message}";
            return false;
        }
    }
}
