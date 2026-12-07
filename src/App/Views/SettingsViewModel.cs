using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core;
using DeskDot.Core.Models;
using DeskDot.Core.Modules;
using DeskDot.Core.Security;
using DeskDot.Core.Windowing;
using DeskDot.Platform.Startup;
using DeskDot.Platform.Windowing;

namespace DeskDot.App.Views;

public sealed record MonitorOption(string? DeviceName, string Label);

public sealed record AccentColorOption(string Name, string Hex);

public sealed record NetworkEndpointDisclosure(
    string Feature,
    string Endpoint,
    string DataSent,
    string Frequency);

public sealed partial class ModuleSettingItemViewModel : ObservableObject
{
    private readonly Action _onChanged;

    public ModuleSettingItemViewModel(
        string id,
        string displayName,
        string iconGlyph,
        string description,
        bool isEnabled,
        bool canToggle,
        Action onChanged)
    {
        Id = id;
        DisplayName = displayName;
        IconGlyph = iconGlyph;
        Description = description;
        _isEnabled = isEnabled;
        CanToggle = canToggle;
        _onChanged = onChanged;
    }

    public string Id { get; }

    public string DisplayName { get; }

    public string IconGlyph { get; }

    public string Description { get; }

    public bool CanToggle { get; }

    [ObservableProperty]
    private bool _isEnabled;

    partial void OnIsEnabledChanged(bool value) => _onChanged();
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _settingsStore;
    private readonly MonitorService _monitorService;
    private readonly StartupRegistryService _startupService;
    private readonly Func<HotkeyBinding, (bool Success, string Message)> _tryRegisterHotkey;
    private readonly Func<Task>? _clearClipboardAsync;
    private readonly Func<Task>? _clearScreenTimeAsync;
    private readonly Func<Task>? _clearCachesAsync;
    private readonly Func<Task>? _clearAllDataAsync;
    private bool _suppressSave;

    [ObservableProperty]
    private int _selectedSectionIndex;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _isMonitoringPaused;

    [ObservableProperty]
    private MonitorOption? _selectedMonitor;

    [ObservableProperty]
    private string _hotkeyDisplay = HotkeyBinding.Default.FormatDisplay();

    [ObservableProperty]
    private string _hotkeyStatusMessage = string.Empty;

    [ObservableProperty]
    private bool _isCapturingHotkey;

    [ObservableProperty]
    private double _collapsedWidth = 200;

    [ObservableProperty]
    private double _collapsedHeight = 32;

    [ObservableProperty]
    private double _expandedWidth = 640;

    [ObservableProperty]
    private double _expandedHeight = 216;

    [ObservableProperty]
    private int _hoverExpandDelayMs = 120;

    [ObservableProperty]
    private int _hoverCollapseDelayMs = 400;

    [ObservableProperty]
    private int _morphDurationMs = 280;

    [ObservableProperty]
    private bool _autoHideOnFullscreen = true;

    [ObservableProperty]
    private ThemePreset _selectedTheme = ThemePreset.Black;

    [ObservableProperty]
    private bool _showOutline = true;

    [ObservableProperty]
    private double _outlineThickness = 1.0;

    [ObservableProperty]
    private string _accentColorHex = "#38BDF8";

    [ObservableProperty]
    private bool _notifyClipboardCopied = true;

    [ObservableProperty]
    private bool _notifyScreenshotSaved = true;

    [ObservableProperty]
    private bool _notifyDeviceConnected = true;

    [ObservableProperty]
    private bool _notifyTimerOrReminderDue = true;

    [ObservableProperty]
    private bool _notifyPowerStateChanged = true;

    [ObservableProperty]
    private bool _notifyMediaTrackChanged = true;

    [ObservableProperty]
    private bool _clearClipboardOnLock;

    [ObservableProperty]
    private int _clipboardMaxItems = 200;

    [ObservableProperty]
    private int _clipboardRetentionDays = 30;

    [ObservableProperty]
    private string _newBlockedProcessInput = string.Empty;

    [ObservableProperty]
    private string? _statusBanner;

