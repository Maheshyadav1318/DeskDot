# DeskDot Testing & Verification Guide

## 1. Automated Unit Tests (`tests/Core.Tests`)

Run all unit tests via:

```powershell
dotnet test tests\Core.Tests\DeskDot.Core.Tests.csproj -c Release
```

Automated coverage includes:
- **Clipboard Filtering & DPAPI**: `ClipboardPolicyTests` (exclusion format `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`, blocklisted password managers), `DpapiDataProtectorTests` (bytes & text encryption round-trip and tampered-payload rejection), `ClipboardHistoryModuleTests` (no plaintext tokens in `clipboard.json`, filters, search, pinning, self-copy duplicate suppression, retention expiry, clear all).
- **Timers & Persistence**: `TimerEngineTests` (`Stopwatch`-backed countdown accuracy and persisted `TargetEndUtc` survival across restart), `TimersModuleTests` (presets, stopwatch laps, home summary cards).
- **Settings & Storage**: `SettingsStoreTests` (round-trip persistence, bounds normalization, corrupt-JSON recovery backup, Live Activities & blocklist settings).
- **Unit & Currency Math**: `ConvertersModuleTests` (length, mass, affine temperature `°C`/`°F`/`K`, SI/IEC data units, speed, time; Frankfurter ECB JSON parsing, `decimal` cross-rate conversion, daily cache, `"As of YYYY-MM-DD (ECB)"`, offline behavior).
- **Modules & Engine**: `ClockModuleTests`, `CalendarModuleTests`, `IcsParserTests`, `NotesModuleTests`, `FileShelfModuleTests`, `LinksModuleTests`, `ScreenTimeModuleTests` (midnight rollover & process-only accounting), `WeatherModuleTests` (Open-Meteo parsing, °C/°F switching, 15-min/stale logic), `MediaModuleTests`, `LiveActivityQueueTests` (3 s FIFO queueing, 500 ms coalescing, all 6 toggles), `ModuleClearDataTests`, `RealTimeCoordinatorTests`, `OverlayPlacementCalculatorTests`, `MonitorServiceTests`, `HotkeyBindingTests`, `SingleInstanceGuardTests` (including secondary-launch Show/Settings/Shutdown wakeup signals), `OperationalLoggerTests`, `InstallEngineTests` (CLI flags, install/upgrade/uninstall & COM `.lnk` creation).

---

## 2. Manual Interactive Verification Checklist

1. **Core Window & Behavior (`M1`)**
   - [ ] Collapsed pill sits flush at top-center of chosen monitor (~`200 x 32` DIPs), above normal windows, absent from `Alt+Tab`.
   - [ ] Moving cursor over collapsed pill expands smoothly (~`120 ms` delay, ~`280 ms` morph animation) without stealing foreground focus from active apps.
   - [ ] Moving cursor away collapses smoothly (~`400 ms` delay); `Ctrl+Alt+Space` toggles expand/collapse globally; `Esc` collapses when expanded.
   - [ ] Opening a fullscreen game or fullscreen video (`QUNS_RUNNING_D3D_FULL_SCREEN` / maximized borderless video) hides the overlay when Auto-hide is enabled.
   - [ ] Tray menu controls work (`Show / Hide`, `Pause monitoring`, `Settings`, `Start with Windows`, `Quit`); tray icon recovers automatically if `explorer.exe` restarts (`TaskbarCreated`).
2. **Windows Setup Installer & Uninstaller (`src/Setup`)**
   - [ ] Running `DeskDot-Setup-v3.0.0-win-x64.exe` installs `DeskDot.exe` and `DeskDot-Uninstall.exe` per-user without UAC prompts.
   - [ ] Start Menu (`DeskDot`, `Uninstall DeskDot`) and optional Desktop shortcuts launch DeskDot with its custom icon.
   - [ ] Re-launching `DeskDot.exe` while already running wakes and expands the active overlay rather than exiting silently.
   - [ ] Windows **Settings -> Installed apps** lists DeskDot and uninstalls cleanly (`DeskDot-Uninstall.exe --uninstall`), optionally preserving or removing `%LOCALAPPDATA%\DeskDot\`.
   - [ ] Selecting items from overlay `ComboBox` controls or hovering over inline text `Run` elements never throws `VisualTreeHelper` errors and allows the overlay to collapse naturally afterward.
3. **Real-Time Telemetry & Media (`M2`, `M5`)**
   - [ ] System tab updates CPU, RAM, Disk activity, Network DL/UL, and Battery every `1 s` while expanded and pauses when locked/hidden.
   - [ ] Media tab shows track metadata, artwork, live progress, Previous / Play-Pause / Next buttons, and collapsed pill bottom progress bar while playing.
3. **Productivity Modules (`M3–M5`)**
   - [ ] Clock renders live second-hand analog & digital time and persisted World Clocks (`Unavailable` shown for invalid zone IDs).
   - [ ] Timers finish accurately, ring `MessageBeep`, and trigger a Live Activity toast; running timers survive app restart.
   - [ ] Calendar reminders fire once at due time; `.ics` import loads events without duplicating `UID`s.
   - [ ] Notes edits persist cleanly and pinned note summarizes on Home.
   - [ ] Weather searches a typed town via Open-Meteo, switches °C/°F offline, shows `"Updated HH:mm"`, and shows `Stale` when offline.
   - [ ] Clipboard History captures text, links, images, and files; ignores KeePass/Bitwarden/1Password copies; search/filter/pin/copy-back/drag-out to Notepad/Explorer work cleanly.
   - [ ] File Shelf parks file paths (verifiably zero copies in AppData), supports multiple shelves, drags files back out, and converts images (`PNG`/`JPEG`/`BMP`/`GIF`/`TIFF`) next to original.
   - [ ] Links validate `http://`/`https://` URLs and launch searches via chosen engine chips.
   - [ ] Screen Time aggregates today's top processes and 7-day chart with no window titles logged.
4. **Live Activities & Settings (`M6–M7`)**
   - [ ] Each of the 6 Live Activity triggers appears for ~3 seconds when enabled and stays silent when disabled in Settings.
   - [ ] Settings sidebar sections (`General`, `Notch`, `Appearance`, `Modules` drag-reorder, `Live Activities`, `Privacy` clear buttons, `About`) persist immediately.

---

## 3. Clean-Machine Verification Procedure (Phase 5)

Run in **Windows Sandbox** or a fresh Windows 10/11 VM with no .NET Desktop Runtime preinstalled:

1. Confirm .NET runtime is absent:
   ```powershell
   dotnet --list-runtimes
   ```
   Verify `dotnet` is either not recognized or lists no runtimes.
2. Copy `dist\DeskDot-v3.0.0-win-x64.exe` into the clean environment and run it directly with no installation step.
3. Confirm DeskDot launches at top-center, system tray icon loads, all 13 modules initialize cleanly, offline modules function with zero errors, and `netstat -ano` reports zero listening ports for DeskDot.

---

## 4. 24-Hour Soak Test Procedure (Phase 5)

Run the included soak harness against the Release executable for 24 hours (`1440` minutes):

```powershell
.\scripts\soak-check.ps1 -DurationMinutes 1440 -SampleIntervalSeconds 60
```

Acceptance targets:
- Process remains alive for the full 24-hour window (`0` unhandled crashes).
- Private memory remains bounded with no monotonic leak across 1,440 samples.
- Handle count stabilizes cleanly (`no continuous handle growth`).
- `SocketCount` in CSV equals `0` on every sample.
- Idle CPU remains low (~`<= 1–2%` depending on host core count).
