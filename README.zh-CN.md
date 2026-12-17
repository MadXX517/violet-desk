# Violet Desk

**轻量、可定制的 Windows 桌面套件：实时性能 HUD + 可放大桌面 Dock。**

[English](README.md) · [简体中文](README.zh-CN.md) · [安装说明](INSTALL.md) · [参与贡献](CONTRIBUTING.md)

Violet Desk 由两个独立程序组成，共用同一个本地传感器服务：

- **Violet HUD** — WPF 桌面浮层，显示 CPU / GPU 温度、负载、频率、功耗、电压、内存、显存、网络、磁盘和当前 Windows 电源计划。
- **Violet Dock** — Windows 停靠栏 / 任务栏替代品，支持运行中窗口、固定应用、实时缩略图、悬停放大、四边停靠和多显示器。

面向**所有 Windows 10/11 x64 电脑**。缺少传感器时对应数值显示 `—`，不依赖任何电脑厂商的配套软件。HUD 的电源计划名称直接读取当前 Windows 电源计划的友好名称，厂商预设也能正常显示。

<p align="center">
  <img src="docs/images/hud.png" alt="Violet HUD 显示 CPU、GPU、内存、网络和磁盘数据" width="100%">
</p>
<p align="center">
  <img src="docs/images/dock.png" alt="Violet Dock 固定与运行中的应用图标" width="100%">
</p>

## 功能

### Violet HUD

- 常驻桌面浮层；可选显示器、锚点、透明度和背景效果。
- CPU / GPU 环形仪表，显示温度、负载、频率、功耗、电压和历史曲线。
- 内存、内存条、显存、网络、磁盘面板。
- 当前 Windows 电源计划与显卡模式（混合 / 独显 / 集显，取决于机器是否暴露）。
- 可选的厂商电源模式名称配置（例如联想拯救者的 安静模式 / 均衡模式 / 野兽模式），按 SMBIOS 厂商字符串自动启用；其他机器继续显示当前 Windows 电源计划自己的名称。
- 托盘图标打开设置窗口，设置实时预览并保存为 JSON。
- 可选数据源：`nvidia-smi`、本地 Clash/mihomo 控制器。
- 服务运行时可通过 `http://127.0.0.1:8787/` 打开网页预览。

### Violet Dock

- 固定应用和运行中窗口图块，按进程分组。
- DWM 实时缩略图、悬停放大、滚轮滚动、窗口预览与窗口操作（激活、最小化、关闭、固定/取消固定）。
- 支持显示器任意一边：上 / 下 / 左 / 右。
- 完整设置窗口（位置、外观、行为、预览、动画、高级），带实时预览和草稿/取消语义。
- 托盘入口；支持 `stop.flag` 协作停止。

## 安装

公开 Release 发布后，从仓库 **Releases** 页面下载 `VioletDesk-Setup.exe`，或按下方步骤从源码构建。

1. 运行 `VioletDesk-Setup.exe`，通过一次 UAC 提示。
2. 选择 Violet HUD 和/或 Violet Dock；保持自动启动勾选即可在登录后静默启动。
3. 点击“安装”。安装完成后程序立即启动，并注册最高权限登录计划任务，以后登录不会再弹 UAC。

安装器会把程序安装到 `%LOCALAPPDATA%\Programs\VioletDesk`，内置 .NET 8 与便携 Node.js 运行时，创建开始菜单快捷方式和“设置 → 应用”里的卸载入口，也支持静默参数。详见 [INSTALL.md](INSTALL.md)。

安装后的完整运行链路不启动 PowerShell、`wscript.exe`，也不依赖系统全局的 Node / .NET 运行时。

## 硬件兼容与数据来源

| 数据 | 来源 | 要求 |
|---|---|---|
| CPU 温度 / 频率 / 功耗 / 电压，GPU 热点 / 备用读数 | Violet HUD 内置 LibreHardwareMonitorLib | 无额外依赖（部分传感器需要管理员权限，程序会请求） |
| GPU 名称、温度、频率、功耗、显存 | 有 `nvidia-smi` 时优先使用；否则用进程内 GPU 传感器 | NVIDIA 驱动可选 |
| 内存条温度摘要 | 进程内 LibreHardwareMonitorLib 内存传感器 | 无额外依赖；硬件支持时显示 |
| CPU / 磁盘 / 网络 / 内存 / 进程计数器 | `VioletCounter.exe`（原生助手） | 安装包自带 |
| 当前电源计划 | Windows 注册表中的电源方案 GUID 和友好名称；可选厂商显示配置 | Windows 内置；厂商配置是按 SMBIOS 厂商匹配的数据表 |
| Clash / mihomo 状态 | 本地命名管道 + Clash Verge 配置 | 可选，默认关闭 |

