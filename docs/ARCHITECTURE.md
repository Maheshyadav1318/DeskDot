# DeskDot Architecture

Version: `3.0.0`
Target OS: Windows 10 (build 18362+) and Windows 11 (`x64`, optional `arm64`)
Runtime / Stack: .NET 8 (`net8.0-windows10.0.19041.0`, `SupportedOSPlatformVersion` `10.0.18362.0`), C# 12, WPF, WinForms (`NotifyIcon` only), `CommunityToolkit.Mvvm`

---

## 1. Design Principles and Hard Constraints

1. **Zero-install portable execution**: Published as a self-contained single-file executable (`PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`, `EnableCompressionInSingleFile=true`) requiring no preinstalled .NET runtime, VC++ redistributable, WebView2, kernel drivers, or Windows services.
2. **Standard-user execution**: No UAC elevation, no COM registration, no `HKLM` writes. Optional startup uses `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` pointing to `Environment.ProcessPath`.
3. **Pure OS APIs and pure managed packages**:
   - Win32 interop uses hand-written `[LibraryImport]` P/Invoke declarations in `DeskDot.Platform`.
   - WinRT interop uses built-in Windows SDK projections (`Windows.Media.Control`, `Windows.Devices.Enumeration`) via `net8.0-windows10.0.19041.0`.
   - No embedded web views, no native third-party DLLs, no hardware/kernel drivers.
4. **Live truth, zero fake data**: Every displayed metric comes from a live OS source or verified external feed. If a source fails, the UI reports `Unavailable` with a concise reason rather than zeroing or faking values.
5. **Non-blocking UI**: The WPF STA dispatcher never performs blocking disk I/O, network I/O, or synchronous contention loops.
6. **Strict privacy and security**:
   - No telemetry, crash upload, analytics, or auto-update checks.
   - No listening sockets or local HTTP/IPC servers (single instance uses a named kernel `Mutex`).
   - Only two external HTTPS endpoints exist in the entire codebase (Weather via Open-Meteo, Currency via Frankfurter ECB), both strictly user-initiated or refresh-governed and documented in `PRIVACY.md`.

---

## 2. Solution Layout and Dependencies

```text
Deskdot/
├── Directory.Build.props       # Nullable, TreatWarningsAsErrors, AnalysisLevel=latest, Version=3.0.0
├── .editorconfig               # C# 12 formatting, file-scoped namespaces, naming & analyzer rules
├── .gitignore
├── DeskDot.sln                 # Added in M1
├── src/
│   ├── Core/                   # DeskDot.Core (net8.0-windows10.0.19041.0, NO UI)
│   │   ├── Engine/             # RealTimeCoordinator, RingBuffer<T>, LiveActivityQueue
│   │   ├── Diagnostics/        # Bounded non-sensitive OperationalLogger (%LOCALAPPDATA%\DeskDot\logs\)
│   │   ├── Modules/            # IModule contract and 13 module services/state models
│   │   ├── Security/           # IDataProtector, DPAPI protector, URL/blocklist validators
│   │   ├── Storage/            # Atomic JSON stores under %LOCALAPPDATA%\DeskDot\
│   │   └── Network/            # Bounded HTTPS clients for Open-Meteo & Frankfurter
│   ├── Platform/               # DeskDot.Platform (net8.0-windows10.0.19041.0, LibraryImport + WinRT)
│   │   ├── Interop/            # Hand-written LibraryImport Win32 declarations & structs
│   │   ├── Windowing/          # Overlay styles, monitor/DPI placement, fullscreen detection
│   │   ├── Input/              # Global hotkey registration, clipboard message-only STA pump
│   │   ├── Monitoring/         # SetWinEventHook foreground tracker, screenshots watcher, perf/sys
│   │   ├── Media/              # GSMTC WinRT wrapper
│   │   ├── Devices/            # WinRT DeviceWatcher wrapper
│   │   └── Startup/            # HKCU Run registry helper & named Mutex single-instance guard
│   ├── Setup/                  # DeskDot.Setup (self-contained WPF per-user Windows installer & uninstaller)
│   │   ├── InstallEngine.cs    # Payload extraction, upgrade process stop, HKCU ARP + shortcuts
│   │   └── ShellLinkHelper.cs  # Native IShellLinkW/IPersistFile COM .lnk creator
│   └── App/                    # DeskDot.App (WPF + WinForms NotifyIcon, UseWPF & UseWindowsForms)
│       ├── Shell/              # OverlayWindow (PathGeometry notch, morph animations, hover intent)
│       ├── Tray/               # NotifyIcon lifecycle & Explorer TaskbarCreated recovery
│       ├── Views/              # Module DataTemplates, SettingsWindow, LiveActivity toast view
│       ├── Themes/             # ResourceDictionaries (Black, Warm Dark, Vivid, Light)
│       └── App.xaml(.cs)       # Composition root, SystemEvents wiring, exception boundaries
├── tests/
│   └── Core.Tests/             # DeskDot.Core.Tests (xUnit tests for Core & Platform contracts)
├── docs/                       # ARCHITECTURE.md, PRIVACY.md, SECURITY.md, TESTING.md, CHANGELOG.md
└── scripts/                    # build.ps1 (restore, build, test, audit, publish, sha256)
```

