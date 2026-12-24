# ADR-0003：架构深化改造（01–05）与旧版 CLI 托盘退役

- **状态**：Accepted（2026-12-25）
- **决策人**：项目作者（基于 `/improve-codebase-architecture` 全量体检报告拍板）
- **关联文档**：[ADR-0001](0001-tech-stack-dotnet-json-wpf.md) · [ADR-0002](0002-wpf-native-dwm-host-and-paths.md) · [ARCHITECTURE.md](../ARCHITECTURE.md) · [GLOSSARY.md](../../GLOSSARY.md)

## 背景

在完成 V2.2 静默自启后，对 `scene-switch`（96 个 `.cs` / 12,304 行、341 个测试）执行全量架构深化与测试审计，发现 5 项高价值结构性摩擦：

1. **组合根漂移与重入锁失效**：`Cli/Program.cs`、`Cli/Tray/TrayApplicationContext.cs` 与 `DesktopTransitionRunner` 三处各自手工组装 `ActionRegistry`，导致 CLI 侧漏注册 `CustomScriptAction`；且 `DesktopTransitionRunner.RunAsync` 每次调用都新建 `TransitionOrchestrator`，绕过了实例级 `RejectedBusy` 重入锁。
2. **双套常驻宿主重复（~900 行）**：`Cli/Tray` 与 `Desktop` 各自维护 Win32 `RegisterHotKey` P/Invoke、`Local\SceneSwitch.Tray` 互斥锁、托盘菜单与倒计时窗体。
3. **UI 层承载领域规则并跨缝泄漏**：`ScenesViewModel` 膨胀至 834 行；`DesktopSceneInference` 位于 Desktop 层却直接穿透依赖 `Infrastructure` 的 `DisplayMatcher` / `AudioEndpointMatcher`，且 0 单测。
4. **后台触发强耦合 UI 卡片**：`MainViewModel.SwitchSceneByIdAsync` 将托盘/热键切换路由进 `OverviewViewModel` 的卡片集合。
5. **浅包装与脆弱测试接缝**：`PendingConfirmCountdown` 等单行枚举透传未通过删除测试；`CoreAudioActionTests` 依赖 1 秒真实等待与轮询次数硬断言，STA 测试缺少超时上限。

## 决策

1. **统一 Real Action 组合根与长生命周期 Orchestrator（候选 01）**：
   - 在 `SceneSwitch.Infrastructure` 新增 `RealActionRegistryFactory`，集中注册全部 4 个 Real Action（Display / Audio / Steam / CustomScript），CLI 与 Desktop 共用；
   - `DesktopTransitionRunner` 持有长生命周期 `TransitionOrchestrator`（仅当 `IgnoreDisplayDrivers` 变化时重建），恢复实例级 `RejectedBusy` 互斥保护；
   - 为 `DesktopAppServices` 增加可选依赖注入构造函数/接缝，支持无硬件端到端测试。
2. **退役并删除旧版 `Cli/Tray`（候选 02）**：
   - 严格落实 [ADR-0002](0002-wpf-native-dwm-host-and-paths.md)「`SceneSwitch.Desktop` 接管日常托盘常驻与全局热键，`SceneSwitch.Cli` 退居脚本与排障入口」；
   - 删除 `src/SceneSwitch.Cli/Tray/` 与 `src/SceneSwitch.Cli/Hotkeys/`，移除 `Cli` 的 `tray` 子命令与不必要的 WinForms 依赖（`SceneSwitch.Cli` 回归纯控制台工具）。
3. **场景编辑校验与实时场景推断下沉（候选 03）**：
   - 将场景匹配与草稿校验下沉为纯进程内深度模块，消除 `Desktop` 对 `Infrastructure` Matcher 的直接穿透依赖，将 `ScenesViewModel` 瘦身为薄表现层适配器，并补齐纯内存单测。
4. **解耦托盘/热键触发与 Overview UI 卡片（候选 04）**：
   - 引入 UI 无关的 `DesktopSwitchCoordinator`，统一承接托盘、热键与总览页按钮触发，通过事件向 ViewModel 同步状态，解除 `MainViewModel.SwitchSceneByIdAsync` 对 `OverviewViewModel` 卡片集合的依赖。
5. **清理浅模块与加固测试接缝（候选 05）**：
   - 将 `PendingConfirmCountdown` 折叠入弹窗状态模块，清理未通过删除测试的浅包装；
   - 为 `CoreAudioAction` 注入 `TimeProvider` 接缝（消除 1 秒墙钟等待），为 STA 测试加上超时上限，并同步修正 `docs/ARCHITECTURE.md`。

## 后果与权衡

- **正面收益**：
  - 根治 CLI 漏跑 `CustomScriptAction` 与 Desktop 绕过重入锁两个真实缺陷；
  - 净删约 900+ 行重复宿主代码，`SceneSwitch.Cli` 不再依赖 WinForms；
  - 领域校验、场景推断与切换协调全部具备纯内存可测 seam，测试更快且更稳定。
- **已知代价**：
  - `scene-switch tray` 命令行子命令正式退役，日常托盘常驻统一由 `SceneSwitch.Desktop.exe [--minimized]` 承担（与 ADR-0002 一致）。
- **重新评估条件**：若未来确需无 WPF 环境的极简托盘守护进程，再基于共享的 `Infrastructure` 宿主原语单独评估，不再复制 Win32 热键与互斥锁代码。
