# ADR-0002：WPF 原生 DWM 外壳、托盘常驻与默认路径收敛

- **状态**：Accepted（2026-12-19）
- **决策人**：项目作者（结对教练辅助权衡）
- **关联文档**：[PRD-V2.md](../PRD-V2.md) · [PRD.md](../PRD.md) · [ARCHITECTURE.md](../ARCHITECTURE.md) · [RETRO.md](../RETRO.md) · [ADR-0001](0001-tech-stack-dotnet-json-wpf.md)

## 背景

[ADR-0001](0001-tech-stack-dotnet-json-wpf.md) 已选定 `.NET 10 + JSON + WPF` 作为 V2 桌面外壳方向，但未细化 V2 实现细节。进入 V2 前需拍板 5 项落地契约：
- 桌面外壳的具体风格与依赖边界（是否引入第三方 UI 框架）
- 托盘常驻与全局热键由 `SceneSwitch.Cli` 还是新的 `SceneSwitch.Desktop` 承接
- 配置与日志默认路径如何收敛，避免依赖进程当前工作目录
- 显示切换是否写入 Windows 显示配置数据库（`SDC_SAVE_TO_DATABASE`）
- V2 MVP 范围与向后兼容策略

本机已具备 `.NET SDK 10.0.302`（含 `Microsoft.WindowsDesktop.App 10.0.10`）与 `System.Windows.Forms` / `NotifyIcon`，零安装即可开工。

## 决策

1. **WPF 风格与依赖**：采用**原生 WPF + 轻量 Win11 DWM 暗色标题栏 / Mica P/Invoke（`DwmSetWindowAttribute`）**，**零第三方 NuGet 运行时依赖**；`SceneSwitch.Desktop` 仅因 `NotifyIcon` 启用 `UseWindowsForms`。
2. **进程形态**：**`SceneSwitch.Desktop` 接管日常托盘常驻与全局热键**，与既有 `tray` 共享 **`Local\SceneSwitch.Tray`** 单实例互斥锁；`SceneSwitch.Cli` 退居命令行脚本与排障入口。
3. **配置与日志路径**：`--config` 显式参数优先 + **`%LOCALAPPDATA%\scene-switch\scenes.json`** 兜底（缺文件时 Desktop 引导复制示例或采集当前快照）；日志与 `JsonlTransitionLogger.DefaultLogPath` 对齐为 **`%LOCALAPPDATA%\scene-switch\logs\transitions.jsonl`**。
4. **`SDC_SAVE_TO_DATABASE`**：**保持关闭**，显示切换仅会话级生效，不写入 Windows 显示配置数据库。
5. **V2 MVP 范围**：`Desktop` 四页（总览 / 场景配置 / 切换历史 / 设置与托盘）+ 激活 `volume_percent`（`IAudioEndpointVolume` ACL + 逆序回滚，`null` 兼容）+ 固定默认配置路径 + 可选开机自启托盘（`HKCU\...\Run`）+ 拆分 `TransitionOrchestrator.ApplyAsync`。

## 备选方案对比

### WPF 风格与依赖

| 维度 | 方案 A：纯原生 WPF（选定基线） | 方案 B：原生 WPF + 轻量 DWM Mica（**选定**） | 方案 C：WPF-UI 等第三方控件库 |
|---|---|---|---|
| 第三方 NuGet 运行时依赖 | 0 | **0** | 多个（主题/控件/图标库） |
| Win11 观感 | 普通窗口，偏朴素 | **暗色标题栏 + Mica，接近系统原生** | 开箱即用的现代控件风格 |
| 实现成本 | 最低 | 低（少量 `DwmSetWindowAttribute` P/Invoke，失败可降级） | 低（但需学习其 API 与版本升级节奏） |
| 与 ADR-0001 / 本项目约束一致性 | 一致 | **一致** | 与「零第三方运行时依赖」原则冲突 |
| 风险 | 观感一般 | 依赖未公开窗口属性（`DWMWA_USE_IMMERSIVE_DARK_MODE` / `DWMWA_SYSTEMBACKDROP_TYPE`），需按 Win11 版本降级 | 供应链与升级兼容风险 |

