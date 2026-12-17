# Violet Desk

**A lightweight, customizable Windows desktop suite: a live performance HUD and a magnifying desktop dock.**

[English](README.md) · [简体中文](README.zh-CN.md) · [Install guide](INSTALL.md) · [Contributing](CONTRIBUTING.md)

Violet Desk is two independent programs that share one small local sensor
service:

- **Violet HUD** — a WPF desktop overlay showing CPU / GPU temperature, load,
  clocks, power, voltage, memory, VRAM, network, disk and the active Windows
  power plan.
- **Violet Dock** — a Windows dock / taskbar alternative with running-window
  tiles, pinned apps, live thumbnails, magnification, search-free quick access,
  four edge positions and multi-monitor support.

It is designed for **any Windows 10/11 x64 PC**. Hardware coverage degrades
gracefully: missing sensors simply show `—`, and no PC vendor software is
required. The Windows power plan shown in the HUD uses the plan's own friendly
name, so vendor-specific plans work without hard-coded mappings.

<p align="center">
  <img src="docs/images/hud.png" alt="Violet HUD showing CPU, GPU, memory, network and disk data" width="100%">
</p>
<p align="center">
  <img src="docs/images/dock.png" alt="Violet Dock with pinned and running application icons" width="100%">
</p>

> This is the vendor-neutral, open-source edition. All program files, process
> names, mutexes, scheduled tasks and user-data folders use the Violet name.

## Features

### Violet HUD

- Always-on desktop layer with selectable monitor, anchor edge, opacity,
  background effects and animation settings.
- CPU and GPU ring gauges with temperature, load, clock, power, voltage and
  history sparklines.
- Memory, DIMM, VRAM, network and disk panels.
- Current Windows power plan and GPU output mode (hybrid / discrete /
  integrated) when the machine exposes them.
- Optional vendor power-plan label profiles (for example Lenovo Legion's
  安静模式 / 均衡模式 / 野兽模式), selected automatically from the SMBIOS vendor
  string; other machines keep using the active Windows plan's own name.
- Tray icon opens settings; settings are previewed live and saved as JSON.
- Optional integrations: NVIDIA `nvidia-smi` and a local Clash/mihomo
  controller.
- Optional browser preview at `http://127.0.0.1:8787/` when the local server
  is running.

### Violet Dock

- Pinned apps and running-window tiles, grouped by process.
- DWM live thumbnails, hover magnification, wheel scrolling, previews and
  window actions (activate, minimize, close, pin/unpin).
- Dock at the top, bottom, left or right edge of any monitor.
- Full settings window (position, appearance, behavior, preview, animation,
  advanced) with live preview and draft/cancel semantics.
- Tray icon with position/settings and exit actions.
- Cooperative stop flag (`stop.flag`) for automation.

## Install

Download `VioletDesk-Setup.exe` from the repository's **Releases** page after
the first public release, or build it from source (below).

1. Run `VioletDesk-Setup.exe` and approve the one UAC prompt.
2. Choose Violet HUD and/or Violet Dock, and keep automatic startup enabled if
   you want both to start silently at login.
3. Click **Install**. The suite starts immediately and registers elevated
   logon tasks, so future logins do not show UAC prompts.

The installer:

- installs to `%LOCALAPPDATA%\Programs\VioletDesk`,
- bundles its own .NET 8 runtime and a portable Node.js runtime,
- creates Start Menu shortcuts and an uninstall entry under
  **Settings → Apps**,
- registers itself for clean uninstall and can run silently for automation.

The installed programs do **not** launch PowerShell, `wscript.exe`, or a
system-wide Node/.NET runtime. See [INSTALL.md](INSTALL.md) for silent flags,
paths and manual uninstall details.

## Hardware and optional data sources

