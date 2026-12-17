# Changelog

## 1.0.0 — 2026-12-17

First public, vendor-neutral release.

### Highlights

- Violet HUD: WPF desktop performance overlay with CPU / GPU / memory /
  network / disk / power-mode panels, tray settings and per-monitor
  positioning.
- Violet Dock: WPF + Win32 desktop dock with live DWM thumbnails, pinned and
  running apps, four edge positions, multi-monitor support and a live-preview
  settings window.
- Native `VioletCounter.exe` performance counter helper; no PowerShell at
  runtime.
- Self-contained Windows installer with portable Node.js, bundled .NET 8
  runtime, per-user logon tasks and silent uninstall.
- Data-driven vendor power-plan label profiles (for example 安静模式 / 均衡模式 /
  野兽模式 on Lenovo Legion machines) plus per-GUID `config.json` overrides.
- Hardware sensors come from Violet HUD's in-process LibreHardwareMonitorLib;
  no external LibreHardwareMonitor process or HTTP endpoint is used.
- Optional NVIDIA `nvidia-smi` and Clash/mihomo integrations.
- MIT license, third-party notices, Windows CI and automatic tag-based
  GitHub Release publishing.
