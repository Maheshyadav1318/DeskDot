# DeskDot Security Architecture

## 1. Execution & Privilege Model

- **Standard User Execution**: Runs completely under standard Windows user privileges (`asInvoker` manifest). Requests zero UAC elevation, installs zero kernel drivers, registers zero COM servers, and creates zero Windows services.
- **Portable Deployment**: Distributed as a self-contained single-file `.NET 8` WPF executable (`win-x64`). Startup launch integration uses `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` only when explicitly toggled on by the user.
- **Single Instance**: Enforced via a local kernel named mutex (`Local\DeskDot.SingleInstance.Mutex`) rather than opening an IPC socket or named pipe listener.

---

## 2. Data-at-Rest & Encryption

- **DPAPI Per-Item Encryption**: Captured clipboard entries (`Text`, `Link`, `FileDrop` paths, and `Image` byte payloads) are individually protected using `ProtectedData.Protect(bytes, entropy: "DeskDot.Clipboard.v1", DataProtectionScope.CurrentUser)` via `DpapiDataProtector`.
- **Atomic File Writes**: `JsonFileStore<T>` serializes under a per-store `SemaphoreSlim(1, 1)` lock to `<file>.tmp`, flushes buffers to disk, and atomically replaces the target file (`File.Move(..., overwrite: true)`). Corrupt JSON files are preserved safely with a `.corrupt.<timestamp>` backup rather than crashing the application.

---

## 3. Input Validation & Safe External Interactions

- **HTTPS Client Hardening**:
  - `BoundedHttpClient` enforces `10 s` request timeout, maximum 3 HTTP redirects, and a strict `1 MiB` response body read cap to prevent memory exhaustion on malformed streams.
  - JSON payloads use `System.Text.Json` with strict field lookup and numeric validation.
- **External URI Launch Restrictions**:
  - `LinksModule` and `ShellExternalUriLauncher` reject every scheme except `http://` and `https://` (blocking `file:`, `javascript:`, `ms-settings:`, arbitrary shell verbs, and multiline inputs) before invoking `ShellExecute`.
- **File Shelf Non-Execution Guarantee**:
  - `FileShelfModule` stores file references only and exposes drag-out (`DataFormats.FileDrop`) plus offline WPF bitmap format conversion (`PngBitmapEncoder`, `JpegBitmapEncoder`, `BmpBitmapEncoder`, `GifBitmapEncoder`, `TiffBitmapEncoder`).
  - DeskDot never calls `Process.Start` or ShellExecute on any shelved file.
- **iCalendar (`.ics`) Parser Safety**:
  - `IcsParser` is pure managed C# with a `5 MiB` maximum file size guard (`MaxFileSizeBytes`), strict line-unfolding and `VEVENT` boundary parsing, and graceful skipping of malformed entries.
- **No Listening Sockets**:
  - Zero listening TCP/UDP ports verified by `netstat -ano` during runtime checks.

---

## 4. Dependency & Supply-Chain Controls

- Only explicitly approved pure-managed packages are shipped:
  - `CommunityToolkit.Mvvm` (`8.4.0`)
  - `System.Diagnostics.PerformanceCounter` (`8.0.0`)
  - `System.Security.Cryptography.ProtectedData` (`8.0.0`)
- Test packages (`xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`) are marked `IsTestProject=true` / `IsPackable=false` and excluded from `src/App` publish outputs.
- [`scripts/build.ps1`](../scripts/build.ps1) executes `dotnet list DeskDot.sln package --vulnerable --include-transitive` on every release build and aborts if any vulnerable advisory is present.
- Build enforces `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<Nullable>enable</Nullable>`, and `<AnalysisLevel>latest</AnalysisLevel>`.
