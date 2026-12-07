using DeskDot.Core.Models;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class HotkeyBindingTests
{
    [Fact]
    public void DefaultBinding_IsCtrlAltSpaceAndValid()
    {
        HotkeyBinding binding = HotkeyBinding.Default;

        Assert.True(binding.IsValid);
        Assert.Equal("Ctrl+Alt+Space", binding.FormatDisplay());
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x20u, "Ctrl+Alt+Space")]
    [InlineData("ctrl+shift+d", HotkeyModifiers.Control | HotkeyModifiers.Shift, (uint)'D', "Ctrl+Shift+D")]
    [InlineData("Win+Alt+F12", HotkeyModifiers.Windows | HotkeyModifiers.Alt, 0x7Bu, "Alt+Win+F12")]
    [InlineData("Alt+0", HotkeyModifiers.Alt, (uint)'0', "Alt+0")]
    public void TryParse_ValidCombinations_ParsesAndFormatsConsistently(
        string input,
        HotkeyModifiers expectedModifiers,
        uint expectedVk,
        string expectedFormatted)
    {
        bool ok = HotkeyBinding.TryParse(input, out HotkeyBinding parsed);

        Assert.True(ok);
        Assert.True(parsed.IsValid);
        Assert.Equal(expectedModifiers, parsed.Modifiers);
        Assert.Equal(expectedVk, parsed.VirtualKey);
        Assert.Equal(expectedFormatted, parsed.FormatDisplay());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Space")]
    [InlineData("A")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+NotAValidKeyName")]
    public void TryParse_InvalidCombinations_ReturnsFalse(string? input)
    {
        bool ok = HotkeyBinding.TryParse(input, out _);

        Assert.False(ok);
    }
}