    public SettingsViewModel(
        SettingsStore settingsStore,
        MonitorService monitorService,
        StartupRegistryService startupService,
        Func<HotkeyBinding, (bool Success, string Message)> tryRegisterHotkey,
        string initialHotkeyStatus,
        string? dataDirectory = null,
        Func<Task>? clearClipboardAsync = null,
        Func<Task>? clearScreenTimeAsync = null,
        Func<Task>? clearCachesAsync = null,
        Func<Task>? clearAllDataAsync = null)
    {
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
        _startupService = startupService ?? throw new ArgumentNullException(nameof(startupService));
        _tryRegisterHotkey = tryRegisterHotkey ?? throw new ArgumentNullException(nameof(tryRegisterHotkey));
        _hotkeyStatusMessage = initialHotkeyStatus;
        _clearClipboardAsync = clearClipboardAsync;
        _clearScreenTimeAsync = clearScreenTimeAsync;
        _clearCachesAsync = clearCachesAsync;
        _clearAllDataAsync = clearAllDataAsync;

        DataDirectoryText = string.IsNullOrWhiteSpace(dataDirectory)
            ? new AppPaths().RootDirectory
            : dataDirectory;
        AppVersionText = ResolveAppVersion();
        RuntimeEnvironmentText = $".NET {Environment.Version} · {Environment.OSVersion.VersionString}";
        ExecutablePathText = Environment.ProcessPath ?? AppContext.BaseDirectory;

        Monitors = [];
        Modules = [];
        ClipboardBlocklist = [];
        ThemePresets = Enum.GetValues<ThemePreset>();
        AccentPresets =
        [
            new("Sky", "#38BDF8"),
            new("Emerald", "#22C55E"),
            new("Violet", "#A855F7"),
            new("Amber", "#F59E0B"),
            new("Coral", "#FB7185"),
            new("Indigo", "#6366F1"),
        ];
        NetworkDisclosures =
        [
            new(
                "Weather Geocoding",
                "https://geocoding-api.open-meteo.com/v1/search",
                "Only the town name typed by the user (no IP lookup, no GPS).",
                "Only when user searches for a town."),
            new(
                "Weather Forecast",
                "https://api.open-meteo.com/v1/forecast",
                "Chosen city coordinates (latitude/longitude) from geocoding.",
                "On notch expand if >15 min old, and every 15 min while online."),
            new(
                "Currency Rates (ECB)",
                "https://api.frankfurter.dev/v1/latest",
                "No personal parameters (GET request for daily ECB rates).",
                "At most once per UTC day when Converters is opened while online."),
        ];

        RefreshMonitors();
        LoadFromSettings(_settingsStore.Current);
    }

    public ObservableCollection<MonitorOption> Monitors { get; }

    public ObservableCollection<ModuleSettingItemViewModel> Modules { get; }

    public ObservableCollection<string> ClipboardBlocklist { get; }

    public IReadOnlyList<ThemePreset> ThemePresets { get; }

    public IReadOnlyList<AccentColorOption> AccentPresets { get; }

    public IReadOnlyList<NetworkEndpointDisclosure> NetworkDisclosures { get; }

    public string AppVersionText { get; }

    public string RuntimeEnvironmentText { get; }

    public string ExecutablePathText { get; }

    public string DataDirectoryText { get; }

