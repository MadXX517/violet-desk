# Violet Dock

![Violet Dock icon](Assets/VioletDock-256.png)

A lightweight Windows desktop dock built with **.NET 8 / WPF / Win32**.

## Features

- Pinned apps and running-window tiles, grouped by process.
- DWM live thumbnails, hover magnification, wheel scrolling, context menus and
  window actions.
- Docks to the top, bottom, left or right edge of any monitor; vertical layout
  is generated automatically for left/right edges.
- Chinese settings window with six sections (position, appearance, behavior,
  preview, animation, advanced), live preview, draft/cancel semantics and JSON
  persistence.
- Tray icon with quick settings/exit. Handles Explorer restarts and per-monitor
  DPI changes.
- Single instance through `Global\VioletDockInstance`.

## Build

```powershell
dotnet build VioletDock.csproj -c Release
```

The development output is `bin\Release\net8.0-windows\VioletDock.exe`. The
release installer publishes the same project as a self-contained single-file
`VioletDock.exe`, so end users do not need a machine-wide .NET runtime.

The application manifest declares `requireAdministrator`: window actions on
elevated windows require the same integrity level.

## Files

```text
src/App/       program flow, layout, config, settings, tray, theme, tiles
src/Interop/   Win32 / DWM / tray icon / window helpers
Assets/        VioletDock.ico and VioletDock-256.png
app.manifest   PerMonitorV2 DPI + requireAdministrator
VioletDock.csproj
```

## Configuration

`config.json` lives next to the executable and is created with defaults on
first launch. The settings window is the primary way to edit it; all keys are
validated and range-clamped on load. `stop.flag` next to the executable asks a
running instance to exit cooperatively.

## Development notes

- Window geometry must be measured in a DPI-aware process; the manifest uses
  `PerMonitorV2` for this reason.
- The window keeps extra transparent space for magnification. The
  `WM_NCHITTEST` hook returns `HTTRANSPARENT` outside the visible bar so clicks
  pass through to the desktop.