### Dependency Graph

```text
DeskDot.App  ───►  DeskDot.Platform  ───►  DeskDot.Core
                                                ▲
DeskDot.Core.Tests  ────────────────────────────┴─── (and DeskDot.Platform for integration tests)
```

- `DeskDot.Core` has **zero** references to `PresentationFramework`, `PresentationCore`, `WindowsBase`, or `System.Windows.Forms`. Image encoding/conversion for File Shelf exposes an `IImageConverter` port in `Core`, implemented in `App` using WPF `BitmapDecoder` / `BitmapEncoder`.

### NuGet Package Justification

| Package | Project(s) | License / Type | Justification |
|---|---|---|---|
| `CommunityToolkit.Mvvm` | `Core`, `App` | MIT, pure managed | Explicitly approved for MVVM `ObservableObject`, source-generated `[ObservableProperty]` / `[RelayCommand]`. |
| `System.Diagnostics.PerformanceCounter` | `Platform` | MIT, pure managed | Explicitly approved; used exclusively for `PhysicalDisk` `"% Idle Time"` `"_Total"` calculation (`100 - idle`, clamped `0..100`). |
| `System.Security.Cryptography.ProtectedData` | `Core` | MIT, pure managed | Official .NET pure-managed wrapper over Windows DPAPI (`CryptProtectData` / `CryptUnprotectData` with `DataProtectionScope.CurrentUser`). Ships zero native binaries and matches the inbox `Microsoft.WindowsDesktop.App` assembly, allowing `Core` to encrypt/decrypt clipboard items per entry without referencing WPF/WinForms. |
| `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` | `Core.Tests` | Apache-2.0 / MIT | Test-only packages (never shipped in release single-file executable). |

---

## 3. Core Window and OS Shell Integration (`M1`)

1. **Non-activating Topmost Overlay (`OverlayWindow`)**:
   - WPF properties: `WindowStyle="None"`, `AllowsTransparency="True"`, `Background="Transparent"`, `ShowInTaskbar="False"`, `Topmost="True"`, `ResizeMode="NoResize"`.
   - Win32 extended styles applied in `OnSourceInitialized`: `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` (hides from Alt+Tab and prevents window activation on hover or button clicks).
   - **Typing without stealing focus unnecessarily**: Clicking standard action buttons, module tabs, media controls, or hovering never activates the overlay (`WM_MOUSEACTIVATE` returns `MA_NOACTIVATE`). Only when the user explicitly clicks an editable `TextBox` inside the expanded notch (e.g. Clipboard search, Notes editor, Weather city entry, Converters input, Links search, Reminders input) does the `HwndSource` hook permit temporary activation (`MA_ACTIVATE`) for keyboard input; pressing `Esc`, collapsing the notch, or clicking outside immediately restores `WS_EX_NOACTIVATE` and avoids grabbing focus unprompted.
   - **Settings Window**: Opened from the tray menu or notch settings button as a separate standard non-topmost window (`SettingsWindow`) so long-form text editing (blocklist, hotkey, startup) uses normal Windows focus semantics.
