# scene-switch 系统架构与契约设计（ARCHITECTURE.md）

> **文档状态**：现行架构基线（已对齐 ADR-0003 / ADR-0004 改造后的代码现状）  
> **更新日期**：2026-12-29  
> **前置依据**：[PRD.md](PRD.md) · [PRD-V2.md](PRD-V2.md) · [SPIKE.md](SPIKE.md) · [ADR-0001](adr/0001-tech-stack-dotnet-json-wpf.md) · [ADR-0002](adr/0002-wpf-native-dwm-host-and-paths.md) · [ADR-0003](adr/0003-architecture-deepening-and-cli-tray-retirement.md) · [ADR-0004](adr/0004-scene-deletion.md) · [GLOSSARY.md](../GLOSSARY.md)

---

## 1. 分层倒置与目录边界

采用 **5 个独立 `.csproj` + 1 个测试项目**，由 `.NET` 编译器在**编译期硬拦截**跨层依赖泄露。

```text
scene-switch.sln
├── src/
│   ├── SceneSwitch.Domain/            # 核心领域层（零外部包、零 Win32 依赖）
│   │   ├── Models/                    # SceneDefinition, SceneConfigFile, DisplayTarget, AudioTarget, SteamPolicy, ScriptPolicy, TransitionDefaults/Report 等
│   │   └── Contracts/                 # ISwitchAction, ActionPhase, IConfirmationPrompt, ConfirmDecision, ISceneRepository, TransitionOutcome
│   ├── SceneSwitch.Application/       # 编排应用层（仅引用 Domain）
│   │   ├── ActionRegistry.cs          # 注册并按 Phase / Order 排序 ISwitchAction
│   │   ├── TransitionOrchestrator.cs  # 幂等调和、单重入锁、PendingConfirm、逆序回滚
│   │   ├── Hotkeys/HotkeyParser.cs    # 全局热键字符串解析与校验（CLI 与 Desktop 共用）
│   │   └── Scenes/                    # SceneDraftValidator（草稿校验/领域转换）、SceneDraftMapper（纯映射辅助）
│   ├── SceneSwitch.Infrastructure/    # 基础设施与防腐层 ACL（仅引用 Domain）
│   │   ├── Composition/               # RealActionRegistryFactory（CLI/Desktop 共用组合根）
│   │   ├── Matching/                  # LiveSceneInference（只读实时场景推断，含 LiveHardwareState）
│   │   ├── Display/                   # Win32 CCD API + 内部 DPI (-3/-4) ACL
│   │   ├── Audio/                     # Core Audio COM + IPolicyConfig / IAudioEndpointVolume ACL
│   │   ├── Steam/                     # Steam URI / 顶层窗口 WM_CLOSE ACL
│   │   ├── Script/                    # CustomScriptAction + ProcessScriptRunner（确认后自定义脚本）
│   │   ├── Startup/                   # AutostartService（HKCU Run）+ AutostartCommandInspector
│   │   ├── Config/                    # System.Text.Json 配置仓库（schema_version 校验/迁移）与默认路径收敛
│   │   └── Logging/                   # 结构化 JSONL 日志与历史读取（JsonlTransitionLogger / JsonlTransitionHistoryReader）
│   ├── SceneSwitch.Cli/               # 纯控制台脚本/排障入口（引用 Application + Infrastructure，无托盘/热键）
│   │   ├── Program.cs                 # 命令分发：list / apply / audio-list / display-list / capture / delete / --help
│   │   ├── CliInspectionCommands.cs   # 只读显示/音频发现视图
│   │   ├── CliReportFormatter.cs      # 切换报告与退出码格式化
│   │   ├── ConsoleConfirmationPrompt.cs # 控制台确认提示
│   │   └── Mock/                      # MockData / MockSwitchAction / StaticConfirmationPrompt（--mock 冒烟）
│   └── SceneSwitch.Desktop/           # WPF 桌面外壳（已完整实现，接管日常托盘常驻与全局热键）
│       ├── App.xaml(.cs) / MainWindow.xaml(.cs)  # 手工组合根、单实例互斥、托盘/热键生命周期
│       ├── Services/                  # DesktopAppServices、DesktopSwitchCoordinator、DesktopTransitionRunner、DesktopSnapshotService、DesktopConfigBootstrap 等
│       ├── Windows/                   # PendingConfirmSession（倒计时/单次决议状态）、PendingConfirmWindow（置顶确认弹窗）
│       ├── Tray/                      # DesktopTrayHost（NotifyIcon 托盘）、SingleInstanceGuard（Local\SceneSwitch.Tray 互斥锁）
│       ├── Interop/                   # GlobalHotkeyHost（RegisterHotKey）、DwmBackdropHelper、AppIconLoader
│       ├── ViewModels/                # Main/Overview/Scenes/Settings/History/SceneCard/DisplayTargetEditor
│       ├── Views/                     # OverviewView / ScenesView / HistoryView / SettingsView
│       ├── Converters/                # WPF 值转换器
│       ├── Themes/DarkTheme.xaml      # 暗色主题资源
│       └── Assets/app.ico             # 应用图标
├── tests/
│   └── SceneSwitch.Tests/             # xUnit 单元/逻辑测试（引用全部 5 个 src 项目）
│       └── Fakes/                     # 纯内存 Fake：FakeAudioBackend / FakeDisplayBackend / FakeSteamBackend / FakeSwitchAction / FakeConfirmationPrompt
└── docs/
    └── examples/scenes.example.json   # 声明式配置模板（schema_version: 1）
```

