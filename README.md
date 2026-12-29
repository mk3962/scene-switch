# scene-switch

Windows 11 双环境一键切换器——在**卧室双屏键鼠办公**与**客厅电视手柄游戏**之间安全、可回滚地一键切换显示拓扑、音频端点、目标音量、Steam 大屏幕模式与可选自定义脚本。

> 原生 `.NET 10` + `WPF` + 轻量 Win11 DWM Mica 暗色界面，**零第三方运行时依赖**。

## 下载与免安装使用

1. 前往本仓库 **Releases** 页面下载 `SceneSwitch-Desktop-v2.4.0-win-x64-portable.zip`（独立免安装包，已内置 `.NET 10` 运行时，**无需预先安装 .NET**）。
2. 解压到任意可写目录，双击运行 `SceneSwitch.Desktop.exe`。
3. 首次启动若未检测到配置文件（默认位于 `%LOCALAPPDATA%\scene-switch\scenes.json`），界面顶部会提供引导按钮：
   - **复制示例配置**：复制随包附带的 `docs/examples/scenes.example.json`；
   - **采集当前硬件**：只读采集当前显示器与默认音频设备生成初始场景。
4. 关闭主窗口会**最小化到系统托盘**继续驻留后台（如需彻底退出，请在右下角托盘图标右键选择「退出」）。

支持启动参数：

```powershell
.\SceneSwitch.Desktop.exe [--config <path>] [--log-file <path>] [--minimized]
```

- `--config <path>`：覆盖默认配置路径 `%LOCALAPPDATA%\scene-switch\scenes.json`。
- `--log-file <path>`：覆盖默认切换日志路径 `%LOCALAPPDATA%\scene-switch\logs\transitions.jsonl`。
- `--minimized`：静默启动并驻留托盘（无主窗口、无启动气泡、单实例冲突静默退出，异常写入 `desktop-startup.log` 并以非阻塞托盘告警提示；开机自启默认始终写入此参数）。

## 核心特性

- **显示拓扑互斥与 Per-Monitor DPI**：基于 Windows CCD API（`QueryDisplayConfig` / `SetDisplayConfig`）精准管理多屏启用/断开、主副屏、分辨率、刷新率、坐标、旋转方向与各自 DPI 缩放；默认会话级生效（不写入系统显示配置数据库），降低误操作持久化风险。
- **防黑屏 `PendingConfirm` 安全网**：仅在需要确认的场景（如切向客厅电视）弹出置顶 4K 可读倒计时确认窗；超时或取消自动按逆序回滚音频、音量与显示拓扑。
- **幂等调和（Idempotent Reconciliation）**：执行前先采集实时快照并逐项比对，只补齐存在差异的动作，已满足时不闪屏、不重复弹窗。
- **音频端点与一次性目标音量**：通过 Core Audio `IPolicyConfig` 与 `IAudioEndpointVolume` 防腐层同步切换默认播放/通信端点与目标音量（`0–100%` 或 `null` 不改音量）。**提醒：目标音量仅在切换场景时触发一次，不会锁定系统音量。**
- **Steam Big Picture 安全联动**：切向游戏场景可拉起 `steam://open/bigpicture`；切回办公场景在确认稳定后发送 `WM_CLOSE` 退出大屏界面，**绝不强杀游戏进程**。
- **可选切换后自定义脚本**：支持 `.ps1`、`.bat`、`.cmd`、`.exe`，仅在画面与音频确认生效后执行（`PostConfirm`）；失败或超时仅记录告警，不会回滚屏幕。自动注入环境变量：
  - `SCENE_SWITCH_SCENE_ID`
  - `SCENE_SWITCH_SCENE_NAME`
  - `SCENE_SWITCH_TRANSITION_ID`
