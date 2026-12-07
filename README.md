# DeskDot

DeskDot is a zero-install, native WPF Dynamic Island / notch productivity overlay for **Windows 10 (build 18362+)** and **Windows 11**. It runs as a single portable executable for standard users without requiring a preinstalled .NET runtime, WebView2, browser engine, background Windows service, or administrator rights.

---

## Key Capabilities

- **Adaptive Notch Overlay (`M1`)**: Borderless transparent topmost window (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`) anchored top-center on the chosen monitor with `PerMonitorV2` DPI awareness, custom concave-corner `PathGeometry`, hover-intent expand/collapse, configurable global hotkey (`Ctrl+Alt+Space`), `Esc` collapse, fullscreen auto-hide (`SHQueryUserNotificationState`), single-instance mutex, and system tray controls (`NotifyIcon`).
- **Real-Time Telemetry Engine (`M2`)**: Event-driven OS monitoring for clipboard (`AddClipboardFormatListener` on `HWND_MESSAGE`), foreground apps (`SetWinEventHook`), media (`GSMTC`), Bluetooth/USB devices (`DeviceWatcher`), screenshots (`FileSystemWatcher`), power/network/lock events, plus throttled CPU, RAM, disk activity, network throughput, and battery polling (`1 Hz` expanded, `0.2 Hz` collapsed, paused on lock/suspend/hidden).
- **13 Toggleable & Reorderable Modules (`M3–M5`)**:
  1. **Home**: Live overview cards for Screen Time, System, Weather, Focus Timer, Latest Clipboard, and Pinned Note (disabled module cards hide automatically).
  2. **System**: CPU, RAM, Disk activity + drive free space, Network DL/UL + adapter state, Battery, uptime, and 60-sample sparklines.
  3. **Clock**: Analog & digital local clock plus `TimeZoneInfo` world clocks.
  4. **Timers**: Focus/Pomodoro presets, persistent custom countdowns (`Stopwatch`-accurate with persisted UTC target times), and lap-capable stopwatch.
  5. **Calendar**: Local reminders with due notifications and offline `.ics` (`VEVENT`) file import.
  6. **Weather**: Open-Meteo geocoding & 5-day/hourly forecast from a user-entered town name only (no IP lookup or GPS), °C/°F toggle, and freshness/stale status.
  7. **Clipboard History**: Per-item DPAPI-encrypted (`CurrentUser`) history for text, links, images, and file drops with search, filters, pinning, copy-back, external drag-out, exclusion flag enforcement, password-manager blocklist, retention cap/expiry, and clear-on-lock.
  8. **Notes**: Quick local notes with interactive checklists and pin-to-Home support.
  9. **File Shelf**: Drop-to-park file references across multiple named shelves (never copies or executes files), drag-out, and offline image format conversion (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`) via WPF encoders.
  10. **Converters**: Offline unit conversion (`Length`, `Mass`, `Temperature`, `Data Storage`, `Speed`, `Time`) + daily cached ECB currency conversion via Frankfurter (`As of YYYY-MM-DD (ECB)`).
  11. **Links**: Saved `http://`/`https://` bookmarks and quick web search with selectable engine chips.
  12. **Media**: Active WinRT GSMTC playback metadata, album art, interpolated progress bar, and transport controls (`Previous`, `Play/Pause`, `Next`) + collapsed pill progress indicator.
  13. **Screen Time**: Foreground process stem name and active duration only (never window titles or screenshots), with daily Top Apps and 7-day chart.
- **Queued Live Activities (`M6`)**: 3-second FIFO notification toasts inside the pill, independently toggleable across all 6 event triggers.
- **Settings (`M7`)**: General, Notch, Appearance (themes, outline, accent color), Modules (toggle + drag-to-reorder), Live Activities, Privacy (blocklist, retention, pause, clear data, outbound network table), and About.

---

## Quick Start (Build & Release)

Prerequisites to build from source: **.NET 8 SDK** (`8.0.x`) on Windows.

```powershell
# Run full restore, Release build (0 warnings), unit tests, vulnerability audit,
# single-file self-contained publish, and SHA-256 generation:
.\scripts\build.ps1
```

Outputs are written to:
- `dist\DeskDot-v3.0.0-win-x64.exe` (self-contained portable executable)
- `dist\DeskDot-v3.0.0-win-x64.exe.sha256`
- `dist\DeskDot-Setup-v3.0.0-win-x64.exe` (self-contained per-user Windows Setup Wizard & Uninstaller — no admin rights or `.NET` install required)
- `dist\DeskDot-Setup-v3.0.0-win-x64.exe.sha256`

### Installation Options for End Users
1. **Standard Windows Installer (Recommended)**: Run `DeskDot-Setup-v3.0.0-win-x64.exe`. Installs per-user under `%LOCALAPPDATA%\Programs\DeskDot\`, adds Start Menu and optional Desktop shortcuts, optionally enables Windows sign-in startup, and registers in Windows **Settings -> Installed apps** (`DeskDot-Uninstall.exe`). Supports unattended deployment with `/S` (or `--silent`, plus `--install-dir <path>`, `--no-desktop`, `--startup`, `--launch`, and `--uninstall --purge-data`).
2. **Portable Zero-Install Binary**: Run `DeskDot-v3.0.0-win-x64.exe` directly from any folder with zero installation steps. Launching DeskDot while it is already running smoothly reveals and expands the overlay (or opens Settings with `--settings`).

To include an optional `win-arm64` build:

```powershell
.\scripts\build.ps1 -IncludeArm64
```

---

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Privacy Policy & Network Inventory](docs/PRIVACY.md)
- [Security Architecture](docs/SECURITY.md)
- [Testing & Verification Guide](docs/TESTING.md)
- [Changelog](docs/CHANGELOG.md)
- [Contributing](CONTRIBUTING.md)
- [License (MIT)](LICENSE)
