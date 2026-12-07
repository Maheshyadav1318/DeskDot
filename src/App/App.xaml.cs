using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using DeskDot.App.Services;
using DeskDot.App.Shell;
using DeskDot.App.Themes;
using DeskDot.App.Tray;
using DeskDot.App.Views;
using DeskDot.Core;
using DeskDot.Core.Diagnostics;
using DeskDot.Core.Engine;
using DeskDot.Core.Models;
using DeskDot.Core.Modules;
using DeskDot.Core.Network;
using DeskDot.Core.Security;
using DeskDot.Platform.Audio;
using DeskDot.Platform.Devices;
using DeskDot.Platform.Input;
using DeskDot.Platform.Media;
using DeskDot.Platform.Monitoring;
using DeskDot.Platform.Startup;
using DeskDot.Platform.Windowing;
using Microsoft.Win32;
using WpfApplication = System.Windows.Application;

namespace DeskDot.App;

public partial class App : WpfApplication
{
    private const int PbtApmSuspend = 0x0004;
    private const int PbtApmResumeSuspend = 0x0007;
    private const int PbtApmPowerStatusChange = 0x000A;
    private const int PbtApmResumeAutomatic = 0x0012;

    private SettingsStore? _settingsStore;
    private AppPaths? _appPaths;
    private OperationalLogger? _logger;
    private SingleInstanceGuard? _singleInstanceGuard;
    private MonitorService? _monitorService;
    private GlobalHotkeyService? _hotkeyService;
    private StartupRegistryService? _startupService;
    private bool _openSettingsOnLaunch;
    private bool _startExpandedOnLaunch;
    private bool _startupCompleted;
    private DateTime _dispatcherErrorWindowStartUtc;
    private int _dispatcherErrorCount;

    internal void ConfigureLaunchContext(
        SingleInstanceGuard singleInstanceGuard,
        bool openSettingsOnLaunch,
        bool startExpandedOnLaunch)
    {
        _singleInstanceGuard = singleInstanceGuard;
        _openSettingsOnLaunch = openSettingsOnLaunch;
        _startExpandedOnLaunch = startExpandedOnLaunch;
    }

    private SystemMetricsSampler? _metricsSampler;
    private NetworkMonitorService? _networkMonitor;
    private RealTimeCoordinator? _coordinator;
    private ClipboardMonitorService? _clipboardMonitor;
    private ForegroundAppMonitor? _foregroundMonitor;
    private MediaSessionMonitor? _mediaMonitor;
    private DeviceMonitorService? _deviceMonitor;
    private ScreenshotWatcherService? _screenshotWatcher;
    private TimerEngine? _timerEngine;

    private HomeShellModule? _homeModule;
    private SystemMonitorModule? _systemModule;
    private ClockModule? _clockModule;
    private TimersModule? _timersModule;
    private CalendarModule? _calendarModule;
    private WeatherModule? _weatherModule;
    private ClipboardHistoryModule? _clipboardModule;
    private NotesModule? _notesModule;
    private FileShelfModule? _shelfModule;
    private ConvertersModule? _convertersModule;
    private LinksModule? _linksModule;
    private MediaModule? _mediaModule;
    private ScreenTimeModule? _screenTimeModule;
    private OpenMeteoClient? _weatherClient;
    private FrankfurterClient? _currencyClient;
    private OverlayViewModel? _overlayViewModel;
    private OverlayWindow? _overlayWindow;
    private TrayIconService? _trayIconService;
    private SettingsWindow? _settingsWindow;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            AppPaths paths = new();
            _appPaths = paths;
            _logger = new OperationalLogger(paths);
            _logger.LogInfo("Startup", "DeskDot starting.");

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            _settingsStore = new SettingsStore(paths);
            await _settingsStore.InitializeAsync().ConfigureAwait(true);

            _monitorService = new MonitorService();
            _hotkeyService = new GlobalHotkeyService();
            _startupService = new StartupRegistryService();

            bool actualStartup = _startupService.IsEnabled();
            if (_settingsStore.Current.StartWithWindows != actualStartup)
            {
                await _settingsStore.UpdateAsync(s => s.StartWithWindows = actualStartup).ConfigureAwait(true);
            }

            ThemeManager.Apply(_settingsStore.Current);

            InitializeRealTimeEngine(paths, _settingsStore.Current);
            if (_timerEngine is null)
            {
                throw new InvalidOperationException("Timer engine failed to initialize.");
            }

