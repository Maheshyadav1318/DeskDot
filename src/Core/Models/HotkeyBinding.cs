using System;
using System.Collections.Generic;
using System.Globalization;

namespace DeskDot.Core.Models;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8,
}

public sealed record HotkeyBinding(HotkeyModifiers Modifiers, uint VirtualKey)
{
    public const uint VkSpace = 0x20;

    public static HotkeyBinding Default { get; } = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, VkSpace);

    public bool IsValid =>
        Modifiers != HotkeyModifiers.None &&
        VirtualKey >= 0x08 &&
        VirtualKey <= 0xFE &&
        !IsModifierVirtualKey(VirtualKey);

    public string FormatDisplay()
    {
        List<string> parts = [];
        if (Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(VirtualKeyToName(VirtualKey));
        return string.Join('+', parts);
    }

    public static bool TryParse(string? input, out HotkeyBinding binding)
    {
        binding = Default;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string[] tokens = input.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length < 2)
        {
            return false;
        }

        HotkeyModifiers modifiers = HotkeyModifiers.None;
        uint? key = null;

        foreach (string token in tokens)
        {
            string normalized = token.ToUpperInvariant();
            switch (normalized)
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= HotkeyModifiers.Control;
                    break;
                case "ALT":
                case "MENU":
                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case "SHIFT":
                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case "WIN":
                case "WINDOWS":
                case "LWIN":
                case "RWIN":
                    modifiers |= HotkeyModifiers.Windows;
                    break;
                default:
                    if (key is not null || !TryParseVirtualKey(normalized, out uint parsedKey))
                    {
                        return false;
                    }

                    key = parsedKey;
                    break;
            }
        }

        if (modifiers == HotkeyModifiers.None || key is null)
        {
            return false;
        }

        HotkeyBinding candidate = new(modifiers, key.Value);
        if (!candidate.IsValid)
        {
            return false;
        }

        binding = candidate;
        return true;
    }

    public static bool IsModifierVirtualKey(uint vk) => vk is
        0x10 or 0x11 or 0x12 or
        0x5B or 0x5C or
        0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    public static string VirtualKeyToName(uint vk)
    {
        if (vk is >= 0x41 and <= 0x5A)
        {
            return ((char)vk).ToString();
        }

        if (vk is >= 0x30 and <= 0x39)
        {
            return ((char)vk).ToString();
        }

        if (vk is >= 0x70 and <= 0x87)
        {
            return $"F{vk - 0x6F}";
        }

        return vk switch
        {
            0x20 => "Space",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Esc",
            0x08 => "Backspace",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2D => "Insert",
            0x2E => "Delete",
            0xC0 => "`",
            0xBD => "-",
            0xBB => "=",
            0xDB => "[",
            0xDD => "]",
            0xDC => "\\",
            0xBA => ";",
            0xDE => "'",
            0xBC => ",",
            0xBE => ".",
            0xBF => "/",
            _ => $"0x{vk:X2}",
        };
    }

    private static bool TryParseVirtualKey(string normalizedToken, out uint vk)
    {
        vk = 0;

        if (normalizedToken.Length == 1)
        {
            char c = normalizedToken[0];
            if (c is >= 'A' and <= 'Z')
            {
                vk = c;
                return true;
            }

            if (c is >= '0' and <= '9')
            {
                vk = c;
                return true;
            }
        }

        if (normalizedToken.StartsWith('F') &&
            int.TryParse(normalizedToken.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int fn) &&
            fn is >= 1 and <= 24)
        {
            vk = (uint)(0x6F + fn);
            return true;
        }

        if (normalizedToken.StartsWith("0X", StringComparison.Ordinal) &&
            uint.TryParse(normalizedToken.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hexVk))
        {
            vk = hexVk;
            return true;
        }

        vk = normalizedToken switch
        {
            "SPACE" => 0x20,
            "TAB" => 0x09,
            "ENTER" or "RETURN" => 0x0D,
            "ESC" or "ESCAPE" => 0x1B,
            "BACK" or "BACKSPACE" => 0x08,
            "PAGEUP" or "PRIOR" => 0x21,
            "PAGEDOWN" or "NEXT" => 0x22,
            "END" => 0x23,
            "HOME" => 0x24,
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            "INSERT" => 0x2D,
            "DELETE" => 0x2E,
            "`" or "OEM3" or "OEMTILDE" => 0xC0,
            "-" or "OEMMINUS" => 0xBD,
            "=" or "OEMPLUS" => 0xBB,
            "[" or "OEMOPENBRACKETS" => 0xDB,
            "]" or "OEMCLOSEBRACKETS" => 0xDD,
            "\\" or "OEMPIPE" => 0xDC,
            ";" or "OEMSEMICOLON" => 0xBA,
            "'" or "OEMQUOTES" => 0xDE,
            "," or "OEMCOMMA" => 0xBC,
            "." or "OEMPERIOD" => 0xBE,
            "/" or "OEMQUESTION" => 0xBF,
            _ => 0,
        };

        return vk != 0;
    }
}