### 依赖方向图（编译期强约束）

```mermaid
flowchart TB
  CLI["SceneSwitch.Cli<br/>(纯控制台脚本/排障入口)"]
  DESK["SceneSwitch.Desktop<br/>(WPF 外壳：托盘 / 热键 / 弹窗 / 配置面板)"]
  APP["SceneSwitch.Application<br/>(TransitionOrchestrator / ActionRegistry / SceneDraft*)"]
  DOM["SceneSwitch.Domain<br/>(SceneDefinition / 契约)"]
  INF["SceneSwitch.Infrastructure<br/>(CCD ACL / Core Audio ACL / Steam ACL / Script / Startup / JSON)"]
  TST["SceneSwitch.Tests<br/>(纯内存 Fake + 逻辑单测)"]

  CLI --> APP
  CLI --> INF
  DESK --> APP
  DESK --> INF
  APP --> DOM
  INF --> DOM
  TST --> DOM
  TST --> APP
  TST --> INF
  TST --> CLI
  TST --> DESK
```

> **为什么这么分？**  
> 编排层 `Application` 与核心模型 `Domain` **完全不知道** `user32.dll`、`IPolicyConfig` 或 `Mi TV`。将来新增「开关 HDR」功能，只需在 `Infrastructure` 新写一个 `HdrAction : ISwitchAction` 并在 `RealActionRegistryFactory` 中注册进 `ActionRegistry`，**`TransitionOrchestrator` 一行代码都不用改**（开闭原则 OCP）。
> 按照 [ADR-0003](adr/0003-architecture-deepening-and-cli-tray-retirement.md)，旧版 `Cli/Tray` 与 `Cli/Hotkeys` 已退役删除，托盘常驻与全局热键统一由 `SceneSwitch.Desktop` 承担，`SceneSwitch.Cli` 回归纯控制台工具。

---

## 2. 核心领域契约（签名蓝图）

> 此处定义接口与数据结构契约，实现位于 `src/SceneSwitch.Domain/` 与各适配器。

### 2.1 Action 生命周期阶段与契约

