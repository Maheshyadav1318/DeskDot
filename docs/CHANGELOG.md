# Changelog

All notable changes to DeskDot are documented in this file.

## [3.0.0] - 2026-12-07

### Added
- **Full Dynamic Island / Notch Architecture Rewrite**: Rebuilt DeskDot into a native multi-project .NET 8 WPF solution (`DeskDot.Core`, `DeskDot.Platform`, `DeskDot.App`, `DeskDot.Setup`, `DeskDot.Core.Tests`) with 13 toggleable/reorderable productivity modules (`Home`, `System`, `Clock`, `Timers`, `Calendar`, `Weather`, `Clipboard History`, `Notes`, `File Shelf`, `Converters`, `Links`, `Media`, `Screen Time`), queued 3-second Live Activities, and 7-tab Settings.
- **Standalone Windows Installer & Uninstaller (`DeskDot.Setup`)**: Self-contained single-file Setup Wizard (`dist\DeskDot-Setup-v3.0.0-win-x64.exe`) with per-user installation (`%LOCALAPPDATA%\Programs\DeskDot\`), Start Menu & optional Desktop shortcuts (`IShellLinkW`), optional Windows startup registration, graceful running-instance shutdown during upgrades, Windows Installed Apps (`HKCU\...\Uninstall\DeskDot`) integration, GUI & unattended CLI (`/S`, `--uninstall --purge-data`), and `DeskDot-Uninstall.exe`.
- **Application Icon, Wakeup Signal & Operational Diagnostics**: Multi-resolution `Assets\DeskDot.ico` (`16`–`256` px), cross-process `EventWaitHandle` wakeup listener (`--show`, `--settings`), and bounded non-sensitive `OperationalLogger` (`%LOCALAPPDATA%\DeskDot\logs\deskdot.log`).

### Fixed
- **WPF Visual/Logical Tree & Collapse Fixes**: Replaced direct `VisualTreeHelper.GetParent` calls with `GetVisualOrLogicalParent` for inline `ContentElement` (`Run`) nodes, released non-text keyboard focus on `LostMouseCaptureEvent` after `ComboBox` selection, and enabled case-insensitive JSON settings deserialization.

## [1.0.0] - 2026-11-28

### Added
- **Core Notch Window (`M1`)**: Transparent topmost `PathGeometry` notch with `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, PerMonitorV2 DPI placement, hover intent, `Ctrl+Alt+Space` global hotkey, `Esc` collapse, fullscreen auto-hide, single-instance named mutex, and `NotifyIcon` tray recovery.
- **Real-Time Telemetry Engine (`M2`)**: Event-driven monitors (`WM_CLIPBOARDUPDATE` on `HWND_MESSAGE`, `SetWinEventHook` foreground process stem, WinRT GSMTC media, WinRT Bluetooth/USB devices, screenshots `FileSystemWatcher`, power/network/lock) paired with 1 Hz / 5 s throttled OS telemetry (`GetSystemTimes`, `GlobalMemoryStatusEx`, `PerformanceCounter`, `NetworkInterface`, `GetSystemPowerStatus`).
- **Productivity & Utility Modules (`M3–M5`)**: Implemented all 13 `IModule` features (`Home`, `System`, `Clock`, `Timers`, `Calendar` + `.ics` parser, `Weather` via Open-Meteo, `Clipboard History` with per-item DPAPI encryption and drag-out, `Notes` + checklists, `File Shelf` references + WPF image conversion, `Converters` offline units + Frankfurter ECB currency, `Links` + search chips, `Media` GSMTC controls, `Screen Time` process-duration analytics).
- **Live Activities (`M6`)**: Bounded FIFO 3-second toast notifications inside the notch pill across all 6 toggleable OS and app triggers.
- **Settings & Release Packaging (`M7` / Phases 3–6)**: 7-tab Settings window (`General`, `Notch`, `Appearance`, `Modules` drag-reorder, `Live Activities`, `Privacy`, `About`), single-file portable build script ([`scripts/build.ps1`](../scripts/build.ps1)), soak harness ([`scripts/soak-check.ps1`](../scripts/soak-check.ps1)), and full test/privacy/security documentation.

## [1.0.0-rc2 / Installer & Reliability Fixes] - 2026-12-05

### Added
- **Standalone Windows Installer & Uninstaller (`DeskDot.Setup`)**: Self-contained single-file Setup Wizard (`dist\DeskDot-Setup-v1.0.0-win-x64.exe`) with per-user installation (`%LOCALAPPDATA%\Programs\DeskDot\`), Start Menu & optional Desktop shortcuts (`IShellLinkW`), optional Windows startup registration, graceful running-instance upgrade shutdown, Windows Installed Apps (`HKCU\...\Uninstall\DeskDot`) integration, GUI & silent (`/S`, `--uninstall --purge-data`) workflows, and embedded `DeskDot-Uninstall.exe`.
- **Application Icon & Operational Diagnostics**: Multi-resolution `Assets\DeskDot.ico` (`16`–`256` px) embedded into `DeskDot.exe`, `SettingsWindow`, and `DeskDot-Setup.exe`; bounded non-sensitive `OperationalLogger` (`%LOCALAPPDATA%\DeskDot\logs\deskdot.log`) wired to global dispatcher/domain/task exception boundaries.
- **Secondary-Launch Wakeup Signal**: Named `EventWaitHandle` listener in `SingleInstanceGuard` so re-launching DeskDot from a shortcut reveals and expands the active overlay (or opens Settings with `--settings`).

### Fixed
- **WPF Visual/Logical Tree Crash**: Replaced raw `VisualTreeHelper.GetParent` calls in `OverlayWindow` and `SettingsWindow` with `GetVisualOrLogicalParent` so hovering or clicking `ContentElement` (`Run` / `Inline`) children never throws `InvalidOperationException`.
- **Overlay Stuck-Open After ComboBox Interaction**: Released non-text keyboard focus and re-evaluated collapse intent on `LostMouseCaptureEvent` so choosing an item from overlay dropdowns (`Weather` forecast view, `Clock`, `Converters`, `File Shelf`, etc.) collapses smoothly after mouse leave.
- **Legacy Settings Case Interop**: Enabled `PropertyNameCaseInsensitive = true` in `JsonFileStore` for seamless loading of older camelCase JSON settings files.
