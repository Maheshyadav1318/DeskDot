using System;
using DeskDot.Core.Security;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class DpapiDataProtectorTests
{
    [Fact]
    public void ProtectAndUnprotectText_RoundTripsSensitiveString()
    {
        DpapiDataProtector protector = new();
        const string secret = "Line 1 — sensitive clipboard payload 🚀";

        string cipherBase64 = protector.ProtectText(secret);
        Assert.NotEqual(secret, cipherBase64);
        Assert.DoesNotContain("sensitive", cipherBase64, StringComparison.Ordinal);

        bool ok = protector.TryUnprotectText(cipherBase64, out string decrypted);
        Assert.True(ok);
        Assert.Equal(secret, decrypted);
    }

    [Fact]
    public void ProtectAndUnprotectBytes_RoundTripsAndRejectsTamperedPayload()
    {
        DpapiDataProtector protector = new();
        byte[] payload = [1, 2, 3, 4, 5, 6, 7, 8];

        byte[] encrypted = protector.ProtectBytes(payload);
        Assert.True(protector.TryUnprotectBytes(encrypted, out byte[] decrypted));
        Assert.Equal(payload, decrypted);

        encrypted[^1] ^= 0xFF;
        Assert.False(protector.TryUnprotectBytes(encrypted, out _));
        Assert.False(protector.TryUnprotectText("not-valid-base64!!!", out _));
    }
}