            await _timerEngine.InitializeAsync().ConfigureAwait(true);

            _homeModule = new HomeShellModule();
            await _homeModule.InitializeAsync().ConfigureAwait(true);

            _systemModule = new SystemMonitorModule();
            await _systemModule.InitializeAsync().ConfigureAwait(true);

            _clockModule = new ClockModule(_settingsStore);
            await _clockModule.InitializeAsync().ConfigureAwait(true);

            _timersModule = new TimersModule(_timerEngine, SystemAlertPlayer.PlayNotificationChime);
            await _timersModule.InitializeAsync().ConfigureAwait(true);

            _calendarModule = new CalendarModule(paths, playAlertSound: SystemAlertPlayer.PlayNotificationChime);
            await _calendarModule.InitializeAsync().ConfigureAwait(true);

            _weatherClient = new OpenMeteoClient();
            _weatherModule = new WeatherModule(
                paths,
                _settingsStore,
                _weatherClient,
                _coordinator?.WeatherTracker);
            _weatherModule.SetOnline(_networkMonitor?.IsOnline ?? true);
            await _weatherModule.InitializeAsync().ConfigureAwait(true);

            _clipboardModule = new ClipboardHistoryModule(
                paths,
                new DpapiDataProtector(),
                new WpfClipboardWriter());
            _clipboardModule.ApplySettings(_settingsStore.Current);
            await _clipboardModule.InitializeAsync().ConfigureAwait(true);

            _notesModule = new NotesModule(paths);
            await _notesModule.InitializeAsync().ConfigureAwait(true);

            _shelfModule = new FileShelfModule(paths, new WpfImageConverter());
            await _shelfModule.InitializeAsync().ConfigureAwait(true);

            _currencyClient = new FrankfurterClient();
            _convertersModule = new ConvertersModule(paths, _currencyClient);
            _convertersModule.SetOnline(_networkMonitor?.IsOnline ?? true);
            await _convertersModule.InitializeAsync().ConfigureAwait(true);

            _linksModule = new LinksModule(paths, new ShellExternalUriLauncher());
            await _linksModule.InitializeAsync().ConfigureAwait(true);

            _mediaModule = new MediaModule(_mediaMonitor);
            await _mediaModule.InitializeAsync().ConfigureAwait(true);

            _screenTimeModule = new ScreenTimeModule(paths)
            {
                IsMonitoringPaused = _settingsStore.Current.IsMonitoringPaused,
            };
            await _screenTimeModule.InitializeAsync().ConfigureAwait(true);

            _overlayViewModel = new OverlayViewModel(
                _homeModule,
                _systemModule,
                _clockModule,
                _timersModule,
                _calendarModule,
                _weatherModule,
                _clipboardModule,
                _notesModule,
                _shelfModule,
                _convertersModule,
                _linksModule,
                _mediaModule,
                _screenTimeModule);

            _overlayWindow = new OverlayWindow(
                _overlayViewModel,
                _monitorService,
                _hotkeyService,
                _settingsStore.Current);

            _trayIconService = new TrayIconService();
            SyncTrayState(_settingsStore.Current);

            WireEvents();

            if (_settingsStore.Current.IsOverlayVisible)
            {
                _overlayWindow.Show();
            }
            else
            {
                _overlayWindow.Show();
                _overlayWindow.Hide();
            }

            _coordinator?.Start();
            _clipboardMonitor?.Start();
            _foregroundMonitor?.Start(out _);
            _deviceMonitor?.Start();
            _screenshotWatcher?.Start();

            if (_mediaMonitor is not null)
            {
                await _mediaMonitor.InitializeAsync().ConfigureAwait(true);
            }

            _startupCompleted = true;
            _logger?.LogInfo("Startup", "DeskDot initialized.");