2. **DPI, Multi-Monitor, and Taskbar Handling**:
   - Application manifest declares `<dpiAwareness>PerMonitorV2</dpiAwareness>`.
   - Target monitor selection (`Primary` or specific `DeviceName` from `Settings`) uses `EnumDisplayMonitors` + `GetMonitorInfoW` + `GetDpiForMonitor` (`shcore.dll`).
   - Window top edge aligns flush to `MonitorBounds.Top` (physical screen edge, or work-area top if a top-docked taskbar occupies the top edge so the taskbar is never obscured). Horizontal center aligns to `(MonitorBounds.Left + MonitorBounds.Right) / 2` converted to WPF DIPs via the monitor's DPI scale factor.
   - Listens to `WM_DPICHANGED`, `WM_DISPLAYCHANGE`, `SystemEvents.DisplaySettingsChanged`, and `WM_SETTINGCHANGE` (`SPI_SETWORKAREA`) to recalculate position immediately without flicker.
3. **Custom Notch Geometry and Animation**:
   - Rendered via a single custom `Path` (`StreamGeometry` / `PathGeometry` regenerated smoothly on size interpolation or bound via dependency properties): flat top edge flush with the screen top, concave inverse quadratic/cubic fillets curving into the top edge, vertical/curved flanks, and rounded bottom corners.
   - Collapsed size: default `200 × 32` DIPs (configurable). Expanded size: default `640 × 200` DIPs (configurable) plus an integrated bottom module dock.
   - Morph transition: `280 ms` (`250–350 ms` range) eased animation (`CubicEase` / spring-like curve) animating width, height, corner radii, and content opacity at 60 fps (`CompositionTarget` / storyboard).
4. **Input, Hover Intent, Hotkey, and Fullscreen Auto-Hide**:
   - Hover intent: `120 ms` (configurable) `DispatcherTimer` debounce before expanding on `MouseEnter`; `400 ms` (configurable) debounce after `MouseLeave` (cancelled if pointer re-enters or a context popup/text box is active).
   - Global hotkey: `RegisterHotKey` (default `Ctrl+Alt+Space`, configurable) toggles expand/collapse. `Esc` collapses when expanded.
   - Fullscreen auto-hide: Before showing/expanding or on foreground-change notifications (plus lightweight check while visible), queries `SHQueryUserNotificationState` (`shell32.dll`). When `QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`, or `QUNS_PRESENTATION_MODE` is reported and auto-hide is enabled, the pill smoothly hides (`Opacity = 0`, `IsHitTestVisible = false`, or `Visibility.Collapsed`) and restores once normal state resumes.
5. **Tray Icon & Single Instance**:
   - Single-instance enforcement via `new Mutex(initiallyOwned: true, @"Local\DeskDot.SingleInstance.Mutex", out bool createdNew)`. Secondary launches exit cleanly.
   - WinForms `NotifyIcon` provides context menu: `Show / Hide`, `Pause monitoring` (checked toggle), `Settings`, `Start with Windows` (checked toggle), `Quit`.
   - Subscribes to registered Windows message `"TaskbarCreated"` on the top-level `HwndSource` so if `explorer.exe` restarts, the tray icon and topmost Z-order (`SetWindowPos(HWND_TOPMOST)`) are automatically re-registered.

---

## 4. Module Inventory (`IModule`, `M3–M5`)

Every module implements `IModule`:
- Metadata: `string Id`, `string DisplayName`, `string IconGlyph` (Segoe Fluent Icons / Segoe MDL2 Assets PUA codepoint)
- State: `bool IsEnabled`, `int Order`, `ModuleAvailability Availability` (`Available`, `Degraded`, `Unavailable`), `string? StatusReason`
- Lifecycle: `Task InitializeAsync(CancellationToken ct)`, `Task OnActivatedAsync(CancellationToken ct)`, `void OnSystemSnapshot(SystemSnapshot snapshot)`, `void OnClockTick(DateTimeOffset localNow)`, `ValueTask DisposeAsync()`

