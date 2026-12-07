# Contributing to DeskDot

Thanks for taking the time to contribute. DeskDot is a native, dependency-light Windows 10/11
application (`net8.0-windows10.0.19041.0`): please keep pull requests focused and avoid adding
external NuGet packages without discussing it first.

## Getting set up

```powershell
git clone https://github.com/Maheshyadav1318/DeskDot.git
cd DeskDot
dotnet restore DeskDot.sln
dotnet build DeskDot.sln -c Release --no-restore
dotnet run --project src/App/DeskDot.App.csproj
```

Requirements: Windows 10 (build 18362+) or Windows 11, and **.NET 8 SDK (`8.0.x`)**.

## Running tests & building releases

```powershell
dotnet test tests/Core.Tests/DeskDot.Core.Tests.csproj -c Release
.\scripts\build.ps1
```

`scripts\build.ps1` runs restore, zero-warning `Release` compilation, unit tests, NuGet
vulnerability checks, single-file portable packaging (`dist\DeskDot-v3.0.0-win-x64.exe`),
and the standalone Setup Wizard (`dist\DeskDot-Setup-v3.0.0-win-x64.exe`).

## Code layout

| Path | Purpose | Tests |
| --- | --- | --- |
| `src/Core` | Pure business logic, telemetry coordinator, DPAPI crypto, HTTP feeds, logger, storage | Required |
| `src/Platform` | Hand-written `[LibraryImport]` Win32 interop, WinRT media/device monitors, startup/mutex | Smoke & integration |
| `src/App` | WPF notch overlay (`OverlayWindow`), tray icon, themes, 7-tab Settings | Manual & `docs/TESTING.md` |
| `src/Setup` | Self-contained Windows Setup Wizard, COM shortcuts, uninstaller | Unit tested (`InstallEngineTests`) |
| `tests/Core.Tests` | xUnit test suite | Run in CI |

## Coding conventions

- Nullable reference types, `TreatWarningsAsErrors`, and `EnforceCodeStyleInBuild` are **on**.
- Hand-written `[LibraryImport]` only in `src/Platform`; never pull in kernel drivers, services,
  or webviews.
- Every hardware/OS monitor must degrade cleanly to `Unavailable` without crashing the UI thread.
- Privacy-relevant behavior must stay offline/opt-in by default and be reflected in
  [docs/PRIVACY.md](docs/PRIVACY.md) and [docs/SECURITY.md](docs/SECURITY.md).

## Before opening a pull request

1. `dotnet build DeskDot.sln -c Release` compiles with `0` warnings.
2. `dotnet test tests/Core.Tests/DeskDot.Core.Tests.csproj -c Release` passes.
3. Relevant manual checks in [docs/TESTING.md](docs/TESTING.md) pass on Windows.

## Reporting bugs

Use the bug template and include your Windows build (`winver`), DeskDot version, monitor DPI
layout, and any non-sensitive diagnostic entries from `%LOCALAPPDATA%\DeskDot\logs\deskdot.log`.

## Security

Please do not open a public issue for a security vulnerability — see [docs/SECURITY.md](docs/SECURITY.md).

## License

By contributing you agree that your contributions are licensed under the MIT License ([LICENSE](LICENSE)).
