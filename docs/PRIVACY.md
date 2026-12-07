# DeskDot Privacy Statement

DeskDot runs strictly on your local Windows device. **Zero telemetry, zero analytics, zero crash-reporting uploads, and zero auto-update checks exist anywhere in the application.**

---

## 1. Complete Outbound Network Call Inventory

DeskDot opens outbound HTTPS connections for only two optional features:

| Feature | Exact Endpoint(s) | Data Transmitted | Trigger & Cadence | Offline / Failure Behavior |
|---|---|---|---|---|
| **Weather Geocoding** | `https://geocoding-api.open-meteo.com/v1/search?name={town}&count=6&language=en&format=json` | Only the town text typed by the user in the Weather search box. **No IP geolocation, no GPS, no OS location API, no machine identifiers.** | Only when the user submits a town search. | Shows offline message without making requests. |
| **Weather Forecast** | `https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=...&hourly=...&daily=...&timezone=auto&forecast_days=5` | Latitude and longitude of the user-selected town from Open-Meteo geocoding. | Only when a town is selected: on expand (if cache >= 15 min old), manual Refresh click, or every 15 minutes while online. | Displays cached forecast with `Stale` marker and `"Updated HH:mm"` (or `Unavailable` if no cache). |
| **Currency Rates (ECB)** | `https://api.frankfurter.dev/v1/latest` | Zero personal parameters (`GET` request for European Central Bank daily reference rates). | Once per UTC day when opening Converters (Currency tab) while online, or manual Refresh click. | Displays cached rates with `"As of YYYY-MM-DD (ECB)"` and explicit `Offline` label (offline unit conversions unaffected). |

> **Links & Search Chips**: Submitting a web search or clicking a saved link opens the validated `http://`/`https://` URL in your default system browser via Windows `ShellExecute`. DeskDot never fetches web pages or tracks clicks itself.

---

## 2. Sensitive Local Processing Rules

- **Clipboard History Protection**:
  - Skips any clipboard payload carrying Windows `ExcludeClipboardContentFromMonitorProcessing` or `CanIncludeInClipboardHistory = 0`.
  - Skips copies originating from processes on the user-editable blocklist (`keepass`, `keepassxc`, `bitwarden`, `1password`, `lastpass`, `dashlane`, `enpass`, `protonpass`, `roboform`, `nordpass`, plus custom user entries).
  - Encrypts every stored clipboard text, link, file list, and image **individually** via Windows DPAPI (`ProtectedData.Protect` scoped to `DataProtectionScope.CurrentUser`). Raw clipboard secrets and plaintext URLs/file lists are never written unencrypted to disk.
  - Supports global `Pause monitoring`, auto-expiration (`ClipboardRetentionDays`, default 30 days), item cap (`ClipboardMaxItems`, default 200), optional automatic wipe on Windows session lock (`ClearClipboardOnLock`), and immediate manual wipe.
- **Screen Time Protection**:
  - Records only foreground executable stem names (for example `code`, `msedge`, `explorer`) and elapsed duration via `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` and `QueryFullProcessImageNameW`.
  - **Never** reads, stores, or logs window titles, URLs, keystrokes, or screenshots.
- **Screenshots Watcher**:
  - Watches Windows Screenshots folders solely to display a transient `"Screenshot saved"` toast; never reads image contents or persists screenshot paths.
- **No Listening Ports**:
  - DeskDot opens **zero** TCP or UDP listening sockets.

---

## 3. Local Data Files (`%LOCALAPPDATA%\DeskDot\`)

All user state lives strictly inside `%LOCALAPPDATA%\DeskDot\`:

- `settings.json` — Preferences, theme, notch layout, hotkey, module order, chosen weather town, world clock zone IDs, and blocklist.
- `clipboard.json` — DPAPI-encrypted clipboard entries.
- `timers.json` — Active and paused timer metadata / UTC end times.
- `reminders.json` — Local reminders and imported `.ics` events.
- `notes.json` — Plain notes and checklist items.
- `shelves.json` — Named file shelves and original path references (no file copies).
- `links.json` — Saved bookmarks and selected search engine ID.
- `screentime.json` — Daily per-process duration totals (pruned beyond 60 days).
- `weather-cache.json` — Last fetched Open-Meteo forecast cache.
- `currency-cache.json` — Last fetched ECB currency rate cache.

You can clear Clipboard History, Screen Time History, Weather & Currency Caches, or all stored module data immediately from **Settings -> Privacy**.