```csharp
namespace SceneSwitch.Domain.Contracts;

/// <summary>Determines when an action runs relative to the PendingConfirm safety gate.</summary>
public enum ActionPhase
{
    /// <summary>Runs before PendingConfirm (e.g., Display, Audio) and participates in rollback.</summary>
    PreConfirm = 1,

    /// <summary>Runs only after the transition is confirmed or requires no confirm (e.g., Steam Big Picture).</summary>
    PostConfirm = 2,
}

public interface ISwitchAction
{
    /// <summary>Unique stable identifier, e.g. "display", "audio", "steam".</summary>
    string Id { get; }

    /// <summary>Execution phase relative to PendingConfirm.</summary>
    ActionPhase Phase { get; }

    /// <summary>Ascending execution order within the phase (e.g., display=10, audio=20).</summary>
    int Order { get; }

    /// <summary>Pre-flight check before touching system state (e.g., target monitor online).</summary>
    Task<PreflightResult> PreflightAsync(SceneDefinition target, CancellationToken ct);

    /// <summary>Captures current live state into the snapshot bucket for this action.</summary>
    Task<ActionSnapshot> CaptureAsync(CancellationToken ct);

    /// <summary>Compares live state against target scene for idempotent reconciliation.</summary>
    Task<ActionDiff> DiffAsync(ActionSnapshot current, SceneDefinition target, CancellationToken ct);

    /// <summary>Applies target state; may return Degraded (warning without triggering rollback).</summary>
    Task<ActionApplyResult> ApplyAsync(SceneDefinition target, TransitionContext ctx, CancellationToken ct);

    /// <summary>Restores the previously captured snapshot state on timeout, cancel, or failure.</summary>
    Task<ActionRollbackResult> RollbackAsync(ActionSnapshot previous, CancellationToken ct);
}
```

### 2.2 编排器与辅助端口

```csharp
public interface IConfirmationPrompt
{
    /// <summary>Shows a countdown dialog/notification bound to global confirm hotkey.</summary>
    Task<ConfirmDecision> WaitForDecisionAsync(
        string targetSceneName,
        TimeSpan timeout,
        CancellationToken ct);
}

public enum ConfirmDecision { Confirmed, Cancelled, TimedOut }

public interface ISceneRepository
{
    Task<SceneConfigFile> LoadAsync(string path, CancellationToken ct);
    Task SaveAsync(string path, SceneConfigFile config, CancellationToken ct);
}

/// <summary>Structured outcome for a single Transition execution.</summary>
public enum TransitionOutcome
{
    NoOpAlreadySatisfied,
    DryRunPlanned,
    PreflightFailed,
    Committed,
    CommittedWithWarnings,
    RolledBackTimeout,
    RolledBackCancelled,
    RolledBackError,
    RollbackPartialFailure,
    RejectedBusy,
}
```

---

## 3. `Transition` 编排状态机（决策 2B）

```mermaid
stateDiagram-v2
  [*] --> GuardBusy
  GuardBusy --> RejectedBusy: "已有活跃 Transition"
  GuardBusy --> Preflight: "获取单重入锁"

  Preflight --> PreflightFailed: "任一 Action 前置失败 (如 Mi TV 离线)"
  Preflight --> CaptureSnapshot: "全部通过"

  CaptureSnapshot --> DiffActions: "记录切换前 Snapshot"
  DiffActions --> NoOp: "无差异 (全部已满足)"
  DiffActions --> DryRunPlanned: "--dry-run"
  DiffActions --> ApplyingPreConfirm: "存在待补齐项"

  ApplyingPreConfirm --> RollingBack: "硬失败 (display 等)"
  ApplyingPreConfirm --> WaitConfirm: "PreConfirm 完成且 require_confirm=true"
  ApplyingPreConfirm --> ApplyingPostConfirm: "PreConfirm 完成且 require_confirm=false (卧室 fallback)"

  WaitConfirm --> RollingBack: "超时 (默认 15s) / 用户取消"
  WaitConfirm --> ApplyingPostConfirm: "弹窗或热键确认"

  ApplyingPostConfirm --> Committed: "全部成功"
  ApplyingPostConfirm --> CommittedWithWarnings: "含降级告警 (如音频 8s 超时)"

  RollingBack --> RolledBack: "按已执行 PreConfirm 逆序回滚"
  RolledBack --> [*]
  NoOp --> [*]
  DryRunPlanned --> [*]
  PreflightFailed --> [*]
  Committed --> [*]
  CommittedWithWarnings --> [*]
  RejectedBusy --> [*]
```

