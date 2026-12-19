# scene-switch 系统架构与契约设计（ARCHITECTURE.md）

> **文档状态**：定稿草案（待过 Gate 3 后进入 Stage 4 编码）  
> **更新日期**：2026-12-19  
> **前置依据**：[PRD.md](PRD.md) · [SPIKE.md](SPIKE.md) · [ADR-0001](adr/0001-tech-stack-dotnet-json-wpf.md) · [GLOSSARY.md](../GLOSSARY.md)

---

## 1. 分层倒置与目录边界

采用 **4 个独立 `.csproj` + 1 个测试项目**，由 `.NET` 编译器在**编译期硬拦截**跨层依赖泄露。

```text
scene-switch.sln
├── src/
│   ├── SceneSwitch.Domain/            # 核心领域层（零外部包、零 Win32 依赖）
│   │   ├── Models/                    # Scene, Snapshot, DisplayTarget, AudioTarget, SteamPolicy
│   │   ├── Contracts/                 # ISwitchAction, IConfirmationPrompt, ISceneRepository
│   │   └── Errors/                    # DomainError, MatchAmbiguityError, TargetOfflineError
│   ├── SceneSwitch.Application/       # 编排应用层（仅引用 Domain）
│   │   ├── ActionRegistry.cs          # 注册并按 Phase / Order 排序 ISwitchAction
│   │   ├── TransitionOrchestrator.cs  # 幂等调和、单重入锁、PendingConfirm、逆序回滚
│   │   └── UseCases/                  # CaptureSceneUseCase, ApplySceneUseCase
│   ├── SceneSwitch.Infrastructure/    # 基础设施与防腐层 ACL（仅引用 Domain）
│   │   ├── Display/                   # Win32 CCD API + 内部 DPI (-3/-4) ACL
│   │   ├── Audio/                     # Core Audio COM + IPolicyConfig ACL
│   │   ├── Steam/                     # Steam URI / 窗口 WM_CLOSE ACL
│   │   ├── Config/                    # System.Text.Json 配置仓库（schema_version 校验/迁移）
│   │   └── Logging/                   # 结构化 JSONL / 控制台日志
│   └── SceneSwitch.Cli/               # Interface 表现层（引用 Application + Infrastructure）
│       ├── Commands/                  # capture, apply [--dry-run], list, status
│       ├── Tray/                      # 系统托盘常驻、PendingConfirm 置顶倒计时弹窗
│       └── Hotkeys/                   # RegisterHotKey 全局键盘快捷键监听
├── tests/
│   └── SceneSwitch.Tests/             # xUnit 单元测试（仅用内存 Mock Action 测编排引擎）
└── docs/
    └── examples/scenes.example.json   # 声明式配置模板（schema_version: 1）
```

### 依赖方向图（编译期强约束）

```mermaid
flowchart TB
  CLI["SceneSwitch.Cli<br/>(Interface: CLI / 托盘 / 弹窗 / 热键)"]
  V2["SceneSwitch.Desktop<br/>(V2 WPF 外壳，预留)"]
  APP["SceneSwitch.Application<br/>(TransitionOrchestrator / ActionRegistry)"]
  DOM["SceneSwitch.Domain<br/>(Scene / Snapshot / ISwitchAction 契约)"]
  INF["SceneSwitch.Infrastructure<br/>(CCD ACL / Core Audio ACL / Steam ACL / JSON)"]
  TST["SceneSwitch.Tests<br/>(Mock Action 单测)"]

  CLI --> APP
  CLI --> INF
  V2 -.-> APP
  V2 -.-> INF
  APP --> DOM
  INF --> DOM
  TST --> APP
  TST --> DOM
```

> **为什么这么分？**  
> 编排层 `Application` 与核心模型 `Domain` **完全不知道** `user32.dll`、`IPolicyConfig` 或 `Mi TV`。将来新增「开关 HDR」功能，只需在 `Infrastructure` 新写一个 `HdrAction : ISwitchAction` 并在 DI 容器里注册进 `ActionRegistry`，**`TransitionOrchestrator` 一行代码都不用改**（开闭原则 OCP）。

---

## 2. 核心领域契约（签名蓝图）

> 此处只定义接口与数据结构契约，不写业务实现（实现将在 Stage 4 按切片结对完成）。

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

    /// <summary>Restores the previously captured snapshot state on timeout or failure.</summary>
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
1. **单重入保护**：进程内同一时刻仅允许 1 个活跃 `Transition`；并发快捷键触发返回 `RejectedBusy`。
2. **先检查再采集再 diff**：只有真正需要变更的 `Action` 才进入 `ApplyAsync`；`--dry-run` 在 `DiffActions` 后立即返回计划表，零副作用。
3. **PreConfirm 逆序回滚**：当切向客厅的 `PendingConfirm` 超时或取消时，仅对**本轮实际执行过的** `PreConfirm` Action 按 `Order` 逆序调用 `RollbackAsync`（例如先还原音频 `20`，再还原显示 `10`）。
4. **降级不误杀**：`audio` 等待目标端点上线超时（默认 `8s`）时返回 `Degraded`，记录结构化告警并保留显示，**不**触发回滚。
5. **卧室保底直达**：`bedroom-office` 的 `require_confirm = false`，跳过 `WaitConfirm`，直接进入 `PostConfirm`（退出 Steam Big Picture，不杀游戏）。
6. **回滚尽最大努力**：某个 `Action` 回滚失败时，不中断其余 `Action` 的逆序回滚，最终返回 `RollbackPartialFailure` 并打印人工恢复指引。

