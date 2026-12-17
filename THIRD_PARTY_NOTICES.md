# Third-party notices

Violet Desk is released under the MIT License (see `LICENSE`). The Windows
installer bundles the following third-party components. Their own licenses
continue to apply to those components.

| Component | Version | License | Source |
|---|---|---|---|
| .NET 8 runtime / WPF / WindowsDesktop runtime | 8.0.x | MIT | https://github.com/dotnet/runtime |
| Node.js (portable `node.exe` in the HUD payload) | 20+ | MIT plus bundled third-party licenses | https://github.com/nodejs/node |
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| System.Diagnostics.PerformanceCounter | 8.0.0 | MIT | https://github.com/dotnet/runtime |
| System.Drawing.Common | 8.0.0 | MIT | https://github.com/dotnet/runtime |

The corresponding license texts are kept in [`licenses/`](licenses/):

- `dotnet-LICENSE.txt`
- `Node.js-LICENSE.txt`
- `MPL-2.0.txt`
- `System.Diagnostics.PerformanceCounter-LICENSE.txt`
- `System.Drawing.Common-LICENSE.txt`

LibreHardwareMonitorLib is used unmodified as a NuGet dependency. Its source
code is available at the upstream repository linked above. The Node.js binary
comes with its own `LICENSE` file, which the installer places next to
`node.exe`.

Optional external integrations (for example a local Clash/mihomo controller)
are not bundled and are only contacted when enabled in `config.json`.
LibreHardwareMonitor itself is not bundled as a separate application; only
the LibreHardwareMonitorLib NuGet dependency is linked into Violet HUD.