### 硬性编排不变量
1. **单重入保护**：进程内同一时刻仅允许 1 个活跃 `Transition`；并发快捷键触发返回 `RejectedBusy`。`DesktopTransitionRunner` 持有长生命周期 `TransitionOrchestrator`（仅当 `IgnoreDisplayDrivers` 变化时重建），恢复实例级互斥保护。
2. **先检查再采集再 diff**：只有真正需要变更的 `Action` 才进入 `ApplyAsync`；`--dry-run` 在 `DiffActions` 后立即返回计划表，零副作用。
3. **PreConfirm 逆序回滚**：当切向客厅的 `PendingConfirm` 超时或取消时，仅对**本轮实际执行过的** `PreConfirm` Action 按 `Order` 逆序调用 `RollbackAsync`（例如先还原音频 `20`，再还原显示 `10`）。
4. **降级不误杀**：`audio` 等待目标端点上线超时（默认 `8s`）时返回 `Degraded`，记录结构化告警并保留显示，**不**触发回滚。
5. **卧室保底直达**：`bedroom-office` 的 `require_confirm = false`，跳过 `WaitConfirm`，直接进入 `PostConfirm`（退出 Steam Big Picture，不杀游戏）。
6. **回滚尽最大努力**：某个 `Action` 回滚失败时，不中断其余 `Action` 的逆序回滚，最终返回 `RollbackPartialFailure` 并打印人工恢复指引。
7. **自定义脚本不阻断**：`CustomScriptAction`（`PostConfirm`，`Order = 20`）在确认后运行可选用户脚本；脚本失败不阻塞或回滚切换。

---

## 4. 防腐层（ACL）、组合根与深度模块

所有 Windows 私有/未公开细节一律锁死在 `SceneSwitch.Infrastructure`：

