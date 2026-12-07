using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DeskDot.Core.Models;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.Tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task InitializeAndUpdate_PersistsAndReloadsSettings()
    {
        AppPaths paths = new(_tempRoot);
        using (SettingsStore store = new(paths))
        {
            await store.InitializeAsync();
            Assert.True(File.Exists(paths.SettingsFilePath));

            await store.UpdateAsync(s =>
            {
                s.Theme = ThemePreset.WarmDark;
                s.CollapsedWidth = 240;
                s.AccentColorHex = "#22c55e";
                s.AutoHideOnFullscreen = false;
            });
        }

        using SettingsStore reloaded = new(paths);
        await reloaded.InitializeAsync();

        Assert.Equal(ThemePreset.WarmDark, reloaded.Current.Theme);
        Assert.Equal(240, reloaded.Current.CollapsedWidth);
        Assert.Equal("#22C55E", reloaded.Current.AccentColorHex);
        Assert.False(reloaded.Current.AutoHideOnFullscreen);
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValuesAndFixesInvalidHex()
    {
        AppSettings settings = new()
        {
            CollapsedWidth = 10,
            CollapsedHeight = 100,
            ExpandedWidth = 2000,
            ExpandedHeight = 10,
            HoverExpandDelayMs = -50,
            HoverCollapseDelayMs = 10000,
            MorphDurationMs = 20,
            OutlineThickness = 25,
            AccentColorHex = "not-a-color",
        };

        settings.Normalize();

        Assert.Equal(140, settings.CollapsedWidth);
        Assert.Equal(48, settings.CollapsedHeight);
        Assert.Equal(920, settings.ExpandedWidth);
        Assert.Equal(160, settings.ExpandedHeight);
        Assert.Equal(0, settings.HoverExpandDelayMs);
        Assert.Equal(2000, settings.HoverCollapseDelayMs);
        Assert.Equal(150, settings.MorphDurationMs);
        Assert.Equal(3.0, settings.OutlineThickness);
        Assert.Equal("#38BDF8", settings.AccentColorHex);
    }

    [Fact]
    public async Task Initialize_CorruptJson_BacksUpFileAndRestoresDefaults()
    {
        Directory.CreateDirectory(_tempRoot);
        AppPaths paths = new(_tempRoot);
        await File.WriteAllTextAsync(paths.SettingsFilePath, "{ invalid json :::");

        using SettingsStore store = new(paths);
        await store.InitializeAsync();

        Assert.NotNull(store.LastLoadWarning);
        Assert.Equal(ThemePreset.Black, store.Current.Theme);
        Assert.True(File.Exists(paths.SettingsFilePath));
        string[] backups = Directory.GetFiles(_tempRoot, "settings.json.corrupt.*");
        Assert.True(backups.Any());
    }

    [Fact]
    public async Task UpdateAsync_PersistsLiveActivitiesPrivacyAndModuleOrder()
    {
        AppPaths paths = new(_tempRoot);
        using (SettingsStore store = new(paths))
        {
            await store.InitializeAsync();
            await store.UpdateAsync(s =>
            {
                s.LiveActivities.ClipboardCopied = false;
                s.LiveActivities.PowerStateChanged = false;
                s.ClearClipboardOnLock = true;
                s.ClipboardMaxItems = 350;
                s.ClipboardRetentionDays = 14;
                s.ClipboardBlocklist.Add("  CustomVault.EXE ");
                s.EnabledModules[ModuleIds.Home] = false; // Normalize must force Home=true
                s.EnabledModules[ModuleIds.Weather] = false;
                s.ModuleOrder = [ModuleIds.System, ModuleIds.Home, ModuleIds.Clock];
            });
        }

        using SettingsStore reloaded = new(paths);
        await reloaded.InitializeAsync();
        Assert.False(reloaded.Current.LiveActivities.ClipboardCopied);
        Assert.False(reloaded.Current.LiveActivities.PowerStateChanged);
        Assert.True(reloaded.Current.ClearClipboardOnLock);
        Assert.Equal(350, reloaded.Current.ClipboardMaxItems);
        Assert.Equal(14, reloaded.Current.ClipboardRetentionDays);
        Assert.Contains("customvault.exe", reloaded.Current.ClipboardBlocklist);
        Assert.True(reloaded.Current.EnabledModules[ModuleIds.Home]);
        Assert.False(reloaded.Current.EnabledModules[ModuleIds.Weather]);
        Assert.Equal(ModuleIds.System, reloaded.Current.ModuleOrder[0]);
        Assert.Equal(ModuleCatalog.DefaultOrder.Count, reloaded.Current.ModuleOrder.Count);
    }

    [Fact]
    public async Task Initialize_CamelCaseJson_LoadsCaseInsensitively()
    {
        Directory.CreateDirectory(_tempRoot);
        AppPaths paths = new(_tempRoot);
        string camelCaseJson = """
        {
          "theme": "Vivid",
          "accentColorHex": "#10B981",
          "collapsedWidth": 220,
          "autoHideOnFullscreen": false
        }
        """;
        await File.WriteAllTextAsync(paths.SettingsFilePath, camelCaseJson);

        using SettingsStore store = new(paths);
        await store.InitializeAsync();

        Assert.Equal(ThemePreset.Vivid, store.Current.Theme);
        Assert.Equal("#10B981", store.Current.AccentColorHex);
        Assert.Equal(220, store.Current.CollapsedWidth);
        Assert.False(store.Current.AutoHideOnFullscreen);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
