using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace DeskDot.Platform.Startup;

public sealed class StartupRegistryService
{
    private const string RunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DeskDot";

    public bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunSubKeyPath, writable: false);
            if (key?.GetValue(ValueName) is not string configuredValue || string.IsNullOrWhiteSpace(configuredValue))
            {
                return false;
            }

            string? processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
            {
                return false;
            }

            string unquoted = configuredValue.Trim().Trim('"');
            return string.Equals(
                Path.GetFullPath(unquoted),
                Path.GetFullPath(processPath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return false;
        }
    }

    public bool TrySetEnabled(bool enabled, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RunSubKeyPath, writable: true);
            if (key is null)
            {
                errorMessage = "Unable to open HKCU startup registry key.";
                return false;
            }

            if (enabled)
            {
                string? processPath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(processPath))
                {
                    errorMessage = "Current executable path is unavailable.";
                    return false;
                }

                key.SetValue(ValueName, $"\"{processPath}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            errorMessage = ex.Message;
            return false;
        }
    }
}