| 子域 | Infrastructure 适配器 | 封装的底层细节 | 匹配与防漂移策略（3A） |
|---|---|---|---|
| **显示与 DPI** | `CcdDisplayAction` / `CcdDisplayBackend` | `QueryDisplayConfig`、`SetDisplayConfig`、`DisplayConfigGet/SetDeviceInfo`（含内部 `-3` / `-4` DPI 包） | **过滤忽略 `Virtual Display Driver`**；优先匹配 `monitor_path`，兜底 `edid_key`（如 `CMT2705`/`IPSFFFF`/`XMD00EA`）+ `friendly_name`；命中 `0` 或 `>1` 时报错 |
| **音频端点** | `CoreAudioAction` / `CoreAudioBackend` | `IMMDeviceEnumerator`、`IPropertyStore`、未公开 `IPolicyConfig::SetDefaultEndpoint`（同时设 `eConsole` / `eMultimedia` / `eCommunications`）、`IAudioEndpointVolume`（`volume_percent`） | 优先匹配端点 `id`，兜底 `adapter_name` + **剥离开头数字前缀（`^\d+\s*-\s*`）后的友好名**（兼容 `1 - GM27-CQS` ↔ `2 - GM27-CQS`）；显示切完后轮询等待上线（默认 `8s`） |
| **Steam** | `SteamBigPictureAction` / `SteamWin32Backend` / `SteamBigPicturePolicy` | `steam://open/bigpicture` 拉起；枚举可见顶层窗口并向 Big Picture 窗口发送 `WM_CLOSE` | 不单信注册表 `RunningAppID`；绝不对游戏进程发 `Kill` |
| **自定义脚本** | `CustomScriptAction` / `ProcessScriptRunner` | 按脚本扩展名经 PowerShell 等解释器启动外部进程，带超时与环境变量 | `PostConfirm` 阶段执行；失败/超时不触发回滚 |
| **开机自启** | `AutostartService` / `WindowsRegistryAutostartService` / `AutostartCommandInspector` | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 读写 | 抽象 `IAutostartRegistryStore` 便于纯内存测试；命令校验独立为纯函数 |
| **配置仓库** | `JsonSceneRepository` / `SceneConfigPaths` | `System.Text.Json`，顶层强校验 `schema_version`；默认路径收敛到 `%LOCALAPPDATA%\scene-switch\` | 缺失或旧版本时走显式迁移器（拒绝静默丢字段）；`volume_percent` 为可选 `int?`（`null` 表示不改音量） |
| **日志与历史** | `JsonlTransitionLogger` / `JsonlTransitionHistoryReader` | 结构化 JSONL 追加与读取 | 默认日志 `%LOCALAPPDATA%\scene-switch\logs\transitions.jsonl` |

### 4.1 组合根与核心深度模块

- **`Infrastructure/Composition/RealActionRegistryFactory`**：CLI 与 Desktop 共用的组合根，集中注册 4 个 Real Action（Display / Audio / Steam / CustomScript），杜绝两处手工组装导致注册漂移。
- **`Infrastructure/Matching/LiveSceneInference`**：只读实时场景推断（`LiveHardwareState` + 评分），把显示/音频 Matcher 编排封装在 Infrastructure 内，消除 UI 层对 Matcher 的穿透依赖。
- **`Infrastructure/Script/`**：`CustomScriptAction` 与 `ProcessScriptRunner`（`IScriptRunner` 接缝）。
- **`Infrastructure/Startup/`**：`AutostartService`（`HKCU Run` 自启）与 `AutostartCommandInspector`（命令校验）。
- **`Application/Scenes/SceneDraftValidator` & `SceneDraftMapper`**：纯进程内草稿校验/领域转换与字符串映射，零 UI/硬件依赖，将 `ScenesViewModel` 瘦身为薄表现层适配器。
- **`Desktop/Services/DesktopSwitchCoordinator`**：UI 无关的切换协调器，统一承接托盘、热键与总览页按钮触发，通过事件同步状态，解除 `MainViewModel` 对 `OverviewViewModel` 卡片集合的耦合。
- **`Desktop/Services/DesktopTransitionRunner`**：持有长生命周期 `TransitionOrchestrator`，仅当 `IgnoreDisplayDrivers` 变化时重建。
- **`Desktop/Windows/PendingConfirmSession`**：倒计时与单次幂等决议状态机（注入 `TimeProvider`），`PendingConfirmWindow` 仅做视图绑定。

---

## 5. `schema_version` 配置模型与示例

见完整示例模板：[docs/examples/scenes.example.json](examples/scenes.example.json)。

关键兼容规则：
- 顶层必填 `"schema_version": 1`。
- 未来若新增字段（如 `hdr_enabled`），新字段须为可选或带默认值，确保旧版配置文件可无损升级加载。
- 全局参数（`confirm_timeout_secs`、`audio_wait_timeout_secs`、`ignore_display_drivers`、`hotkeys`）均集中放在 `defaults` / `hotkeys` 中，支持单场景覆写 `confirm_timeout_secs`。
- `volume_percent` 已启用为可选 `int?`（`null` 表示不改音量），`script` 为可选场景字段（`PostConfirm` 自定义脚本）。

---

## 6. 交付现状与纵向切片 Backlog（历史记录）

每完成 1 个切片必走：**接口确认 → 骨架/结对编写 → 单测/集成测 → `dotnet format --verify-no-changes` / `dotnet build` / `dotnet test` → 逐行讲解与 Commit**。

| 切片 | 目标闭环 | 状态 |
|---|---|---|
| **Slice 4.1** | 建 `scene-switch.sln` 与各 `.csproj`；实现 `Domain` 契约、`Application` 编排器与 CLI `apply --dry-run`；用内存 **Mock Action** 写满 xUnit 单测 | 已完成 |
| **Slice 4.2** | 实现 `JsonSceneRepository`（`schema_version: 1`）、`CoreAudioAction`（含 `IPolicyConfig` 与去前缀匹配 + `8s` 等待降级）、`SteamBigPictureAction` 与 CLI `capture` / `list` | 已完成 |
| **Slice 4.3** | 实现 `CcdDisplayAction`（`SetDisplayConfig` + `-4` DPI 缩放 + 离线前置拦截 + 忽略 `Virtual Display Driver`）+ 结构化日志（JSONL）+ 实机联调 `PendingConfirm` 回滚 | 已完成 |
| **Slice 4.4** | 托盘常驻、置顶倒计时确认弹窗与 `RegisterHotKey` 全局键盘快捷键 | 已由 `SceneSwitch.Desktop` 承接实现；旧版 `Cli/Tray`、`Cli/Hotkeys` 按 ADR-0003 退役删除 |
| **Slice 4.5（V2）** | 新增 `SceneSwitch.Desktop`（WPF），复用 `Application` + `Infrastructure` 提供可视化配置编辑与状态面板；激活 `volume_percent` | 已完整实现（四页 + 托盘/热键/弹窗/自启） |
| **ADR-0003 改造** | 组合根统一、旧 CLI 托盘退役、校验/推断/协调下沉、浅模块清理与测试加固 | 已完成 |

### 6.1 可执行入口现状

- **`SceneSwitch.Cli`（纯控制台脚本/排障入口）**：实际支持命令 `list`、`apply`、`audio-list`、`display-list`、`capture`、`delete` 与 `--help`；**无 `status` 与 `tray` 子命令**，不承载托盘常驻与全局热键。其中 `delete <scene-id> [--config <path>]` 直接删除指定场景并原子写盘（无需交互确认；参数缺失、场景不存在或配置错误输出至 `stderr` 并返回退出码 `2`，成功返回 `0`）。
- **`SceneSwitch.Desktop`（日常入口）**：WPF 外壳完整实现，接管托盘常驻、全局热键（`GlobalHotkeyHost`）、置顶确认弹窗（`PendingConfirmWindow` / `PendingConfirmSession`）与四页配置面板；支持 `--config`、`--log-file`、`--minimized` 启动参数。其中 `ScenesView` 支持编辑、采集新增以及「删除场景」（二次确认后立即原子写盘，并通过 `MainViewModel.ApplyConfigFromEditor` 自动刷新总览、设置页、托盘菜单与全局热键）；全链路支持删除任意场景（含最后一个场景及 `bedroom-office` / `livingroom-game`）并在 0 场景或缺省标准场景时安全降级。

---

## 7. 测试架构

- **`SceneSwitch.Tests`** 通过 `ProjectReference` 引用**全部 5 个 src 项目**（`Domain`、`Application`、`Infrastructure`、`Cli`、`Desktop`），当前含 24 个 `*Tests.cs` 测试文件与 5 个纯内存 Fake（`FakeAudioBackend`、`FakeDisplayBackend`、`FakeSteamBackend`、`FakeSwitchAction`、`FakeConfirmationPrompt`）。
- 覆盖纯内存 Fake 驱动的编排器/适配器单测，以及 `SceneDraftValidator`、`LiveSceneInference`、`DesktopSwitchCoordinator`、`PendingConfirmSession` 等纯逻辑单测；`CoreAudioAction` 注入 `TimeProvider` 接缝避免墙钟等待。
- 依赖约束：`Desktop` 不得引用 `Cli`（有专门测试守护）。

---

## 8. Gate 3 通关确认清单（历史基线）

- [x] 分层倒置项目边界清晰，编译器硬拦截跨层引用
- [x] 核心契约（`ISwitchAction`、`ActionPhase`、`IConfirmationPrompt`、`TransitionOutcome`）已定稿
- [x] 时序（决策 2B）与多层匹配器（决策 3A）已与 PRD 对齐
- [x] 示例配置模板已落盘：[docs/examples/scenes.example.json](examples/scenes.example.json)
- [x] **Gate 3**：用户确认架构与切片计划，进入 Stage 4 · Slice 4.1
- [x] **ADR-0003**：架构深化改造落地，本文档已同步至当前代码现状
