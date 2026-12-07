using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DeskDot.Core.Models;
using MediaColor = System.Windows.Media.Color;

namespace DeskDot.App.Themes;

public sealed record ThemePalette(
    MediaColor NotchBackground,
    MediaColor Surface,
    MediaColor CardBackground,
    MediaColor TextPrimary,
    MediaColor TextSecondary,
    MediaColor Outline,
    MediaColor HoverOverlay,
    MediaColor PillDotIdle,
    bool IsLight);

public static class ThemeManager
{
    public static ThemePalette GetPalette(ThemePreset preset) => preset switch
    {
        ThemePreset.Black => new ThemePalette(
            NotchBackground: ParseColor("#F507080B"),
            Surface: ParseColor("#FF101319"),
            CardBackground: ParseColor("#FF181C25"),
            TextPrimary: ParseColor("#FFF8FAFC"),
            TextSecondary: ParseColor("#FF94A3B8"),
            Outline: ParseColor("#FF2A313F"),
            HoverOverlay: ParseColor("#26FFFFFF"),
            PillDotIdle: ParseColor("#FF22C55E"),
            IsLight: false),

        ThemePreset.WarmDark => new ThemePalette(
            NotchBackground: ParseColor("#F5141110"),
            Surface: ParseColor("#FF1E1917"),
            CardBackground: ParseColor("#FF28211E"),
            TextPrimary: ParseColor("#FFFAF5F0"),
            TextSecondary: ParseColor("#FFB8ACA3"),
            Outline: ParseColor("#FF423732"),
            HoverOverlay: ParseColor("#24FDE8D7"),
            PillDotIdle: ParseColor("#FF4ADE80"),
            IsLight: false),

        ThemePreset.Vivid => new ThemePalette(
            NotchBackground: ParseColor("#F50B1026"),
            Surface: ParseColor("#FF131B3E"),
            CardBackground: ParseColor("#FF1B2654"),
            TextPrimary: ParseColor("#FFF8FAFC"),
            TextSecondary: ParseColor("#FFA5B4FC"),
            Outline: ParseColor("#FF3B4B96"),
            HoverOverlay: ParseColor("#2A818CF8"),
            PillDotIdle: ParseColor("#FF2DD4BF"),
            IsLight: false),

        ThemePreset.Light => new ThemePalette(
            NotchBackground: ParseColor("#F5F4F7FB"),
            Surface: ParseColor("#FFFFFFFF"),
            CardBackground: ParseColor("#FFE9EEF6"),
            TextPrimary: ParseColor("#FF0F172A"),
            TextSecondary: ParseColor("#FF475569"),
            Outline: ParseColor("#FFCBD5E1"),
            HoverOverlay: ParseColor("#180F172A"),
            PillDotIdle: ParseColor("#FF16A34A"),
            IsLight: true),

        _ => GetPalette(ThemePreset.Black),
    };

    public static void Apply(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        ResourceDictionary? resources = System.Windows.Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        ThemePalette palette = GetPalette(settings.Theme);
        MediaColor accent = TryParseHexColor(settings.AccentColorHex, out MediaColor parsedAccent)
            ? parsedAccent
            : ParseColor("#FF38BDF8");

        MediaColor accentSoft = MediaColor.FromArgb(0x2E, accent.R, accent.G, accent.B);
        MediaColor pausedColor = ParseColor("#FFF59E0B");

        resources["NotchBackgroundBrush"] = FreezeBrush(palette.NotchBackground);
        resources["NotchSurfaceBrush"] = FreezeBrush(palette.Surface);
        resources["NotchCardBrush"] = FreezeBrush(palette.CardBackground);
        resources["NotchTextPrimaryBrush"] = FreezeBrush(palette.TextPrimary);
        resources["NotchTextSecondaryBrush"] = FreezeBrush(palette.TextSecondary);
        resources["NotchOutlineBrush"] = settings.ShowOutline
            ? FreezeBrush(palette.Outline)
            : FreezeBrush(Colors.Transparent);
        resources["NotchOutlineThickness"] = settings.ShowOutline ? settings.OutlineThickness : 0.0;
        resources["NotchHoverBrush"] = FreezeBrush(palette.HoverOverlay);
        resources["NotchAccentBrush"] = FreezeBrush(accent);
        resources["NotchAccentSoftBrush"] = FreezeBrush(accentSoft);
        resources["NotchActiveDotBrush"] = FreezeBrush(palette.PillDotIdle);
        resources["NotchPausedDotBrush"] = FreezeBrush(pausedColor);
    }

    public static bool TryParseHexColor(string? hex, out MediaColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        string trimmed = hex.Trim();
        if (trimmed.StartsWith('#'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.Length == 6 &&
            byte.TryParse(trimmed.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(trimmed.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(trimmed.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            color = MediaColor.FromRgb(r, g, b);
            return true;
        }

        if (trimmed.Length == 8 &&
            byte.TryParse(trimmed.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a) &&
            byte.TryParse(trimmed.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r8) &&
            byte.TryParse(trimmed.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g8) &&
            byte.TryParse(trimmed.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b8))
        {
            color = MediaColor.FromArgb(a, r8, g8, b8);
            return true;
        }

        return false;
    }

    private static MediaColor ParseColor(string argbHex)
    {
        TryParseHexColor(argbHex, out MediaColor color);
        return color;
    }

    private static SolidColorBrush FreezeBrush(MediaColor color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }
}
