using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace DeskDot.Core.Modules;

public static class ModuleIds
{
    public const string Home = "home";
    public const string System = "system";
    public const string Clock = "clock";
    public const string Timers = "timers";
    public const string Calendar = "calendar";
    public const string Weather = "weather";
    public const string Clipboard = "clipboard";
    public const string Notes = "notes";
    public const string Shelf = "shelf";
    public const string Converters = "converters";
    public const string Links = "links";
    public const string Media = "media";
    public const string ScreenTime = "screentime";
}

public enum ModuleAvailability
{
    Available = 0,
    Degraded = 1,
    Unavailable = 2,
}

public sealed record ModuleDescriptor(
    string Id,
    string DisplayName,
    string IconGlyph,
    string Description);

public interface IModule : INotifyPropertyChanged, IAsyncDisposable
{
    string Id { get; }

    string DisplayName { get; }

    string IconGlyph { get; }

    bool IsEnabled { get; set; }

    int Order { get; set; }

    ModuleAvailability Availability { get; }

    string? StatusReason { get; }

    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task OnActivatedAsync(CancellationToken cancellationToken = default);
}

public static class ModuleCatalog
{
    private static readonly IReadOnlyList<ModuleDescriptor> s_all =
    [
        new(ModuleIds.Home, "Home", "\uE80F", "Live overview cards across active modules."),
        new(ModuleIds.System, "System", "\uE950", "Live CPU, RAM, disk, network, and battery metrics."),
        new(ModuleIds.Clock, "Clock", "\uE823", "Local digital/analog clock and world time zones."),
        new(ModuleIds.Timers, "Timers", "\uE916", "Focus timers, stopwatch, and persistent countdowns."),
        new(ModuleIds.Calendar, "Calendar", "\uE787", "Local reminders and iCalendar (.ics) event imports."),
        new(ModuleIds.Weather, "Weather", "\uE753", "Open-Meteo weather forecast for a chosen town."),
        new(ModuleIds.Clipboard, "Clipboard", "\uE77F", "DPAPI-encrypted clipboard history with filters."),
        new(ModuleIds.Notes, "Notes", "\uE70B", "Local notes and checklists."),
        new(ModuleIds.Shelf, "File Shelf", "\uE8B7", "File parking references and offline image conversion."),
        new(ModuleIds.Converters, "Converters", "\uE8EF", "Offline units and cached ECB currency conversion."),
        new(ModuleIds.Links, "Links", "\uE71B", "Saved quick links and web search engines."),
        new(ModuleIds.Media, "Media", "\uE8D6", "Active media session metadata and transport controls."),
        new(ModuleIds.ScreenTime, "Screen Time", "\uE9D9", "Foreground process durations and 7-day breakdown."),
    ];

    private static readonly HashSet<string> s_knownIds = CreateKnownIdSet();

    public static IReadOnlyList<ModuleDescriptor> All => s_all;

    public static IReadOnlyList<string> DefaultOrder { get; } = CreateDefaultOrder();

    public static bool IsKnownModuleId(string? id) => !string.IsNullOrEmpty(id) && s_knownIds.Contains(id);

    public static ModuleDescriptor? Find(string id)
    {
        foreach (ModuleDescriptor item in s_all)
        {
            if (string.Equals(item.Id, id, StringComparison.Ordinal))
            {
                return item;
            }
        }

        return null;
    }

    private static HashSet<string> CreateKnownIdSet()
    {
        HashSet<string> set = new(StringComparer.Ordinal);
        foreach (ModuleDescriptor item in s_all)
        {
            set.Add(item.Id);
        }

        return set;
    }

    private static string[] CreateDefaultOrder()
    {
        string[] order = new string[s_all.Count];
        for (int i = 0; i < s_all.Count; i++)
        {
            order[i] = s_all[i].Id;
        }

        return order;
    }
}