结论：选择方案 B。DWM 调用全部隔离在 `Desktop` 表现层的薄封装内，系统不支持时静默降级为方案 A，不污染核心层。

### 托盘常驻归属

| 维度 | 方案 A：`Cli` 继续常驻托盘 | 方案 B：`Desktop` 接管托盘与热键（**选定**） |
|---|---|---|
| 用户日常入口 | 需手动启动黑框进程 | **双击桌面应用即常驻托盘** |
| 与配置面板一致性 | 面板与托盘分属两进程，状态易分裂 | **同一进程内共享配置与日志** |
| 命令行/脚本场景 | 保留 | **`Cli` 保留为脚本与排障入口** |
| 单实例保护 | `Local\SceneSwitch.Tray` | **沿用同一互斥锁，防止 Desktop 与 tray 同时常驻** |

### 默认路径收敛

| 维度 | 方案 A：保留 `./scenes.json` | 方案 B：`%LOCALAPPDATA%\scene-switch\`（**选定**） |
|---|---|---|
| 启动位置无关性 | 依赖工作目录，开机自启时易找不到配置 | **与工作目录无关** |
| 与现有日志路径 | 日志在 `%LOCALAPPDATA%`，配置在 CWD，两处分裂 | **配置与日志同根目录** |
| 权限 | 工作目录可能在受保护位置 | **用户目录天然可写** |
| 显式覆盖 | `--config` | **`--config` 继续优先，兼容旧用法** |

### `SDC_SAVE_TO_DATABASE`

| 维度 | 方案 A：启用并写入显示配置数据库 | 方案 B：保持关闭（**选定**） |
|---|---|---|
| 变更范围 | 会修改系统级显示配置数据库，副作用持久化 | **会话级生效，退出/回滚后不残留** |
| 与 V1 行为 | 行为改变，需额外回归 | **与 V1 完全一致** |
| 风险 | 写入脏状态难以回滚 | 重启后需重新 `apply`，可接受 |

## 后果与权衡

- **正面收益**：
  - 零第三方运行时依赖，延续 ADR-0001 的零安装与供应链简单优势；
  - `Desktop` 与 `Application` / `Infrastructure` 同进程直调，无需 IPC，托盘菜单、热键、确认弹窗、日志共用同一套编排器；
  - 路径与工作目录解耦，开机自启和从任意目录启动都可稳定找到配置；
  - 显示切换不写系统数据库，回滚边界清晰。
- **已知代价**：
  - DWM 暗色标题栏 / Mica 依赖 Win11 未公开属性，需在旧版本或异常时降级，且无法在无桌面会话的 CI 中自动验证；
  - `Desktop` 因 `NotifyIcon` 启用 `UseWindowsForms`，WPF + WinForms 混用会增加少量运行时开销与命名空间冲突风险（需在表现层显式消歧）；
  - `%LOCALAPPDATA%` 路径迁移后，依赖旧 `./scenes.json` 隐式约定的脚本需显式传 `--config` 或迁移文件；
  - `SDC_SAVE_TO_DATABASE` 关闭意味着重启后系统可能回到默认显示拓扑，需要用户再次 `apply` 或使用开机流程。
- **重新评估条件**：
  - 若 DWM 未公开属性在系统更新后频繁失效，退回纯原生 WPF 主题（方案 A）；
  - 若后续需要更丰富控件或跨平台，再评估第三方控件库或迁移前端；
  - 若真机观察到重启后显示拓扑丢失已影响日常使用，再评审显式启用 `SDC_SAVE_TO_DATABASE` 并补真机回归；
  - 若 `UseWindowsForms` 混用引发不可控冲突，可评估仅用 Win32 `Shell_NotifyIcon` P/Invoke 替代 `NotifyIcon`。
