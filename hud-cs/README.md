# Violet HUD

A frameless WPF desktop overlay that consumes the local Violet sensor service
and draws a purple performance dashboard.

## Features

- CPU / GPU rings, stats, memory, VRAM, network and disk panels.
- Per-monitor positioning, anchor edge, scale, opacity and background effects.
- In-process LibreHardwareMonitorLib sensors merged with the Node service
  snapshot, so missing external sensor sources degrade to local readings.
- Tray icon opens the position/background settings window and supports
  reconnect/quit actions.
- Single instance per workspace/root (`Local\VioletHud.Run.<hash>`); a
  cooperative stop event is exposed for launchers.

## Build

```powershell
dotnet build VioletHud.csproj -c Release
```

The development output is `bin\Release\net8.0-windows\VioletHud.exe`. The
release installer publishes a self-contained single-file `VioletHud.exe` and
bundles a portable Node.js runtime, `VioletCounter.exe`, the server scripts
and web preview assets under the same directory.

The manifest declares `requireAdministrator` because the LibreHardwareMonitor
driver and tray registration need an elevated, normal-integrity process.

## Directory layout

```text
src/App/       WPF UI, rendering, settings, sensors, node backend
src/Interop/   Win32 / tray / background helpers
app.manifest   PerMonitorV2 + requireAdministrator
VioletHud.csproj
```

Settings are stored at `%LOCALAPPDATA%\VioletHud\position.json`. Logs are
written next to the executable as `hud.log`.