没有 NVIDIA 显卡时，HUD 自动回退到进程内 GPU 传感器，缺失项显示 `—`。项目不需要外部 LibreHardwareMonitor 进程或 HTTP 端点，不依赖任何厂商 EC 或厂商服务，也没有遥测。

## 隐私

- 本地服务默认只监听 `127.0.0.1:8787`。
- 没有遥测、账号、广告或云端后端。
- 所有数据留在本机；只有在显式开启可选集成时才会访问网络或本地第三方程序：
  - Clash/mihomo 模式可能请求 `ip-api.com` / `ip.3322.net` 对比代理与直连出口；
  - `nvidia-smi` 是本地程序。
- `config.json` 可能包含本地代理 API 密钥，已加入 `.gitignore`；仓库只提供 [`config.example.json`](config.example.json) 模板。

## 从源码构建

构建环境（仅构建时需要）：

- Windows 10 / 11 x64
- .NET 8 SDK
- Node.js 20+（发布构建使用 Node.js 24）

```powershell
npm test
dotnet build hud-cs\VioletHud.csproj -c Release
dotnet build dock-cs\VioletDock.csproj -c Release
dotnet build tools\VioletCounter\VioletCounter.csproj -c Release

# 完整自包含安装包（使用 Windows 自带的 .NET Framework 4.x csc.exe 与 tar.exe）
node tools\build-release.mjs
```

产物：

- `dist\VioletDesk-Setup.exe`
- `dist\VioletDeskUninstall.exe`

开发时直接运行：

```powershell
npm start          # 启动本地传感器服务；缺少 VioletCounter 时会先构建
```

然后直接双击 `hud-cs\bin\Release\net8.0-windows\VioletHud.exe` 或 `dock-cs\bin\Release\net8.0-windows\VioletDock.exe`。两个 exe 都在清单里请求管理员权限。

## 目录结构

```text
hud-cs/                   Violet HUD（WPF，.NET 8）
dock-cs/                  Violet Dock（WPF + Win32，.NET 8）
server/                   Node.js 传感器服务（无 npm 依赖）
  index.mjs               HTTP API + SSE + 可选网页预览
  collectors.mjs          nvidia-smi / 原生性能计数器
  state.mjs               合并采集结果
  proxy.mjs               可选 Clash/mihomo 桥
tools/VioletCounter/      原生 Windows 性能计数器助手（C#）
installer/                WinForms 安装器 / 卸载器源码（C#）
wallpaper/                可选网页预览 / 网页壁纸 UI
tests/                    零依赖 Node 测试
config.example.json       配置模板
licenses/                 第三方许可证文本
.github/workflows/        Windows CI
```

## 配置

需要覆盖默认值时，把 `config.example.json` 复制为仓库根目录（或安装目录 `hud\` 下）的 `config.json`：

- `port`、`host` — 本地服务监听地址（默认 `127.0.0.1:8787`）
- `nvidia.enabled` — 是否启用 `nvidia-smi`
- `proxy.enabled`、`proxy.port` — 可选 Clash/mihomo 控制器
- `machineLabel` — 可选，覆盖显示在客户端里的设备名称
- `powerModes` — 可选，按电源方案 GUID 覆盖显示名称，例如
  `"powerModes": { "52521609-efc9-4268-b9ba-67dea73f18b2": { "id": "performance", "label": "野兽模式" } }`。
  用户覆盖优先于内置厂商配置和 Windows 电源计划名称

HUD 的位置/背景设置保存在 `%LOCALAPPDATA%\VioletHud\position.json`；Dock 设置保存在安装目录的 `VioletDock.exe` 同目录 `config.json`，也可以从设置窗口修改。

## 参与贡献

欢迎提交 Issue 和 PR。开始前请阅读 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [行为准则](CODE_OF_CONDUCT.md)；安全问题请按 [SECURITY.md](SECURITY.md) 私下报告。

## 许可证

Violet Desk 使用 [MIT License](LICENSE) 开源。第三方组件及许可证见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 和 [`licenses/`](licenses/)。