| Data | Source | Requirement |
|---|---|---|
| CPU temperature / clock / power / voltage, GPU hotspot / fallback | LibreHardwareMonitorLib inside Violet HUD | None beyond the installer; some sensors need elevation (the app requests it) |
| GPU name, temperature, clocks, power, VRAM | `nvidia-smi` when present; in-process GPU sensors as fallback | NVIDIA driver optional |
| DIMM temperature summary | In-process LibreHardwareMonitorLib memory sensors | None; shown when the hardware exposes it |
| CPU / disk / network / memory / process counters | `VioletCounter.exe` (native helper) | Bundled |
| Active power plan | Windows registry power-scheme GUID and friendly name; optional vendor display profile | Windows built-in; profiles are data tables matched by SMBIOS vendor |
| Clash / mihomo status | Local named pipe and Clash Verge config | Optional; disabled by default |

On machines without an NVIDIA GPU, the HUD falls back to in-process GPU
sensors and shows missing fields as `—`. There is no external
LibreHardwareMonitor process or HTTP endpoint, no vendor-specific EC access,
no vendor service requirement and no telemetry.

## Privacy

- The local service binds to `127.0.0.1:8787` by default.
- No telemetry, accounts, advertising or cloud backend.
- All data stays on the machine unless an optional integration is enabled:
  - Clash/mihomo mode may call `ip-api.com` / `ip.3322.net` to compare proxy
    and direct egress addresses;
  - `nvidia-smi` is a local executable.
- `config.json` can contain a local proxy API secret. It is ignored by git;
  use `config.example.json` as a template.

## Build from source

Requirements (build time only):

- Windows 10 / 11 x64
- .NET 8 SDK
- Node.js 20+ (Node.js 24 is used for release builds)

```powershell
npm test
dotnet build hud-cs\VioletHud.csproj -c Release
dotnet build dock-cs\VioletDock.csproj -c Release
dotnet build tools\VioletCounter\VioletCounter.csproj -c Release

# full self-contained installer (needs .NET Framework 4.x csc.exe and tar.exe,
# both included with Windows 10/11)
node tools\build-release.mjs
```

Outputs:

- `dist\VioletDesk-Setup.exe`
- `dist\VioletDeskUninstall.exe`

For a development run without installing:

```powershell
npm start          # starts the local sensor service; builds VioletCounter first if needed
```

Then launch `hud-cs\bin\Release\net8.0-windows\VioletHud.exe` or
`dock-cs\bin\Release\net8.0-windows\VioletDock.exe` directly. Both request
administrator rights through their application manifest.

## Repository layout

```text
hud-cs/                   Violet HUD (WPF, .NET 8)
dock-cs/                  Violet Dock (WPF + Win32, .NET 8)
server/                   Node.js sensor service (no npm dependencies)
  index.mjs               HTTP API + SSE + optional web preview
  collectors.mjs          nvidia-smi / native performance counters
  state.mjs               merges collectors into one snapshot
  proxy.mjs               optional Clash/mihomo bridge
tools/VioletCounter/      native Windows performance-counter helper (C#)
installer/                WinForms installer / uninstaller source (C# 5)
wallpaper/                optional browser/Wallpaper Engine web UI
tests/                    dependency-free Node test suite
config.example.json       template configuration
licenses/                 third-party license texts
.github/workflows/        Windows CI build
```

## Configuration

Copy `config.example.json` to `config.json` in the repository root (or in
the installed `hud\` folder) when you need to override defaults:

- `port`, `host` — local service binding (default `127.0.0.1:8787`)
- `nvidia.enabled` — enable the `nvidia-smi` collector
- `proxy.enabled`, `proxy.port` — optional Clash/mihomo controller
- `machineLabel` — optional display override for the machine name in clients
- `powerModes` — optional per-GUID label overrides, for example
  `"powerModes": { "52521609-efc9-4268-b9ba-67dea73f18b2": { "id": "performance", "label": "野兽模式" } }`.
  Overrides win over built-in vendor profiles and the Windows plan name.

HUD position/background settings are stored in
`%LOCALAPPDATA%\VioletHud\position.json`. Dock settings are stored next to
the installed `VioletDock.exe` as `config.json` (or can be edited from its
settings window).

## Contributing

Issues and pull requests are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md)
and the [Code of Conduct](CODE_OF_CONDUCT.md) first. Security reports should
follow [SECURITY.md](SECURITY.md).

## License

Violet Desk is released under the [MIT License](LICENSE). Third-party
components and their license texts are listed in
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [`licenses/`](licenses/).