| # | Module ID | Name | Core Capabilities & Live Sources | Persistence File |
|---|---|---|---|---|
| 1 | `home` | Home | Live summary cards for Screen Time, System, Weather, active Focus Timer, latest 3 Clipboard items, and pinned Note. Cards for disabled modules are automatically hidden. | None (aggregates live state) |
| 2 | `system` | System | Live CPU %, RAM (% + used/total GB), Disk activity % (`100 - % Idle Time`) + per-drive free space, Network DL/UL throughput + active adapter + online state, Battery (% / charging / time remaining), System uptime, 60-sample sparklines. | None (60-sample in-memory ring buffers) |
| 3 | `clock` | Clock | Second-aligned digital & analog local clock plus configurable World Clocks via `TimeZoneInfo`. | `settings.json` (world clock zone IDs) |
| 4 | `timers` | Timers | Focus / Pomodoro presets & custom countdowns, plus high-precision `Stopwatch`. Persists UTC absolute target end timestamps (`DateTimeOffset`) so active timers survive restart. Plays system alert sound and emits Live Activity on completion. | `timers.json` |
| 5 | `calendar` | Calendar & Reminders | Local reminders with due-time alert (Live Activity + system sound) and pure-C# RFC 5545 `.ics` (`VEVENT`) file importer via file picker. No online calendar accounts. | `reminders.json` |
| 6 | `weather` | Weather | Manual town search via Open-Meteo Geocoding API and forecast via Open-Meteo Forecast API (no API key, no IP/GPS geolocation). Current conditions, hourly chart, 5-day high/low, humidity, wind, UV, sunrise/sunset, °C/°F toggle, `"Updated HH:mm"` label, stale marker. | `settings.json` (chosen location/units) + `weather-cache.json` |
| 7 | `clipboard` | Clipboard History | Event-driven capture (`Text`, `Link`, `Image`, `FileDrop`). Search, category filters (`All`/`Text`/`Images`/`Links`), pin, delete, copy back, drag-out (`DoDragDrop`). Honors `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory == 0`, and user password-manager process blocklist. Per-item DPAPI (`CurrentUser`) encryption, default 200-item cap, auto-expire, Pause, Clear all, optional Clear on lock. | `clipboard.json` (DPAPI-encrypted per item) |
| 8 | `notes` | Notes | Quick notes with interactive checklists (`[ ]` / `[x]`), pin-to-Home toggle, timestamped local storage. | `notes.json` |
| 9 | `shelf` | File Shelf | Drag-and-drop file parking storing **path references only** (never copies or auto-executes files), multiple named shelves, drag-out to other apps, offline image conversion (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`) via WPF encoders (`IImageConverter`). | `shelves.json` |
| 10 | `converters` | Converters | Offline unit conversion (Length, Mass, Temperature, Volume, Area, Speed, Time, Data Storage) + ECB currency conversion via Frankfurter API cached daily with visible `"as of YYYY-MM-DD"` date and clear offline state. | `currency-cache.json` |
| 11 | `links` | Links | Saved `http://`/`https://` quick links + web search input with selectable search-engine chips. | `links.json` |
| 12 | `media` | Media | WinRT GSMTC current session (`Title`, `Artist`, `Album`, `Thumbnail` artwork, timeline progress, Play/Pause/Next/Previous). Mini progress bar rendered in collapsed pill while playing. | None (live GSMTC session) |
| 13 | `screentime` | Screen Time | Foreground process name (`QueryFullProcessImageNameW` executable stem only — **never** window titles or screenshots) and elapsed duration via `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)`. Daily totals, top apps, 7-day chart. | `screentime.json` |

---

## 5. Data Flow and Threading Model

### Architectural Data Flow

```text
  [Win32 / WinRT / FileSystem / HTTPS Sources]
        │
        ├─ Events (HWND_MESSAGE STA): WM_CLIPBOARDUPDATE ──► Filter + DPAPI ──► ClipboardModule
        ├─ Events (UI STA Hook): EVENT_SYSTEM_FOREGROUND, WM_HOTKEY, WM_POWERBROADCAST, SystemEvents
        ├─ Events (WinRT Callbacks): GSMTC SessionManager, DeviceWatcher
        ├─ Events (FileSystemWatcher): Screenshot folder (300 ms debounce)
        ├─ Polled Background Loop (1 Hz expanded / 0.2 Hz collapsed / paused):
        │       GetSystemTimes + GlobalMemoryStatusEx + PerformanceCounter + NetworkInterface + GetSystemPowerStatus
        │       ──► RingBuffers (60 samples) ──► Immutable SystemSnapshot
        │                                               │
        └─► RealTimeCoordinator ──► Single Batched Dispatcher.BeginInvoke ──► Modules + OverlayViewModel ──► WPF Bindings
                                                                          └──► LiveActivityQueue (3 s toast queue)
```

### Thread Ownership and Non-Blocking Guarantees

| Execution Context | Ownership | Strict Rules |
|---|---|---|
| **UI Thread (Main WPF STA)** | `OverlayWindow`, `SettingsWindow`, `NotifyIcon`, `HwndSource` (`WM_HOTKEY`, `WM_POWERBROADCAST`, `WM_DISPLAYCHANGE`, `WM_DPICHANGED`, `TaskbarCreated`), `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)`, `SystemEvents`, `ObservableObject` property notifications | **Never blocks.** Zero synchronous `File.*`, zero `HttpClient.Result`, zero `Thread.Sleep`. Receives at most one batched telemetry update per tick (`DispatcherPriority.DataBind`), and ViewModels raise `PropertyChanged` only when values change. |
| **Clipboard STA Thread (`HWND_MESSAGE`)** | Dedicated hidden message-only Win32 window created with `HWND_MESSAGE` (`-3`) running `GetMessageW` pump for `AddClipboardFormatListener` (`WM_CLIPBOARDUPDATE`) | Isolates `OpenClipboard` contention retries (`CLIPBRD_E_CANTOPEN`, async/short bounded retry) and exclusion-format inspection off the 60 fps UI render thread. Encrypts items via DPAPI and hands immutable DTOs to `ClipboardModule`. |
| **Telemetry & Clock Worker Tasks (ThreadPool)** | `PeriodicTimer`-driven `SystemTelemetrySampler` (1 Hz expanded / 5 s collapsed / paused) and wall-clock second-aligned timer (`1000 - utcNow.Millisecond` phase lock) | Reads Win32 counters, updates `RingBuffer<double>(60)` instances under a micro-lock, builds an immutable `SystemSnapshot`, and posts one batched update to the UI dispatcher. |
| **Async I/O & Storage Workers (ThreadPool)** | `JsonStore<T>` (per-file `SemaphoreSlim(1, 1)`), `OpenMeteoClient`, `FrankfurterClient`, `ScreenshotWatcher` 300 ms debouncer | All persistence uses atomic writes (`<file>.tmp` -> `FlushToDisk` -> `File.Move(overwrite: true)`). All HTTP calls use a shared `SocketsHttpHandler` (`PooledConnectionLifetime = 5 min`, `Timeout = 10 s`, `1 MiB` response cap). |
| **WinRT Async Callbacks (MTA)** | `GlobalSystemMediaTransportControlsSessionManager` & `DeviceWatcher` | Reads session metadata / artwork stream / device properties asynchronously, converts to immutable records, and marshals to `RealTimeCoordinator`. |

> **Why `WM_POWERBROADCAST` is on the main `HwndSource` rather than `HWND_MESSAGE`**: Windows only delivers top-level broadcast messages (`WM_POWERBROADCAST`, `WM_DISPLAYCHANGE`, `WM_SETTINGCHANGE`, `TaskbarCreated`) to top-level windows, never to `HWND_MESSAGE` message-only windows. Placing clipboard monitoring on `HWND_MESSAGE` and power/display/hotkey handling on the top-level WPF `HwndSource` (supplemented by `Microsoft.Win32.SystemEvents`) guarantees reliable reception across sleep/resume, monitor hotplug, and Explorer restarts.

---

## 6. Event-vs-Polling Signal Matrix

| Signal | Mode | Underlying API / Mechanism | Cadence / Trigger | Pause / Idle Behavior |
|---|---|---|---|---|
| **Clipboard changes** | Event-driven | `AddClipboardFormatListener` on `HWND_MESSAGE` (`WM_CLIPBOARDUPDATE`) | Immediate on copy/cut | Ignored while `Pause monitoring` is active; optional clear on session lock |
| **Foreground app** | Event-driven | `SetWinEventHook(EVENT_SYSTEM_FOREGROUND, WINEVENT_OUTOFCONTEXT)` + `QueryFullProcessImageNameW` | Immediate on active window change | Accounting closed on lock/suspend and paused when monitoring is paused |
| **Media playback** | Event-driven | WinRT `GlobalSystemMediaTransportControlsSessionManager` (`CurrentSessionChanged`, `MediaPropertiesChanged`, `PlaybackInfoChanged`, `TimelinePropertiesChanged`) | Immediate on track/state/seek changes | Timeline elapsed interpolated locally only while `Playing`; stopped on pause/suspend |
| **Bluetooth / USB devices** | Event-driven | WinRT `DeviceInformation.CreateWatcher` (`Added`, `Updated`, `Removed`) for Bluetooth & USB PnP classes | Immediate on connect/disconnect/battery property update | Suppressed notifications when Live Activity toggle disabled or monitoring paused |
| **Power & Battery state change** | Event-driven | `SystemEvents.PowerModeChanged` + `WM_POWERBROADCAST` (`PBT_APMSUSPEND`, `PBT_APMRESUMESUSPEND`, `PBT_APMPOWERSTATUSCHANGE`) + `GetSystemPowerStatus` | Immediate on AC/battery switch or sleep/resume | Suspends polling timers on `PBT_APMSUSPEND`, resets delta baselines on resume |
| **Network availability** | Event-driven | `NetworkChange.NetworkAvailabilityChanged` & `NetworkChange.NetworkAddressChanged` | Immediate on link up/down or IP change | Updates online/offline flag and resets active interface reference |
| **Screenshots saved** | Event-driven | `FileSystemWatcher` (`NotifyFilters.FileName \| CreationTime`, 300 ms debounce) on Windows Screenshots folder | Immediate when `.png`/`.jpg` screenshot finalizes | Ignored when paused or screenshot Live Activity disabled |
| **Session lock & Display changes** | Event-driven | `SystemEvents.SessionSwitch`, `SystemEvents.DisplaySettingsChanged`, `WM_DISPLAYCHANGE`, `WM_DPICHANGED` | Immediate on lock/unlock or monitor/DPI change | Polling paused while locked; optional clipboard clear on lock; overlay repositions on unlock/display change |
| **Fullscreen detection** | Hybrid (Event + lightweight check) | `SHQueryUserNotificationState` (`shell32.dll`) | Checked on foreground change (`EVENT_SYSTEM_FOREGROUND`) + 1 s check only while overlay is shown/hovering | Not polled while hidden/locked/paused |
| **CPU %** | Polled | `GetSystemTimes` (`idleTime`, `kernelTime`, `userTime`) delta | **1 Hz** expanded, **every 5 s** collapsed | **Paused** when hidden, session locked, suspended, or monitoring paused |
| **RAM usage** | Polled | `GlobalMemoryStatusEx` (`ullTotalPhys`, `ullAvailPhys`) | **1 Hz** expanded, **every 5 s** collapsed | **Paused** when hidden, locked, suspended, or paused |
| **Disk activity & Free space** | Polled | `PerformanceCounter("PhysicalDisk", "% Idle Time", "_Total")` (`100 - idle`, clamped `0..100`) + `DriveInfo.GetDrives()` | **1 Hz** expanded, **every 5 s** collapsed (drive free space refreshed every 5 s / on expand) | **Paused** when hidden, locked, suspended, or paused |
| **Network throughput** | Polled | `NetworkInterface.GetIPv4Statistics()` (`BytesReceived`, `BytesSent`) delta over elapsed `Stopwatch` seconds | **1 Hz** expanded, **every 5 s** collapsed | **Paused** when offline, hidden, locked, suspended, or paused |
| **Battery metrics** | Polled | `GetSystemPowerStatus` (`BatteryLifePercent`, `ACLineStatus`, `BatteryLifeTime`) | **1 Hz** expanded, **every 5 s** collapsed (plus instant update on `WM_POWERBROADCAST`) | **Paused** when hidden, locked, suspended, or paused |
| **Wall Clock & Timers** | Polled (phase-locked) | Phase-aligned second boundary (`1000 - DateTimeOffset.UtcNow.Millisecond`) + `Stopwatch` for timer/stopwatch accuracy | **1 Hz** on wall-clock second boundary while visible/timers active | Timers persist UTC end times; missed expirations fire immediately on unlock/resume |
| **Weather forecast** | Polled (low-frequency) | Open-Meteo HTTPS API (`HttpClient`) | On expand (if >15 min old or unset) and every **15 min** while online | Skips network calls offline; displays cached forecast with stale marker and `"Updated HH:mm"` |
| **Currency rates** | Polled (daily cache) | Frankfurter ECB HTTPS API (`HttpClient`) | Once per UTC/ECB day when Converters active & online | Uses cached rates offline with explicit `"as of YYYY-MM-DD"` and offline badge |

---

## 7. Live Activities Queue (`M6`)

- **Queueing**: `LiveActivityQueue` maintains a bounded FIFO queue (max 8 pending events, collapsing duplicate rapid updates of the same category within 500 ms).
- **Display**: Each toast occupies the collapsed pill for `3.0 seconds` (with subtle entry/exit morph) and displays an icon glyph, concise single-line title, and optional subtitle/action.
- **User Toggles**: Every trigger category is independently toggleable in Settings:
  1. Clipboard copied (`Text` / `Link` / `Image` / `File`)
  2. Screenshot saved (shows filename-free `"Screenshot saved"` or safe count/format without logging path)
  3. Bluetooth / USB device connected (shows battery % **only** if device `Properties` explicitly reports `System.Devices.Aep.Bluetooth.BatteryLevel` or equivalent live property)
  4. Timer or Reminder due
  5. Charger plugged in / unplugged or Low battery warning
  6. Media track changed (title & artist)
- **Precedence**: In collapsed state, the active toast renders in the pill; when the notch expands, the expanded workspace remains primary while displaying a compact header badge until the toast's 3-second timer expires.

---

## 8. Failure Handling Per Component and Module

No module silently swallows errors into fake zeros or dummy values. Every module propagates structured failure status (`ModuleAvailability.Unavailable` + human-readable reason) when a backing source fails.

| Component / Module | Potential Failure Mode | Handling & User-Visible Behavior | Recovery |
|---|---|---|---|
| **Overlay Window (`M1`)** | Configured monitor disconnected; DPI invalid; `RegisterHotKey` conflict with another app; `SHQueryUserNotificationState` error | Falls back to primary monitor; logs non-sensitive diagnostic code; notifies user in Settings (`Hotkey already registered by another app`); treats failed fullscreen query as non-fullscreen rather than hiding permanently. | Automatic on `WM_DISPLAYCHANGE` / `Settings` hotkey update. |
| **Tray Icon** | `explorer.exe` crash/restart | Subscribes to `"TaskbarCreated"` message and re-registers `NotifyIcon` (`Visible = false -> true`) and topmost placement. | Automatic immediately after Explorer restarts. |
| **Home** | One or more modules disabled or `Unavailable` | Disabled module cards are omitted from layout; `Unavailable` modules surface their genuine status text inside their card. | Automatic as modules recover/enable. |
| **System** | `PerformanceCounter("PhysicalDisk", ...)` disabled/corrupt counter registry (`InvalidOperationException` / `Win32Exception`); no battery (desktop PC); no active NIC | Disk card shows `Unavailable (Performance counter disabled)` while CPU/RAM/Network continue working; Battery shows `No battery detected` on AC desktops; Network shows `Offline` when link down. Never emits fake `0%` on counter failure. | Retries counter initialization lazily on next expand (throttled to once per 60 s). |
| **Clock** | Saved `TimeZoneInfo` ID missing/corrupt in OS registry | Marks that specific world clock entry `Unavailable (Time zone not found)` without breaking other clocks. | User can remove/re-select zone in Clock settings. |
| **Timers** | `timers.json` corrupt; system clock jumps backward; audio device muted/unavailable | Corrupt store backed up as `.corrupt` and reset cleanly; active countdown durations rely on `Stopwatch` deltas in-session and UTC timestamps across restarts; `MessageBeep` failure never crashes completion toast. | Immediate. |
| **Calendar & Reminders** | Malformed/unsupported `.ics` file; oversized file (>5 MB) | Rejects oversized/invalid files with clear validation error message in module UI; skips unparseable individual `VEVENT` blocks while reporting imported vs skipped counts. | User selects a valid `.ics` file. |
| **Weather** | Offline; DNS/TLS failure; HTTP 4xx/5xx; timeout (>10 s); malformed JSON; no city configured yet | If no town saved: clean empty state (`"Enter a city or town to load live weather"`). On network error with cache: keeps last valid data with `"Updated HH:mm · Stale (Offline/Error)"`. On error without cache: shows `Unavailable (<reason>)`. | Auto-retries on `NetworkAvailabilityChanged` (online) or manual Refresh / 15-min timer. |
| **Clipboard History** | Another process holds `OpenClipboard` lock; DPAPI `CryptUnprotectData` fails (e.g. corrupt payload or migrated profile); image exceeds memory cap (10 MB) | Retries `OpenClipboard` up to 3 times asynchronously (25 ms spacing) without stalling UI; skips unreadable/corrupt individual history entries while preserving valid entries; caps oversized clipboard bitmaps with informative entry skip. | Next clipboard event / manual retry. |
| **Notes** | Disk full / permission error writing `notes.json` | Keeps edits in memory, surfaces non-blocking inline save error banner (`"Unable to save notes: <reason>"`), retries on next edit. | Retries write via atomic `JsonStore`. |
| **File Shelf** | Shelved target file moved, renamed, or deleted on disk; invalid/unsupported image format during conversion | Card displays `"Missing on disk"` with option to remove reference; image converter surfaces exact decode/encode failure without deleting source file. | User removes missing entry or selects valid target. |
| **Converters** | Offline or Frankfurter API failure/timeout | Offline unit converter remains 100% functional; Currency tab uses cached rates if available (`"Rates as of YYYY-MM-DD · Offline"`), or shows `Unavailable (Currency rates require internet on first load)` if no cache exists. | Retries when online on next Currency tab activation / daily refresh. |
| **Links** | Invalid URL entered; user removes default browser association | Validates `Uri.TryCreate` + allows only `http`/`https` schemes (rejects `file:`, `javascript:`, `cmd:`, etc.); surfaces error if shell launch fails. | Immediate user feedback. |
| **Media** | No active media session; `GlobalSystemMediaTransportControlsSessionManager.RequestAsync()` fails on restricted SKU | Shows clean empty state (`"No active media playback"`), hides collapsed progress bar; if GSMTC initialization fails, displays `Unavailable (<reason>)`. | Re-queries on session change or module expand. |
| **Screen Time** | Protected/elevated foreground process denies `OpenProcess` handle (`ERROR_ACCESS_DENIED`) | Records fallback identifier `"Protected System App"` (or skips elevation probe cleanly without throwing) — **never** falls back to capturing window titles. | Automatic on next foreground switch. |

---

## 9. Security and Privacy Architecture

- **Outbound Network Allowlist**:
  1. `https://geocoding-api.open-meteo.com/v1/search` — sends only user-entered city query string, count, and language.
  2. `https://api.open-meteo.com/v1/forecast` — sends only selected coordinates, unit preference, and forecast fields.
  3. `https://api.frankfurter.dev/v1/latest` — fetches daily ECB currency exchange rates (no user identifiers).
- **HTTP Hardening**: Enforces HTTPS (`Uri.UriSchemeHttps`), `10 s` request timeout, `1 MiB` max response size limit, `JsonSerializerOptions` with strict `MaxDepth = 32`, and range validation on all parsed numbers.
- **No Listening Ports**: App uses zero `TcpListener`, `HttpListener`, `UdpClient`, or `Socket` server bindings (`netstat -ano` shows zero listening ports owned by `DeskDot`).
- **Sensitive Data Hygiene**:
  - Clipboard entries checked against `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory == 0`, and process blocklist before capture.
  - Every retained clipboard payload is encrypted individually using `ProtectedData.Protect(bytes, entropy, DataProtectionScope.CurrentUser)`.
  - Diagnostic logs (if enabled) record only operational error codes/categories — **never** clipboard text/images, shelved filenames/paths, or window titles.