- **极简可视化桌面端**：
  - 全简体中文界面，Win11 暗色标题栏 + Mica 背景（系统不支持时自动降级为纯暗色），内置定制多尺寸应用图标；
  - **总览**：一键预演（Dry-Run）、一键切换、查看实时硬件快照；
  - **场景配置**：从已有显示器列表直接选择添加（自动填入物理参数），音频配置精简为「声音设备下拉 + 目标音量」，支持从当前硬件采集新增场景以及「删除场景」（二次确认后立即原子写盘，并自动刷新总览、托盘菜单与全局热键；支持清空至 0 个场景安全降级）；
  - **切换历史**：读取 `transitions.jsonl`，按场景/结果筛选并查看每步耗时与告警；
  - **设置与托盘**：自定义全局热键、单实例互斥、可选开机静默自启（仅写入当前用户 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，始终附带 `--minimized`；若检测到旧自启项缺少 `--minimized` 或路径不一致，提供「修复为静默自启」一键更新）。

## 架构概览

项目采用四层倒置架构，由 `.NET` 编译期硬约束依赖方向：

```text
scene-switch.sln
├── src/
│   ├── SceneSwitch.Domain/          # 领域模型、契约接口（零外部依赖）
│   ├── SceneSwitch.Application/     # 编排引擎 TransitionOrchestrator、ActionRegistry、HotkeyParser
│   ├── SceneSwitch.Infrastructure/  # Win32/COM 防腐层：CCD 显示、Core Audio、Steam、自定义脚本、JSON、日志、自启
│   ├── SceneSwitch.Desktop/         # WPF 桌面端（四页 UI、Mica 外壳、托盘常驻、全局热键、置顶确认窗）
│   └── SceneSwitch.Cli/             # 命令行与排障入口
└── tests/
    └── SceneSwitch.Tests/           # xUnit 单元测试（Fake 后端，零真实硬件/注册表副作用）
```

```text
Desktop ─┐
         ├─> Application ─> Domain <─ Infrastructure
Cli ─────┘
```

## 默认路径与数据格式

- 配置文件：`%LOCALAPPDATA%\scene-switch\scenes.json`（`schema_version: 1`，保存时同目录临时文件原子替换）
- 切换日志：`%LOCALAPPDATA%\scene-switch\logs\transitions.jsonl`
- 启动诊断日志：`%LOCALAPPDATA%\scene-switch\logs\desktop-startup.log`（纯文本追加，不混入切换历史 JSONL）

示例配置见 [docs/examples/scenes.example.json](docs/examples/scenes.example.json)。

## 从源码构建

环境要求：Windows 10/11、`.NET 10 SDK`（含 Windows Desktop SDK）。

```powershell
dotnet format --verify-no-changes
dotnet build -c Release
dotnet test
```

打包独立免安装 Desktop 版：

```powershell
dotnet publish src/SceneSwitch.Desktop/SceneSwitch.Desktop.csproj `
  -c Release -r win-x64 --self-contained true -o dist/portable
```

## CLI 脚本与排障入口（`SceneSwitch.Cli`）

```powershell
SceneSwitch.Cli.exe list [--config <path>] [--mock]
SceneSwitch.Cli.exe apply <scene-id> [--config <path>] [--dry-run] [--mock] [--log-file <path>] [--confirm|--cancel|--timeout]
SceneSwitch.Cli.exe capture <scene-id> [--output <path>] [--display-name <name>]
SceneSwitch.Cli.exe delete <scene-id> [--config <path>]
SceneSwitch.Cli.exe audio-list
SceneSwitch.Cli.exe display-list [--config <path>]
```

- `delete <scene-id> [--config <path>]`：直接从配置文件删除指定场景并原子写盘（无需交互确认）；参数缺失、场景不存在或配置错误输出至 `stderr` 并返回退出码 `2`，成功返回 `0`。

## 安全与兼容性说明

- 自动化测试全部通过 Fake 后端驱动，不触碰真实显示器、音频、音量、注册表或 Steam。
- 涉及 Win32 未公开接口（CCD DPI 包、Core Audio `IPolicyConfig`）全部严格封装在 `SceneSwitch.Infrastructure` 防腐层内。
- 仅面向 Windows（建议 Windows 11）。
