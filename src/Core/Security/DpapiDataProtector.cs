using System;
using System.Security.Cryptography;
using System.Text;

namespace DeskDot.Core.Security;

public interface IDataProtector
{
    string ProtectText(string plaintext);

    bool TryUnprotectText(string protectedBase64, out string plaintext);

    byte[] ProtectBytes(ReadOnlySpan<byte> plaintext);

    bool TryUnprotectBytes(ReadOnlySpan<byte> protectedData, out byte[] plaintext);
}

public sealed class DpapiDataProtector : IDataProtector
{
    private static readonly byte[] s_entropy = "DeskDot.Clipboard.v1"u8.ToArray();

    public string ProtectText(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        byte[] bytes = Encoding.UTF8.GetBytes(plaintext);
        byte[] protectedBytes = ProtectBytes(bytes);
        return Convert.ToBase64String(protectedBytes);
    }

    public bool TryUnprotectText(string protectedBase64, out string plaintext)
    {
        plaintext = string.Empty;
        if (string.IsNullOrWhiteSpace(protectedBase64))
        {
            return false;
        }

        try
        {
            byte[] encrypted = Convert.FromBase64String(protectedBase64);
            if (!TryUnprotectBytes(encrypted, out byte[] raw))
            {
                return false;
            }

            plaintext = Encoding.UTF8.GetString(raw);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public byte[] ProtectBytes(ReadOnlySpan<byte> plaintext)
    {
        return ProtectedData.Protect(plaintext.ToArray(), s_entropy, DataProtectionScope.CurrentUser);
    }

    public bool TryUnprotectBytes(ReadOnlySpan<byte> protectedData, out byte[] plaintext)
    {
        plaintext = [];
        if (protectedData.IsEmpty)
        {
            return false;
        }

        try
        {
            plaintext = ProtectedData.Unprotect(protectedData.ToArray(), s_entropy, DataProtectionScope.CurrentUser);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
