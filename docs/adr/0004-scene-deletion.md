# ADR-0004：新增场景删除能力（Desktop UI + CLI）与零场景安全降级

- **状态**：Accepted（2026-12-29）
- **决策人**：项目作者
- **关联文档**：[ADR-0001](0001-tech-stack-dotnet-json-wpf.md) · [ADR-0002](0002-wpf-native-dwm-host-and-paths.md) · [ADR-0003](0003-architecture-deepening-and-cli-tray-retirement.md) · [ARCHITECTURE.md](../ARCHITECTURE.md) · [README.md](../../README.md)

## 背景

目前 `scene-switch` 仅支持通过 CLI `capture` 或 Desktop「场景配置」页的新增/录制功能向 `scenes.json` 添加场景，尚无删除已有场景的官方入口（Desktop `ScenesView` 无删除按钮，CLI `Program.cs` 无删除子命令）。用户若需清理临时或不再使用的场景（如测试录制产生的场景条目），只能手动编辑 `%LOCALAPPDATA%\scene-switch\scenes.json`，存在误破坏 JSON 结构或遗留脏内存状态的风险。

同时，代码中部分模块对标准场景 ID（`bedroom-office`、`livingroom-game`）及非空场景列表存在隐式假设（如 `App.xaml.cs` 全局热键绑定、`DesktopTrayHost` 置顶菜单、`OverviewViewModel` 热键状态展示），需要明确删除场景时的边界约束与降级策略。

## 决策

1. **Desktop UI 删除交互与即时原子写盘**：
   - 在 `ScenesView` 顶部场景选择栏旁增加「删除场景」按钮，触发后弹出二次确认弹窗；
   - 用户确认删除后，立即从工作副本移除目标场景并调用 `ISceneRepository.SaveAsync` 原子写入磁盘（`scenes.json`），随后通过 `MainViewModel.ApplyConfigFromEditor` 同步刷新总览页（`OverviewViewModel`）、设置页（`SettingsViewModel`）、场景配置页（`ScenesViewModel`）、系统托盘菜单（`DesktopTrayHost.UpdateMenu`）与全局热键（`App.RefreshHotkeys`）。
2. **CLI 新增 `delete` 子命令**：
   - 在 `SceneSwitch.Cli` 新增 `delete <scene-id> [--config <path>]` 子命令，直接执行删除并原子保存，无需交互确认；
   - 当缺少 `<scene-id>`、未知参数、目标场景不存在或配置文件加载/校验失败时，将错误信息输出至 `stderr` 并返回退出码 `2`；删除成功返回退出码 `0`。
3. **完全放开删除边界与全链路安全降级**：
   - 允许删除任意场景，包括配置中的最后一个场景（允许 `scenes` 为空，即 0 个场景）以及被内置热键引用的标准场景（`bedroom-office`、`livingroom-game`）；
   - 当在 Desktop UI 中删除被 `switch_bedroom` 或 `switch_livingroom` 热键绑定的场景时，确认弹窗明确给出提示；
   - 全链路（`SceneDraftValidator` / `SceneConfigValidation` 校验器、CLI `list`、Desktop `Scenes` / `Overview` / `Tray` / `Hotkeys`）必须安全兼容 0 个场景及缺省标准场景；当全局热键触发时若对应场景已不存在，`DesktopSwitchCoordinator` / `App` 安全提示而不崩溃。
4. **本机配置保护**：
   - 本次功能开发与自动化测试均使用临时目录或纯内存 Fake，严禁触碰或修改用户本机 `%LOCALAPPDATA%\scene-switch\scenes.json`。

## 后果与权衡

- **正面收益**：
  - 用户可通过 Desktop 图形界面或 CLI 脚本安全清理不需要的场景配置，无需手工编辑 JSON；
  - Desktop 确认删除后立即原子写盘并广播 `ConfigUpdated`，避免「未保存草稿」与删除动作混杂导致的认知负担，同时保证托盘与热键状态实时一致；
  - 彻底解除对非空配置与标准场景 ID 必须存在的隐式假设，系统在 0 场景或仅自定义场景下依然稳定运行。
- **已知代价**：
  - CLI `delete` 为无确认直删命令，误传 `<scene-id>` 会直接从配置文件移除该条目（可通过 `--config` 隔离测试配置或手动恢复）；
  - 删除 `bedroom-office` 或 `livingroom-game` 后，对应的 `hotkeys.switch_bedroom` / `hotkeys.switch_livingroom` 配置项仍保留在 `scenes.json` 中，直至用户重新创建同名场景或修改热键，触发该热键时仅提示找不到场景。
- **重新评估条件**：若未来支持为任意自定义场景动态绑定任意数量热键，需同步调整热键配置结构与删除时的关联清理提示。
