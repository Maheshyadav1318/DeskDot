using System;
using System.IO;

namespace DeskDot.Core;

public sealed class AppPaths
{
    public const string ApplicationName = "DeskDot";

    public AppPaths(string? rootDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            RootDirectory = Path.Combine(localAppData, ApplicationName);
        }
        else
        {
            RootDirectory = Path.GetFullPath(rootDirectory);
        }
    }

    public string RootDirectory { get; }

    public string SettingsFilePath => Path.Combine(RootDirectory, "settings.json");

    public string ClipboardFilePath => Path.Combine(RootDirectory, "clipboard.json");

    public string NotesFilePath => Path.Combine(RootDirectory, "notes.json");

    public string RemindersFilePath => Path.Combine(RootDirectory, "reminders.json");

    public string TimersFilePath => Path.Combine(RootDirectory, "timers.json");

    public string ShelvesFilePath => Path.Combine(RootDirectory, "shelves.json");

    public string LinksFilePath => Path.Combine(RootDirectory, "links.json");

    public string WeatherCacheFilePath => Path.Combine(RootDirectory, "weather-cache.json");

    public string CurrencyCacheFilePath => Path.Combine(RootDirectory, "currency-cache.json");

    public string ScreenTimeFilePath => Path.Combine(RootDirectory, "screentime.json");

    public string LogsDirectory => Path.Combine(RootDirectory, "logs");

    public string OperationalLogFilePath => Path.Combine(LogsDirectory, "deskdot.log");

    public void EnsureRootDirectoryExists()
    {
        Directory.CreateDirectory(RootDirectory);
    }
}