            _singleInstanceGuard?.StartActivationListener(
                onShowOverlay: () => Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => _ = HandleExternalShowRequestAsync()),
                onOpenSettings: () => Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                {
                    _logger?.LogInfo("Activation", "External settings request received.");
                    OpenSettingsWindow();
                }),
                onShutdownRequested: () => Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                {
                    _logger?.LogInfo("Activation", "External shutdown request received.");
                    Shutdown(0);
                }));

            if (_startExpandedOnLaunch)
            {
                await HandleExternalShowRequestAsync().ConfigureAwait(true);
            }

            if (_openSettingsOnLaunch)
            {
                OpenSettingsWindow();
            }
        }
        catch (Exception ex)
        {
            _logger?.LogException("Startup", ex);
            string logHint = _logger?.LogFilePath ?? "%LOCALAPPDATA%\\DeskDot\\logs\\deskdot.log";
            System.Windows.MessageBox.Show(
                $"DeskDot failed to initialize: {ex.Message}\n\nDiagnostic log: {logHint}",
                "DeskDot Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task HandleExternalShowRequestAsync()
    {
        if (_settingsStore is null || _overlayWindow is null)
        {
            return;
        }

        _logger?.LogInfo("Activation", "External show/expand request received.");

        if (!_settingsStore.Current.IsOverlayVisible)
        {
            await SetOverlayVisibilityAsync(true).ConfigureAwait(true);
        }

        _overlayWindow.RefreshMonitorPlacement();
        _overlayWindow.SetExpanded(true);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogException("UI.Dispatcher", e.Exception);

        if (!_startupCompleted || e.Exception is OutOfMemoryException)
        {
            return;
        }

        DateTime nowUtc = DateTime.UtcNow;
        if ((nowUtc - _dispatcherErrorWindowStartUtc).TotalSeconds > 5.0)
        {
            _dispatcherErrorWindowStartUtc = nowUtc;
            _dispatcherErrorCount = 1;
        }
        else
        {
            _dispatcherErrorCount++;
        }

        if (_dispatcherErrorCount <= 3)
        {
            e.Handled = true;
            return;
        }

        string logHint = _logger?.LogFilePath ?? "%LOCALAPPDATA%\\DeskDot\\logs\\deskdot.log";
        System.Windows.MessageBox.Show(
            $"DeskDot encountered repeated UI errors and needs to close.\n\nDiagnostic log: {logHint}",
            "DeskDot Unexpected Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            _logger?.LogException("AppDomain.Unhandled", ex);
        }
        else
        {
            _logger?.LogWarning("AppDomain.Unhandled", "Unhandled non-Exception error reported.");
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.LogException("TaskScheduler.Unobserved", e.Exception);
        e.SetObserved();
    }

    private void InitializeRealTimeEngine(AppPaths paths, AppSettings settings)
    {
        _metricsSampler = new SystemMetricsSampler();
        _networkMonitor = new NetworkMonitorService();
        _coordinator = new RealTimeCoordinator(_metricsSampler, _networkMonitor.IsOnline);
        _coordinator.SetMonitoringPaused(settings.IsMonitoringPaused);
        _coordinator.SetVisible(settings.IsOverlayVisible);

        _clipboardMonitor = new ClipboardMonitorService(settings.ClipboardBlocklist)
        {
            IsPaused = settings.IsMonitoringPaused,
        };

        _foregroundMonitor = new ForegroundAppMonitor
        {
            IsPaused = settings.IsMonitoringPaused,
        };

        _mediaMonitor = new MediaSessionMonitor();

        _deviceMonitor = new DeviceMonitorService
        {
            IsPaused = settings.IsMonitoringPaused,
        };

        _screenshotWatcher = new ScreenshotWatcherService
        {
            IsPaused = settings.IsMonitoringPaused,
        };

        _timerEngine = new TimerEngine(paths);
    }

    private void WireEvents()
    {
        if (_settingsStore is null || _overlayViewModel is null || _overlayWindow is null || _trayIconService is null || _startupService is null)
        {
            return;
        }

        _settingsStore.SettingsChanged += OnSettingsChanged;

        _overlayViewModel.OpenSettingsRequested += (_, _) => OpenSettingsWindow();
        _overlayViewModel.TogglePauseRequested += async (_, _) => await ToggleMonitoringPausedAsync().ConfigureAwait(true);
        _overlayViewModel.HideOverlayRequested += async (_, _) => await SetOverlayVisibilityAsync(false).ConfigureAwait(true);

        _overlayWindow.ExplorerTaskbarRecreated += (_, _) => _trayIconService.RecoverAfterExplorerRestart();
        _overlayWindow.ExpandedChanged += (_, expanded) => _coordinator?.SetExpanded(expanded);
        _overlayWindow.EffectiveVisibilityChanged += (_, visible) => _coordinator?.SetVisible(visible);
        _overlayWindow.PowerBroadcastReceived += (_, wParam) => HandlePowerBroadcast(wParam);

        _trayIconService.PrimaryActionRequested += async (_, _) =>
        {
            if (!_settingsStore.Current.IsOverlayVisible)
            {
                await SetOverlayVisibilityAsync(true).ConfigureAwait(true);
            }
            else
            {
                _overlayWindow.SetExpanded(!_overlayViewModel.IsExpanded);
            }
        };

        _trayIconService.ToggleVisibilityRequested += async (_, _) =>
            await SetOverlayVisibilityAsync(!_settingsStore.Current.IsOverlayVisible).ConfigureAwait(true);

        _trayIconService.TogglePauseMonitoringRequested += async (_, _) =>
            await ToggleMonitoringPausedAsync().ConfigureAwait(true);

        _trayIconService.OpenSettingsRequested += (_, _) => OpenSettingsWindow();

        _trayIconService.ToggleStartWithWindowsRequested += async (_, _) =>
        {
            bool target = !_startupService.IsEnabled();
            if (_startupService.TrySetEnabled(target, out _))
            {
                await _settingsStore.UpdateAsync(s => s.StartWithWindows = target).ConfigureAwait(true);
            }
        };

        _trayIconService.QuitRequested += (_, _) => Shutdown(0);

        if (_coordinator is not null)
        {
            _coordinator.SystemSnapshotUpdated += (_, snapshot) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => _overlayViewModel.ApplySystemSnapshot(snapshot));

            _coordinator.ClockSecondTicked += (_, localNow) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
                {
                    _ = _timerEngine?.EvaluateCompletionsAsync();
                    _overlayViewModel.ApplyClockTick(localNow);
                });

            _coordinator.WeatherRefreshRequested += (_, _) =>
                Dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
                    await _overlayViewModel.RefreshWeatherAsync().ConfigureAwait(true));
        }

        if (_networkMonitor is not null)
        {
            _networkMonitor.NetworkChanged += (_, evt) =>
            {
                _coordinator?.SetOnline(evt.IsOnline);
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
                    _overlayViewModel.ApplyNetworkAvailability(evt.IsOnline));
            };
        }

        if (_foregroundMonitor is not null)
        {
            _foregroundMonitor.ForegroundAppChanged += (_, evt) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => _overlayViewModel.ApplyForegroundApp(evt));
        }

        if (_mediaMonitor is not null)
        {
            _mediaMonitor.MediaSessionChanged += (_, snapshot) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => _overlayViewModel.ApplyMediaSnapshot(snapshot));
        }

        if (_clipboardMonitor is not null)
        {
            _clipboardMonitor.ListenerStatusChanged += (_, status) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => _overlayViewModel.ApplyClipboardStatus(status));

            _clipboardMonitor.ClipboardCaptured += (_, evt) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, async () =>
                    await _overlayViewModel.ApplyClipboardCapturedAsync(evt).ConfigureAwait(true));
        }

        if (_screenshotWatcher is not null)
        {
            _screenshotWatcher.ScreenshotSaved += (_, evt) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
                    _overlayViewModel.EnqueueLiveActivity(
                        LiveActivityCategory.ScreenshotSaved,
                        "\uE722",
                        "Screenshot saved",
                        $"{evt.FileExtension} image"));
        }

        if (_deviceMonitor is not null)
        {
            _deviceMonitor.DeviceConnectionChanged += (_, evt) =>
            {
                if (!evt.IsConnected)
                {
                    return;
                }

                string glyph = string.Equals(evt.TransportKind, "Bluetooth", StringComparison.OrdinalIgnoreCase)
                    ? "\uE702"
                    : "\uE88E";
                string subtitle = evt.BatteryPercent.HasValue
                    ? $"{evt.TransportKind} · {evt.BatteryPercent.Value}%"
                    : evt.TransportKind;

                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
                    _overlayViewModel.EnqueueLiveActivity(
                        LiveActivityCategory.DeviceConnected,
                        glyph,
                        evt.DeviceName,
                        subtitle));
            };
        }

        if (_timersModule is not null)
        {
            _timersModule.TimerCompletedAlert += (_, timer) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
                    _overlayViewModel.EnqueueLiveActivity(
                        LiveActivityCategory.TimerOrReminderDue,
                        "\uE916",
                        "Timer finished",
                        timer.Label));
        }

        if (_calendarModule is not null)
        {
            _calendarModule.ReminderDue += (_, reminder) =>
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
                    _overlayViewModel.EnqueueLiveActivity(
                        LiveActivityCategory.TimerOrReminderDue,
                        "\uE787",
                        "Reminder due",
                        reminder.Title));
        }

        SystemEvents.DisplaySettingsChanged += OnSystemDisplayChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (_coordinator is not null)
        {
            _coordinator.SetMonitoringPaused(settings.IsMonitoringPaused);
            _coordinator.SetVisible(settings.IsOverlayVisible);
        }

        if (_clipboardMonitor is not null)
        {
            _clipboardMonitor.IsPaused = settings.IsMonitoringPaused;
            _clipboardMonitor.UpdateBlocklist(settings.ClipboardBlocklist);
        }

        if (_foregroundMonitor is not null)
        {
            _foregroundMonitor.IsPaused = settings.IsMonitoringPaused;
        }

        if (_deviceMonitor is not null)
        {
            _deviceMonitor.IsPaused = settings.IsMonitoringPaused;
        }

        if (_screenshotWatcher is not null)
        {
            _screenshotWatcher.IsPaused = settings.IsMonitoringPaused;
        }

        Dispatcher.BeginInvoke(() =>
        {
            ThemeManager.Apply(settings);
            _overlayWindow?.ApplySettings(settings);
            _settingsWindow?.SyncFromSettings(settings);
            SyncTrayState(settings);
            if (settings.IsMonitoringPaused && _screenTimeModule is not null)
            {
                _ = _screenTimeModule.PauseTrackingAsync(DateTimeOffset.UtcNow);
            }
        });
    }

    private void OnSystemDisplayChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() => _overlayWindow?.RefreshMonitorPlacement());
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _coordinator?.SetLocked(true);
            Dispatcher.BeginInvoke(() =>
            {
                if (_screenTimeModule is not null)
                {
                    _ = _screenTimeModule.PauseTrackingAsync(DateTimeOffset.UtcNow);
                }

                if (_settingsStore?.Current.ClearClipboardOnLock == true && _clipboardModule is not null)
                {
                    _ = _clipboardModule.ClearAllAsync();
                }
            });
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _coordinator?.SetLocked(false);
            Dispatcher.BeginInvoke(() =>
            {
                _overlayWindow?.RefreshMonitorPlacement();
                _foregroundMonitor?.SampleCurrentForeground();
            });
        }
    }

    private void OnSystemPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        switch (e.Mode)
        {
            case PowerModes.Suspend:
                _coordinator?.SetSuspended(true);
                Dispatcher.BeginInvoke(() =>
                {
                    if (_screenTimeModule is not null)
                    {
                        _ = _screenTimeModule.PauseTrackingAsync(DateTimeOffset.UtcNow);
                    }
                });
                break;
            case PowerModes.Resume:
                _coordinator?.SetSuspended(false);
                break;
            case PowerModes.StatusChange:
                TriggerImmediateTelemetrySample();
                break;
        }
    }

    private void HandlePowerBroadcast(int powerEvent)
    {
        switch (powerEvent)
        {
            case PbtApmSuspend:
                _coordinator?.SetSuspended(true);
                _ = _screenTimeModule?.PauseTrackingAsync(DateTimeOffset.UtcNow);
                break;
            case PbtApmResumeSuspend:
            case PbtApmResumeAutomatic:
                _coordinator?.SetSuspended(false);
                break;
            case PbtApmPowerStatusChange:
                TriggerImmediateTelemetrySample();
                break;
        }
    }

    private void TriggerImmediateTelemetrySample()
    {
        if (_coordinator is null || _overlayViewModel is null || _coordinator.IsPollingPaused)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            SystemSnapshot snapshot = _coordinator.CaptureSingleSampleNow();
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => _overlayViewModel.ApplySystemSnapshot(snapshot));
        });
    }

    private async Task ToggleMonitoringPausedAsync()
    {
        if (_settingsStore is null)
        {
            return;
        }

        await _settingsStore.UpdateAsync(s => s.IsMonitoringPaused = !s.IsMonitoringPaused).ConfigureAwait(true);
    }

    private async Task SetOverlayVisibilityAsync(bool visible)
    {
        if (_settingsStore is null)
        {
            return;
        }

        await _settingsStore.UpdateAsync(s => s.IsOverlayVisible = visible).ConfigureAwait(true);
    }

    private void SyncTrayState(AppSettings settings)
    {
        bool startup = _startupService?.IsEnabled() ?? settings.StartWithWindows;
        _trayIconService?.UpdateState(settings.IsOverlayVisible, settings.IsMonitoringPaused, startup);
    }

    private void OpenSettingsWindow()
    {
        if (_settingsStore is null || _monitorService is null || _startupService is null || _overlayWindow is null || _homeModule is null)
        {
            return;
        }

        if (_settingsWindow is not null && _settingsWindow.IsLoaded)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Activate();
            return;
        }

        SettingsViewModel vm = new(
            _settingsStore,
            _monitorService,
            _startupService,
            binding =>
            {
                bool ok = _overlayWindow.TryReRegisterHotkey(binding, out string message);
                return (ok, message);
            },
            _homeModule.HotkeyStatusText,
            _appPaths?.RootDirectory,
            clearClipboardAsync: () => ClearClipboardAndRefreshAsync(),
            clearScreenTimeAsync: () => ClearScreenTimeAndRefreshAsync(),
            clearCachesAsync: () => ClearCachesAndRefreshAsync(),
            clearAllDataAsync: () => ClearAllModuleDataAsync());

        _settingsWindow = new SettingsWindow(vm);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private async Task ClearClipboardAndRefreshAsync()
    {
        if (_clipboardModule is not null)
        {
            await _clipboardModule.ClearAllAsync().ConfigureAwait(true);
            _overlayViewModel?.SyncModuleSummaries();
        }
    }

    private async Task ClearScreenTimeAndRefreshAsync()
    {
        if (_screenTimeModule is not null)
        {
            await _screenTimeModule.ClearAllAsync().ConfigureAwait(true);
            _overlayViewModel?.SyncModuleSummaries();
        }
    }

    private async Task ClearCachesAndRefreshAsync()
    {
        if (_weatherModule is not null)
        {
            await _weatherModule.ClearCacheAsync().ConfigureAwait(true);
        }

        if (_convertersModule is not null)
        {
            await _convertersModule.ClearCacheAsync().ConfigureAwait(true);
        }

        _overlayViewModel?.SyncModuleSummaries();
    }

    private async Task ClearAllModuleDataAsync()
    {
        await ClearClipboardAndRefreshAsync().ConfigureAwait(true);
        await ClearScreenTimeAndRefreshAsync().ConfigureAwait(true);
        await ClearCachesAndRefreshAsync().ConfigureAwait(true);

        if (_timerEngine is not null)
        {
            await _timerEngine.ClearAllAsync().ConfigureAwait(true);
        }

        if (_calendarModule is not null)
        {
            await _calendarModule.ClearAllAsync().ConfigureAwait(true);
        }

        if (_notesModule is not null)
        {
            await _notesModule.ClearAllAsync().ConfigureAwait(true);
        }

        if (_shelfModule is not null)
        {
            await _shelfModule.ClearAllAsync().ConfigureAwait(true);
        }

        if (_linksModule is not null)
        {
            await _linksModule.ClearAllAsync().ConfigureAwait(true);
        }

        _overlayViewModel?.SyncModuleSummaries();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

        SystemEvents.DisplaySettingsChanged -= OnSystemDisplayChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;

        _logger?.LogInfo("Shutdown", "DeskDot shutting down.");

        _settingsWindow?.Close();
        _overlayViewModel?.ClearLiveActivities();
        _overlayWindow?.Close();
        _trayIconService?.Dispose();
        _hotkeyService?.Dispose();

        _clipboardMonitor?.Dispose();
        _foregroundMonitor?.Dispose();
        _deviceMonitor?.Dispose();
        _screenshotWatcher?.Dispose();
        _networkMonitor?.Dispose();
        _mediaMonitor?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _coordinator?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _metricsSampler?.Dispose();
        if (_notesModule is not null)
        {
            _notesModule.PersistNowAsync().GetAwaiter().GetResult();
            _notesModule.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        if (_screenTimeModule is not null)
        {
            _screenTimeModule.PauseTrackingAsync(DateTimeOffset.UtcNow).GetAwaiter().GetResult();
            _screenTimeModule.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        _linksModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _mediaModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _convertersModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _weatherModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _currencyClient?.Dispose();
        _weatherClient?.Dispose();
        _shelfModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _clipboardModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _calendarModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _timersModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _clockModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _timerEngine?.Dispose();
        _settingsStore?.Dispose();
        _systemModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _homeModule?.DisposeAsync().AsTask().GetAwaiter().GetResult();

        base.OnExit(e);
    }
}
