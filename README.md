# Antigravity Cache Timer — by [NanoVec](https://nanovec.dev)

日本語版 README はリポジトリ内の `README.ja.md` をご覧ください。

A native, ultra-lightweight **Windows floating pill countdown widget** (`.exe`) for the **standalone Antigravity 2.0 GUI app**, displaying your **5-minute prompt cache TTL** at a glance.

## Why?

- **Single native `.exe`** — no `.vbs`, no PowerShell scripts, no console window, zero external NuGet dependencies.
- **Zero extra LLM tokens or quota usage** — no API polling or background requests.
- **Zero external network calls** — 100% local.
- **Privacy-first** — never opens or reads your chat history or SQLite databases; it only checks file modification timestamps (`LastWriteTimeUtc`).

## Features

- Sleek dark-glass rounded pill with NanoVec branding, soft drop shadow, live status badge, tabular monospace countdown (`4:32`), and a slim progress bar.
- Automatically resets to `5:00` whenever Antigravity updates a local session file in:
  - `%USERPROFILE%\.gemini\antigravity\conversations`
  - `%USERPROFILE%\.gemini\antigravity-ide\conversations`
- Color-coded visual states (synced with the NanoVec system tray icon badge):
  - **Emerald**: active (`> 60s`)
  - **Amber**: warning (`<= 60s`)
  - **Coral Red**: critical (`<= 20s`) or expired (`0:00`)
- **Left-click** timer to reset manually; **drag** to place anywhere (remembers position in `config.json`); **click logo / `nanovec.dev`** to visit [nanovec.dev](https://nanovec.dev); **right-click** for menu.

## Build (`.exe`)

Requires .NET 10 SDK on Windows.

```powershell
dotnet build -c Release -o .\dist
```

Or publish as a single-file `.exe`:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\publish
```

Run `.\dist\AntigravityCacheTimer.exe`.

To auto-start with Windows, place a shortcut to `AntigravityCacheTimer.exe` in `Win+R` → `shell:startup`.

## Configuration (`config.json`)

Created automatically next to `AntigravityCacheTimer.exe`:

| Key | Default | Description |
| --- | --- | --- |
| `ttlSeconds` | `300` | Countdown duration in seconds (5 minutes). |
| `warningSeconds` | `60` | Remaining seconds to switch to amber. |
| `criticalSeconds` | `20` | Remaining seconds to switch to coral red. |
| `pollIntervalMs` | `1500` | Metadata-only `LastWriteTimeUtc` check interval in ms. |
| `alwaysOnTop` | `true` | Keep the floating pill above other windows. |
| `watchPaths` | `[]` | Custom directories/files to watch (`~` and `%USERPROFILE%` supported). Empty = auto-detect Antigravity folders. |

## Links

- Built by [NanoVec](https://nanovec.dev)

## License

MIT