    public void LoadFromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        _suppressSave = true;
        try
        {
            StartWithWindows = _startupService.IsEnabled() || settings.StartWithWindows;
            IsMonitoringPaused = settings.IsMonitoringPaused;
            SelectedMonitor = Monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, settings.TargetMonitorDeviceName, StringComparison.OrdinalIgnoreCase))
                ?? Monitors.FirstOrDefault();

            HotkeyDisplay = settings.Hotkey.FormatDisplay();
            CollapsedWidth = settings.CollapsedWidth;
            CollapsedHeight = settings.CollapsedHeight;
            ExpandedWidth = settings.ExpandedWidth;
            ExpandedHeight = settings.ExpandedHeight;
            HoverExpandDelayMs = settings.HoverExpandDelayMs;
            HoverCollapseDelayMs = settings.HoverCollapseDelayMs;
            MorphDurationMs = settings.MorphDurationMs;
            AutoHideOnFullscreen = settings.AutoHideOnFullscreen;
            SelectedTheme = settings.Theme;
            ShowOutline = settings.ShowOutline;
            OutlineThickness = settings.OutlineThickness;
            AccentColorHex = settings.AccentColorHex;
            NotifyClipboardCopied = settings.LiveActivities.ClipboardCopied;
            NotifyScreenshotSaved = settings.LiveActivities.ScreenshotSaved;
            NotifyDeviceConnected = settings.LiveActivities.DeviceConnected;
            NotifyTimerOrReminderDue = settings.LiveActivities.TimerOrReminderDue;
            NotifyPowerStateChanged = settings.LiveActivities.PowerStateChanged;
            NotifyMediaTrackChanged = settings.LiveActivities.MediaTrackChanged;
            ClearClipboardOnLock = settings.ClearClipboardOnLock;
            ClipboardMaxItems = settings.ClipboardMaxItems;
            ClipboardRetentionDays = settings.ClipboardRetentionDays;
            SyncBlocklistFromSettings(settings);
            SyncModulesFromSettings(settings);
        }
        finally
        {
            _suppressSave = false;
        }
    }

    public void MoveModule(ModuleSettingItemViewModel source, ModuleSettingItemViewModel target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        int oldIndex = Modules.IndexOf(source);
        int newIndex = Modules.IndexOf(target);
        if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex)
        {
            return;
        }

        Modules.Move(oldIndex, newIndex);
        StatusBanner = $"Moved {source.DisplayName} to position {newIndex + 1}.";
        TriggerSaveIfActive();
    }

    public async Task ApplyCapturedHotkeyAsync(HotkeyBinding binding)
    {
        IsCapturingHotkey = false;
        if (!binding.IsValid)
        {
            HotkeyStatusMessage = "Hotkey must include Ctrl/Alt/Shift/Win plus a key.";
            return;
        }

        (bool success, string message) = _tryRegisterHotkey(binding);
        HotkeyStatusMessage = message;
        if (!success)
        {
            return;
        }

        HotkeyDisplay = binding.FormatDisplay();
        await _settingsStore.UpdateAsync(s => s.Hotkey = binding).ConfigureAwait(true);
        StatusBanner = $"Hotkey updated to {HotkeyDisplay}.";
    }

    [RelayCommand]
    private void RefreshMonitors()
    {
        string? currentDevice = SelectedMonitor?.DeviceName ?? _settingsStore.Current.TargetMonitorDeviceName;
        Monitors.Clear();
        Monitors.Add(new MonitorOption(null, "Primary Display (Auto)"));

        foreach (DisplayMonitorDescriptor monitor in _monitorService.GetMonitors())
        {
            Monitors.Add(new MonitorOption(
                monitor.DeviceName,
                $"{monitor.DeviceName.TrimStart('\\', '.')} — {monitor.DisplaySummary}"));
        }

        _suppressSave = true;
        try
        {
            SelectedMonitor = Monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, currentDevice, StringComparison.OrdinalIgnoreCase))
                ?? Monitors.FirstOrDefault();
        }
        finally
        {
            _suppressSave = false;
        }
    }

    [RelayCommand]
    private void BeginHotkeyCapture()
    {
        IsCapturingHotkey = true;
        HotkeyStatusMessage = "Press a modifier + key combination (Esc to cancel)...";
    }

    [RelayCommand]
    private async Task ResetHotkeyAsync()
    {
        await ApplyCapturedHotkeyAsync(HotkeyBinding.Default).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SelectAccentAsync(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return;
        }

        AccentColorHex = hex;
        await SaveChangesAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void MoveModuleUp(ModuleSettingItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        int index = Modules.IndexOf(item);
        if (index <= 0)
        {
            return;
        }

        Modules.Move(index, index - 1);
        StatusBanner = $"Moved {item.DisplayName} up.";
        TriggerSaveIfActive();
    }

    [RelayCommand]
    private void MoveModuleDown(ModuleSettingItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        int index = Modules.IndexOf(item);
        if (index < 0 || index >= Modules.Count - 1)
        {
            return;
        }

        Modules.Move(index, index + 1);
        StatusBanner = $"Moved {item.DisplayName} down.";
        TriggerSaveIfActive();
    }

    [RelayCommand]
    private async Task EnableAllLiveActivitiesAsync()
    {
        SetAllLiveActivities(true);
        await SaveChangesAsync().ConfigureAwait(true);
        StatusBanner = "All Live Activity notifications enabled.";
    }

    [RelayCommand]
    private async Task DisableAllLiveActivitiesAsync()
    {
        SetAllLiveActivities(false);
        await SaveChangesAsync().ConfigureAwait(true);
        StatusBanner = "All Live Activity notifications disabled.";
    }

    [RelayCommand]
    private async Task AddBlockedProcessAsync()
    {
        string normalized = ClipboardPolicyEvaluator.NormalizeProcessName(NewBlockedProcessInput);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            StatusBanner = "Enter a process name (e.g. keepassxc).";
            return;
        }

        if (ClipboardBlocklist.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            StatusBanner = $"'{normalized}' is already in the blocklist.";
            return;
        }

        ClipboardBlocklist.Add(normalized);
        NewBlockedProcessInput = string.Empty;
        StatusBanner = $"Blocked clipboard capture from '{normalized}'.";
        await SaveChangesAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RemoveBlockedProcessAsync(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return;
        }

        if (ClipboardBlocklist.Remove(processName))
        {
            StatusBanner = $"Removed '{processName}' from blocklist.";
            await SaveChangesAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task ResetBlocklistDefaultsAsync()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        ClipboardBlocklist.Clear();
        foreach (string entry in defaults.ClipboardBlocklist)
        {
            ClipboardBlocklist.Add(entry);
        }

        StatusBanner = "Clipboard password-manager blocklist reset to defaults.";
        await SaveChangesAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ClearClipboardHistoryAsync()
    {
        if (_clearClipboardAsync is null)
        {
            StatusBanner = "Clipboard store unavailable.";
            return;
        }

        await _clearClipboardAsync().ConfigureAwait(true);
        StatusBanner = "Cleared DPAPI-encrypted clipboard history.";
    }

    [RelayCommand]
    private async Task ClearScreenTimeHistoryAsync()
    {
        if (_clearScreenTimeAsync is null)
        {
            StatusBanner = "Screen time store unavailable.";
            return;
        }

        await _clearScreenTimeAsync().ConfigureAwait(true);
        StatusBanner = "Cleared local screen time history.";
    }

    [RelayCommand]
    private async Task ClearNetworkCachesAsync()
    {
        if (_clearCachesAsync is null)
        {
            StatusBanner = "Cache stores unavailable.";
            return;
        }

        await _clearCachesAsync().ConfigureAwait(true);
        StatusBanner = "Cleared cached Weather and ECB Currency data.";
    }

    [RelayCommand]
    private async Task ClearAllLocalDataAsync()
    {
        if (_clearAllDataAsync is null)
        {
            StatusBanner = "Data reset handler unavailable.";
            return;
        }

        await _clearAllDataAsync().ConfigureAwait(true);
        StatusBanner = "Cleared all module records and cached feeds (settings preserved).";
    }

    [RelayCommand]
    private void OpenDataDirectory()
    {
        try
        {
            Directory.CreateDirectory(DataDirectoryText);
            ProcessStartInfo psi = new("explorer.exe", $"\"{DataDirectoryText}\"")
            {
                UseShellExecute = true,
            };
            Process.Start(psi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            StatusBanner = $"Unable to open data folder: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ResetNotchDefaultsAsync()
    {
        _suppressSave = true;
        try
        {
            CollapsedWidth = 200;
            CollapsedHeight = 32;
            ExpandedWidth = 640;
            ExpandedHeight = 216;
            HoverExpandDelayMs = 120;
            HoverCollapseDelayMs = 400;
            MorphDurationMs = 280;
            AutoHideOnFullscreen = true;
        }
        finally
        {
            _suppressSave = false;
        }

        await SaveChangesAsync().ConfigureAwait(true);
        StatusBanner = "Notch dimensions and timing reset to defaults.";
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_suppressSave)
        {
            return;
        }

        if (!_startupService.TrySetEnabled(value, out string? error))
        {
            StatusBanner = $"Unable to update startup entry: {error}";
            _suppressSave = true;
            StartWithWindows = _startupService.IsEnabled();
            _suppressSave = false;
            return;
        }

        StatusBanner = value ? "Added DeskDot to Windows startup (HKCU)." : "Removed DeskDot from Windows startup.";
        _ = SaveChangesAsync();
    }

    partial void OnIsMonitoringPausedChanged(bool value) => TriggerSaveIfActive();

    partial void OnSelectedMonitorChanged(MonitorOption? value) => TriggerSaveIfActive();

    partial void OnCollapsedWidthChanged(double value) => TriggerSaveIfActive();

    partial void OnCollapsedHeightChanged(double value) => TriggerSaveIfActive();

    partial void OnExpandedWidthChanged(double value) => TriggerSaveIfActive();

    partial void OnExpandedHeightChanged(double value) => TriggerSaveIfActive();

    partial void OnHoverExpandDelayMsChanged(int value) => TriggerSaveIfActive();

    partial void OnHoverCollapseDelayMsChanged(int value) => TriggerSaveIfActive();

    partial void OnMorphDurationMsChanged(int value) => TriggerSaveIfActive();

    partial void OnAutoHideOnFullscreenChanged(bool value) => TriggerSaveIfActive();

    partial void OnSelectedThemeChanged(ThemePreset value) => TriggerSaveIfActive();

    partial void OnShowOutlineChanged(bool value) => TriggerSaveIfActive();

    partial void OnOutlineThicknessChanged(double value) => TriggerSaveIfActive();

    partial void OnNotifyClipboardCopiedChanged(bool value) => TriggerSaveIfActive();

    partial void OnNotifyScreenshotSavedChanged(bool value) => TriggerSaveIfActive();

    partial void OnNotifyDeviceConnectedChanged(bool value) => TriggerSaveIfActive();

    partial void OnNotifyTimerOrReminderDueChanged(bool value) => TriggerSaveIfActive();

    partial void OnNotifyPowerStateChangedChanged(bool value) => TriggerSaveIfActive();

    partial void OnNotifyMediaTrackChangedChanged(bool value) => TriggerSaveIfActive();

    partial void OnClearClipboardOnLockChanged(bool value) => TriggerSaveIfActive();

    partial void OnClipboardMaxItemsChanged(int value) => TriggerSaveIfActive();

    partial void OnClipboardRetentionDaysChanged(int value) => TriggerSaveIfActive();

    partial void OnAccentColorHexChanged(string value)
    {
        if (_suppressSave)
        {
            return;
        }

        if (Themes.ThemeManager.TryParseHexColor(value, out _))
        {
            StatusBanner = null;
            _ = SaveChangesAsync();
        }
    }

    private void TriggerSaveIfActive()
    {
        if (!_suppressSave)
        {
            _ = SaveChangesAsync();
        }
    }

    private async Task SaveChangesAsync()
    {
        try
        {
            await _settingsStore.UpdateAsync(s =>
            {
                s.StartWithWindows = StartWithWindows;
                s.IsMonitoringPaused = IsMonitoringPaused;
                s.TargetMonitorDeviceName = SelectedMonitor?.DeviceName;
                s.CollapsedWidth = CollapsedWidth;
                s.CollapsedHeight = CollapsedHeight;
                s.ExpandedWidth = ExpandedWidth;
                s.ExpandedHeight = ExpandedHeight;
                s.HoverExpandDelayMs = HoverExpandDelayMs;
                s.HoverCollapseDelayMs = HoverCollapseDelayMs;
                s.MorphDurationMs = MorphDurationMs;
                s.AutoHideOnFullscreen = AutoHideOnFullscreen;
                s.Theme = SelectedTheme;
                s.ShowOutline = ShowOutline;
                s.OutlineThickness = OutlineThickness;
                s.AccentColorHex = AccentColorHex;
                s.LiveActivities.ClipboardCopied = NotifyClipboardCopied;
                s.LiveActivities.ScreenshotSaved = NotifyScreenshotSaved;
                s.LiveActivities.DeviceConnected = NotifyDeviceConnected;
                s.LiveActivities.TimerOrReminderDue = NotifyTimerOrReminderDue;
                s.LiveActivities.PowerStateChanged = NotifyPowerStateChanged;
                s.LiveActivities.MediaTrackChanged = NotifyMediaTrackChanged;
                s.ClearClipboardOnLock = ClearClipboardOnLock;
                s.ClipboardMaxItems = ClipboardMaxItems;
                s.ClipboardRetentionDays = ClipboardRetentionDays;
                s.ClipboardBlocklist = [.. ClipboardBlocklist];

                if (Modules.Count > 0)
                {
                    List<string> order = [];
                    Dictionary<string, bool> enabledMap = new(StringComparer.Ordinal);
                    foreach (ModuleSettingItemViewModel module in Modules)
                    {
                        order.Add(module.Id);
                        enabledMap[module.Id] = !module.CanToggle || module.IsEnabled;
                    }

                    s.ModuleOrder = order;
                    s.EnabledModules = enabledMap;
                }
            }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusBanner = $"Failed to save settings: {ex.Message}";
        }
    }

    private void SyncModulesFromSettings(AppSettings settings)
    {
        List<(ModuleDescriptor Descriptor, bool Enabled)> expected = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (string id in settings.ModuleOrder)
        {
            ModuleDescriptor? descriptor = ModuleCatalog.Find(id);
            if (descriptor is not null && seen.Add(id))
            {
                bool enabled = string.Equals(id, ModuleIds.Home, StringComparison.Ordinal) ||
                               !settings.EnabledModules.TryGetValue(id, out bool value) ||
                               value;
                expected.Add((descriptor, enabled));
            }
        }

        foreach (ModuleDescriptor descriptor in ModuleCatalog.All)
        {
            if (seen.Add(descriptor.Id))
            {
                bool enabled = string.Equals(descriptor.Id, ModuleIds.Home, StringComparison.Ordinal) ||
                               !settings.EnabledModules.TryGetValue(descriptor.Id, out bool value) ||
                               value;
                expected.Add((descriptor, enabled));
            }
        }

        if (Modules.Count == expected.Count)
        {
            bool matches = true;
            for (int i = 0; i < expected.Count; i++)
            {
                if (!string.Equals(Modules[i].Id, expected[i].Descriptor.Id, StringComparison.Ordinal) ||
                    Modules[i].IsEnabled != expected[i].Enabled)
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
            {
                return;
            }
        }

        Modules.Clear();
        foreach ((ModuleDescriptor descriptor, bool enabled) in expected)
        {
            bool canToggle = !string.Equals(descriptor.Id, ModuleIds.Home, StringComparison.Ordinal);
            Modules.Add(new ModuleSettingItemViewModel(
                descriptor.Id,
                descriptor.DisplayName,
                descriptor.IconGlyph,
                descriptor.Description,
                enabled,
                canToggle,
                TriggerSaveIfActive));
        }
    }

    private void SyncBlocklistFromSettings(AppSettings settings)
    {
        if (ClipboardBlocklist.Count == settings.ClipboardBlocklist.Count &&
            ClipboardBlocklist.SequenceEqual(settings.ClipboardBlocklist, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        ClipboardBlocklist.Clear();
        foreach (string entry in settings.ClipboardBlocklist)
        {
            ClipboardBlocklist.Add(entry);
        }
    }

    private void SetAllLiveActivities(bool enabled)
    {
        _suppressSave = true;
        try
        {
            NotifyClipboardCopied = enabled;
            NotifyScreenshotSaved = enabled;
            NotifyDeviceConnected = enabled;
            NotifyTimerOrReminderDue = enabled;
            NotifyPowerStateChanged = enabled;
            NotifyMediaTrackChanged = enabled;
        }
        finally
        {
            _suppressSave = false;
        }
    }

    private static string ResolveAppVersion()
    {
        Assembly asm = typeof(SettingsViewModel).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
        }

        return asm.GetName().Version?.ToString(3) ?? "3.0.0";
    }
}
