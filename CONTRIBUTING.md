# Contributing

Thanks for helping improve Violet Desk.

## Development setup

- Windows 10 or 11 x64
- .NET 8 SDK
- Node.js 20+ (Node.js 24 is used for releases)
- No global npm dependencies are required

```powershell
npm test
dotnet build hud-cs\VioletHud.csproj -c Release
dotnet build dock-cs\VioletDock.csproj -c Release
dotnet build tools\VioletCounter\VioletCounter.csproj -c Release
node tools\build-release.mjs
```

The release build creates `dist\VioletDesk-Setup.exe` and
`dist\VioletDeskUninstall.exe`. Running it requires administrator rights on
the test machine because it registers logon scheduled tasks.

## Pull requests

- Keep changes focused; describe user-visible behavior and hardware tested.
- Run `npm test` and the C# builds before opening a PR.
- Do not commit local configuration (`config.json`), logs, screenshots, built
  binaries, or machine-specific settings.
- Sensor collectors must degrade gracefully when `nvidia-smi` or a proxy API
  is missing.
- Avoid vendor-specific assumptions in shared UI or state code. Vendor
  detection belongs behind capability checks; Windows power plans are shown
  using the active plan's own friendly name.

## Code style

- C# uses the existing file-scoped-looking `namespace X { ... }` layout and
  partial classes in `src/App`.
- JavaScript is dependency-free ESM with two-space indentation.
- Comments should explain constraints and hardware behavior, not restate code.

By contributing, you agree that your contributions are licensed under the MIT
License in this repository.
