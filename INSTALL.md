# Install guide

## Install from the release

1. Double-click `VioletDesk-Setup.exe`.
2. Approve the UAC prompt. Administrator rights are needed to register the
   highest-privilege logon tasks; the installed applications themselves run
   elevated so sensor access and window actions work.
3. Choose the components you want. By default Violet HUD and Violet Dock are
   both selected, along with automatic startup and optional desktop shortcuts.
4. Click **Install**. The selected apps start immediately.

Afterwards:

- Start Menu → **Violet Desk** contains Violet HUD, Violet Dock and
  **Uninstall Violet Desk**.
- Windows **Settings → Apps → Installed apps** lists Violet Desk.
- Each future Windows login starts the selected apps silently through Task
  Scheduler. No UAC prompt or console window appears.
- Running `VioletHud.exe` or `VioletDock.exe` directly asks for UAC once
  because their manifests declare `requireAdministrator`.

## What gets installed

```text
%LOCALAPPDATA%\Programs\VioletDesk\
  hud\
    VioletHud.exe
    config.json
    node\node.exe
    counter\VioletCounter.exe
    server\index.mjs collectors.mjs proxy.mjs state.mjs
    wallpaper\...
    licenses\...
  dock\
    VioletDock.exe
    licenses\...
%LOCALAPPDATA%\Programs\VioletDeskUninstall.exe
```

User data:

- `%LOCALAPPDATA%\VioletHud\position.json` — HUD monitor, anchor, scale,
  background effect.
- `%LOCALAPPDATA%\Programs\VioletDesk\dock\config.json` — Dock appearance,
  behavior, position and pinned apps.
- `%LOCALAPPDATA%\Programs\VioletDesk\hud\config.json` — local sensor service
  settings (same schema as `config.example.json`).
- Logs live next to the executables (`hud.log`, `hud\logs\hud.log`,
  `dock.log`).

Third-party license texts are installed in `licenses\` and at
`hud\node\LICENSE`.

## Automatic startup

The installer registers two per-user Task Scheduler tasks:

- `VioletDesk-HUD`
- `VioletDesk-Dock`

Both have a logon trigger with a 5-second delay and `RunLevel=HighestAvailable`.
Startup is owned by Task Scheduler; no Startup-folder shortcut or PowerShell
script is needed. Installing over an older copy removes legacy Startup-folder
shortcuts that would otherwise race the tasks.

## Upgrade and configuration migration

- If an earlier pre-rename development build is installed, uninstall it first.
  It used different process, mutex, task and user-data names and would
  otherwise start alongside Violet Desk after the next login.
- This installer preserves pre-seeded `hud\config.json` and `dock\config.json`
  under `%LOCALAPPDATA%\Programs\VioletDesk` and keeps the HUD layout at
  `%LOCALAPPDATA%\VioletHud\position.json`.
- On a first install into this location, if no installed Dock config exists,
  the installer looks up to five parent directories above the setup exe for
  `dock-cs\bin\Release\net8.0-windows\config.json` and uses the most recently
  written one. This supports running the setup directly from a source checkout
  while keeping existing Dock positions, size and pinned apps.

## Uninstall

Use Start Menu → **Violet Desk → Uninstall Violet Desk**, or Windows Settings
→ Apps.

Uninstall:

- stops and deletes both scheduled tasks,
- terminates Violet HUD and Violet Dock and their child processes,
- deletes the installation tree, shortcuts, uninstall registry entry and the
  uninstaller itself.

`%LOCALAPPDATA%\VioletHud\position.json` is intentionally kept so a later
reinstall restores the HUD layout.

## Silent flags

Run from an elevated prompt:

```text
VioletDesk-Setup.exe --silent
VioletDesk-Setup.exe --silent --no-autostart
VioletDesk-Setup.exe --silent --hud-only
VioletDesk-Setup.exe --silent --dock-only
VioletDesk-Setup.exe --silent --desktop
VioletDeskUninstall.exe --silent
```

The setup returns a non-zero exit code on failure and writes details to
`%TEMP%\VioletDeskSetup.log`.

## Build the installer

Requirements:

- Windows 10 / 11 x64
- .NET 8 SDK
- Node.js 20+ (Node.js 24 for releases)
- Windows built-in `tar.exe` and .NET Framework 4.x `csc.exe`

```powershell
node tools\build-release.mjs
```

The script publishes Violet HUD, Violet Dock and VioletCounter as
self-contained single-file win-x64 executables, stages the portable Node.js
runtime and web assets, embeds the payload into `VioletDesk-Setup.exe`, and
writes both files to `dist\`.

## Development run

```powershell
npm start
```

`prestart` runs `tools\prepare-counter.mjs`, which builds VioletCounter and
copies it to `server\bin\VioletCounter.exe` when missing or stale.

Then launch either exe directly:

```powershell
hud-cs\bin\Release\net8.0-windows\VioletHud.exe
dock-cs\bin\Release\net8.0-windows\VioletDock.exe
```

Counter helper lookup order: `VIOLET_COUNTER_PATH` → `counter\VioletCounter.exe`
in an installed HUD → `server\bin\VioletCounter.exe` in a source checkout →
`tools\VioletCounter\bin\Release\net8.0-windows\win-x64\VioletCounter.exe`.