---

## 4. 防腐层（ACL）与多层匹配策略（决策 3A）

所有 Windows 私有/未公开细节一律锁死在 `SceneSwitch.Infrastructure`：

| 子域 | Infrastructure 适配器 | 封装的底层细节 | 匹配与防漂移策略（3A） |
|---|---|---|---|
| **显示与 DPI** | `CcdDisplayAction` | `QueryDisplayConfig`、`SetDisplayConfig`、`DisplayConfigGet/SetDeviceInfo`（含内部 `-3` / `-4` DPI 包） | **过滤忽略 `Virtual Display Driver`**；优先匹配 `monitor_path`，兜底 `edid_key`（如 `CMT2705`/`IPSFFFF`/`XMD00EA`）+ `friendly_name`；命中 `0` 或 `>1` 时报错 |
| **音频端点** | `CoreAudioAction` | `IMMDeviceEnumerator`、`IPropertyStore`、未公开 `IPolicyConfig::SetDefaultEndpoint`（同时设 `eConsole` / `eMultimedia` / `eCommunications`） | 优先匹配端点 `id`，兜底 `adapter_name` + **剥离开头数字前缀（`^\d+\s*-\s*`）后的友好名**（兼容 `1 - GM27-CQS` ↔ `2 - GM27-CQS`）；显示切完后轮询等待上线（默认 `8s`） |
| **Steam** | `SteamBigPictureAction` | `steam://open/bigpicture` 拉起；枚举进程 + 顶层窗口发送 `WM_CLOSE`（待 Slice 4.2 真机确认窗口类/标题） | 不单信注册表 `RunningAppID`；绝不对游戏进程发 `Kill` |
| **配置仓库** | `JsonSceneRepository` | `System.Text.Json`，顶层强校验 `schema_version` | 缺失或旧版本时走显式迁移器（拒绝静默丢字段）；`volume_percent` 作为可选 `int?` 预留 |

---

## 5. `schema_version` 配置模型与示例

见完整示例模板：[docs/examples/scenes.example.json](examples/scenes.example.json)。

关键兼容规则：
- 顶层必填 `"schema_version": 1`。
- 未来若新增字段（如 V2 启用 `volume_percent` 或 `hdr_enabled`），新字段须为可选或带默认值，确保旧版配置文件可无损升级加载。
- 全局参数（`confirm_timeout_secs`、`audio_wait_timeout_secs`、`hotkeys`）均集中放在 `defaults` / `hotkeys` 中，支持单场景覆写 `confirm_timeout_secs`。

---

## 6. Stage 4 纵向切片开发 Backlog（结对教练节奏）

每完成 1 个切片必走：**接口确认 → 骨架/结对编写 → 单测/集成测 → `dotnet format --verify-no-changes` / `dotnet build` / `dotnet test` → 逐行讲解与 Commit**。

| 切片 | 目标闭环 | 覆盖验收项 |
|---|---|---|
| **Slice 4.1** | 建 `scene-switch.sln` 与 5 个 `.csproj`；实现 `Domain` 契约、`Application` 编排器（单重入锁、幂等 diff、逆序回滚、`PendingConfirm` 状态机）与 CLI `apply --dry-run`；用内存 **Mock Action** 写满 xUnit 单测 | `AC-1`, `AC-3`（逻辑）, `AC-4`（状态机） |
| **Slice 4.2** | 实现 `JsonSceneRepository`（`schema_version: 1`）、`CoreAudioAction`（含 `IPolicyConfig` 与去前缀匹配 + `8s` 等待降级）、`SteamBigPictureAction`（含真机实测 `WM_CLOSE` 不杀游戏）与 CLI `capture` / `list` | `AC-5`, `AC-6` |
| **Slice 4.3** | 实现 `CcdDisplayAction`（`SetDisplayConfig` + `-4` DPI 缩放 + 离线前置拦截 + 忽略 `Virtual Display Driver`）+ 结构化日志（JSONL）+ 实机联调 `PendingConfirm` 回滚 | `AC-2`, `AC-4`（真机）, `AC-7` |
| **Slice 4.4** | 实现 `SceneSwitch.Cli` 托盘常驻、置顶倒计时确认弹窗（含取消/立即回滚）与 `RegisterHotKey` 全局键盘快捷键 | `AC-4`（完整 UX） |
| **Slice 4.5（V2）** | 新增 `SceneSwitch.Desktop`（WPF），复用 `Application` + `Infrastructure` 提供可视化配置编辑与状态面板；可选激活 `volume_percent` | V2 里程碑 |

---

## 7. Gate 3 通关确认清单

- [x] 四层倒置项目边界清晰，编译器硬拦截跨层引用
- [x] 核心契约（`ISwitchAction`、`ActionPhase`、`IConfirmationPrompt`、`TransitionOutcome`）已定稿
- [x] 时序（决策 2B）与多层匹配器（决策 3A）已与 PRD 对齐
- [x] 示例配置模板已落盘：[docs/examples/scenes.example.json](examples/scenes.example.json)
- [x] **Gate 3**：用户确认架构与切片计划，进入 Stage 4 · Slice 4.1
