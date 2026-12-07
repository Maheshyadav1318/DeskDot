using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using DeskDot.Core.Modules;

namespace DeskDot.Core.Models;

public sealed partial class LiveActivityPreferences
{
    public bool ClipboardCopied { get; set; } = true;

    public bool ScreenshotSaved { get; set; } = true;

    public bool DeviceConnected { get; set; } = true;

    public bool TimerOrReminderDue { get; set; } = true;

    public bool PowerStateChanged { get; set; } = true;

    public bool MediaTrackChanged { get; set; } = true;
}

public sealed partial class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    // General
    public bool StartWithWindows { get; set; }

    public string? TargetMonitorDeviceName { get; set; }

    public HotkeyBinding Hotkey { get; set; } = HotkeyBinding.Default;

    public bool IsMonitoringPaused { get; set; }

    public bool IsOverlayVisible { get; set; } = true;

    // Notch
    public double CollapsedWidth { get; set; } = 200;

    public double CollapsedHeight { get; set; } = 32;

    public double ExpandedWidth { get; set; } = 640;

    public double ExpandedHeight { get; set; } = 216;

    public int HoverExpandDelayMs { get; set; } = 120;

    public int HoverCollapseDelayMs { get; set; } = 400;

    public int MorphDurationMs { get; set; } = 280;

    public bool AutoHideOnFullscreen { get; set; } = true;

    // Appearance
    public ThemePreset Theme { get; set; } = ThemePreset.Black;

    public bool ShowOutline { get; set; } = true;

    public double OutlineThickness { get; set; } = 1.0;

    public string AccentColorHex { get; set; } = "#38BDF8";

    // Modules
    public Dictionary<string, bool> EnabledModules { get; set; } = CreateDefaultEnabledModules();

    public List<string> ModuleOrder { get; set; } = [.. ModuleCatalog.DefaultOrder];

    // Live Activities
    public LiveActivityPreferences LiveActivities { get; set; } = new();

    // Privacy & Module Settings
    public List<string> ClipboardBlocklist { get; set; } = CreateDefaultClipboardBlocklist();

    public int ClipboardMaxItems { get; set; } = 200;

    public int ClipboardRetentionDays { get; set; } = 30;

    public bool ClearClipboardOnLock { get; set; }

    public string? SelectedWeatherCity { get; set; }

    public double? SelectedWeatherLatitude { get; set; }

    public double? SelectedWeatherLongitude { get; set; }

    public bool WeatherUseFahrenheit { get; set; }

    public List<string> WorldClockTimeZoneIds { get; set; } = [];

    public static AppSettings CreateDefault()
    {
        AppSettings settings = new();
        settings.Normalize();
        return settings;
    }

    public AppSettings Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        StartWithWindows = StartWithWindows,
        TargetMonitorDeviceName = TargetMonitorDeviceName,
        Hotkey = Hotkey,
        IsMonitoringPaused = IsMonitoringPaused,
        IsOverlayVisible = IsOverlayVisible,
        CollapsedWidth = CollapsedWidth,
        CollapsedHeight = CollapsedHeight,
        ExpandedWidth = ExpandedWidth,
        ExpandedHeight = ExpandedHeight,
        HoverExpandDelayMs = HoverExpandDelayMs,
        HoverCollapseDelayMs = HoverCollapseDelayMs,
        MorphDurationMs = MorphDurationMs,
        AutoHideOnFullscreen = AutoHideOnFullscreen,
        Theme = Theme,
        ShowOutline = ShowOutline,
        OutlineThickness = OutlineThickness,
        AccentColorHex = AccentColorHex,
        EnabledModules = new Dictionary<string, bool>(EnabledModules, StringComparer.Ordinal),
        ModuleOrder = [.. ModuleOrder],
        LiveActivities = new LiveActivityPreferences
        {
            ClipboardCopied = LiveActivities.ClipboardCopied,
            ScreenshotSaved = LiveActivities.ScreenshotSaved,
            DeviceConnected = LiveActivities.DeviceConnected,
            TimerOrReminderDue = LiveActivities.TimerOrReminderDue,
            PowerStateChanged = LiveActivities.PowerStateChanged,
            MediaTrackChanged = LiveActivities.MediaTrackChanged,
        },
        ClipboardBlocklist = [.. ClipboardBlocklist],
        ClipboardMaxItems = ClipboardMaxItems,
        ClipboardRetentionDays = ClipboardRetentionDays,
        ClearClipboardOnLock = ClearClipboardOnLock,
        SelectedWeatherCity = SelectedWeatherCity,
        SelectedWeatherLatitude = SelectedWeatherLatitude,
        SelectedWeatherLongitude = SelectedWeatherLongitude,
        WeatherUseFahrenheit = WeatherUseFahrenheit,
        WorldClockTimeZoneIds = [.. WorldClockTimeZoneIds],
    };

    public void Normalize()
    {
        SchemaVersion = 1;
        CollapsedWidth = Math.Clamp(double.IsFinite(CollapsedWidth) ? CollapsedWidth : 200, 140, 360);
        CollapsedHeight = Math.Clamp(double.IsFinite(CollapsedHeight) ? CollapsedHeight : 32, 24, 48);
        ExpandedWidth = Math.Clamp(double.IsFinite(ExpandedWidth) ? ExpandedWidth : 640, 480, 920);
        ExpandedHeight = Math.Clamp(double.IsFinite(ExpandedHeight) ? ExpandedHeight : 216, 160, 420);

        HoverExpandDelayMs = Math.Clamp(HoverExpandDelayMs, 0, 1000);
        HoverCollapseDelayMs = Math.Clamp(HoverCollapseDelayMs, 100, 2000);
        MorphDurationMs = Math.Clamp(MorphDurationMs, 150, 500);
        OutlineThickness = Math.Clamp(double.IsFinite(OutlineThickness) ? OutlineThickness : 1.0, 0.5, 3.0);

        if (!Enum.IsDefined(Theme))
        {
            Theme = ThemePreset.Black;
        }

        if (string.IsNullOrWhiteSpace(AccentColorHex) || !HexColorRegex().IsMatch(AccentColorHex.Trim()))
        {
            AccentColorHex = "#38BDF8";
        }
        else
        {
            AccentColorHex = AccentColorHex.Trim().ToUpperInvariant();
        }

        if (Hotkey is null || !Hotkey.IsValid)
        {
            Hotkey = HotkeyBinding.Default;
        }

        LiveActivities ??= new LiveActivityPreferences();

        EnabledModules ??= CreateDefaultEnabledModules();
        foreach (string moduleId in ModuleCatalog.DefaultOrder)
        {
            EnabledModules.TryAdd(moduleId, true);
        }

        EnabledModules[ModuleIds.Home] = true;

        ModuleOrder ??= [];
        List<string> normalizedOrder = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string id in ModuleOrder)
        {
            if (ModuleCatalog.IsKnownModuleId(id) && seen.Add(id))
            {
                normalizedOrder.Add(id);
            }
        }

        foreach (string id in ModuleCatalog.DefaultOrder)
        {
            if (seen.Add(id))
            {
                normalizedOrder.Add(id);
            }
        }

        ModuleOrder = normalizedOrder;

        ClipboardBlocklist ??= CreateDefaultClipboardBlocklist();
        ClipboardBlocklist = ClipboardBlocklist
            .Where(static entry => !string.IsNullOrWhiteSpace(entry))
            .Select(static entry => entry.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        ClipboardMaxItems = Math.Clamp(ClipboardMaxItems, 20, 2000);
        ClipboardRetentionDays = Math.Clamp(ClipboardRetentionDays, 1, 365);

        WorldClockTimeZoneIds ??= [];
        WorldClockTimeZoneIds = WorldClockTimeZoneIds
            .Where(static zone => !string.IsNullOrWhiteSpace(zone))
            .Select(static zone => zone.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static Dictionary<string, bool> CreateDefaultEnabledModules()
    {
        Dictionary<string, bool> map = new(StringComparer.Ordinal);
        foreach (string id in ModuleCatalog.DefaultOrder)
        {
            map[id] = true;
        }

        return map;
    }

    private static List<string> CreateDefaultClipboardBlocklist() =>
    [
        "keepass",
        "keepassxc",
        "bitwarden",
        "1password",
        "lastpass",
        "dashlane",
        "enpass",
        "protonpass",
        "roboform",
        "nordpass",
    ];

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();
}
