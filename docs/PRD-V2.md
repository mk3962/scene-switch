# scene-switch 产品需求文档 V2（PRD-V2）

> **文档状态**：已定稿（V2 需求收束完成，作为 Slice 2.1–2.5 的唯一真源）  
> **更新日期**：2026-12-19  
> **目标设备**：当前本机主机（Windows 11 26H2 / Build 26300.9457）  
> **领域术语**：严格遵循 [GLOSSARY.md](../GLOSSARY.md) 中的 `Scene` / `Snapshot` / `Action` / `Transition`  
> **前置基线**：V1 已合并至 `main`（见 [PRD.md](PRD.md) · [ARCHITECTURE.md](ARCHITECTURE.md) · [RETRO.md](RETRO.md)）
> **配套 ADR**：[ADR-0001](adr/0001-tech-stack-dotnet-json-wpf.md) · [ADR-0002](adr/0002-wpf-native-dwm-host-and-paths.md)

---

## 1. V2 目标

V1 已交付可用的 CLI 引擎与托盘常驻（107 项单测全绿，真机 5 次切换零 warnings / 零 errors）。V2 的目标是在**不重写核心引擎、不引入第三方运行时依赖**的前提下，把 V1 的「命令行工具」升级为「日常可用的桌面托盘应用」：

1. **桌面化**：新增 `SceneSwitch.Desktop`（WPF 四页：总览 / 场景配置 / 切换历史 / 设置与托盘），接管日常托盘常驻与全局热键，`SceneSwitch.Cli` 退居命令行脚本与排障入口。
2. **补全音量能力**：激活 V1 在配置 schema 中预留的 `volume_percent`，经 `IAudioEndpointVolume` 防腐层读写音量并纳入逆序回滚。
3. **路径收敛**：配置与日志统一收敛到 `%LOCALAPPDATA%\scene-switch\`，消除对 `./scenes.json` 工作目录的隐式依赖。
4. **内核可维护性**：零行为变更地拆分 `TransitionOrchestrator.ApplyAsync`，并把纯逻辑 `HotkeyParser` 下沉到 `SceneSwitch.Application.Hotkeys` 供 Desktop 与 Cli 双端复用。

---

## 2. 已拍板的 5 项 V2 决策

| # | 决策项 | 拍板结论 |
|---|---|---|
| D1 | **V2 MVP 范围** | `SceneSwitch.Desktop`（WPF 四页）+ 激活 `volume_percent`（`IAudioEndpointVolume` ACL + 逆序回滚，`null` 兼容）+ 固定默认配置路径与可选开机自启托盘（`HKCU\...\Run`）+ 拆分 `TransitionOrchestrator.ApplyAsync` |
| D2 | **WPF 风格与依赖** | 原生 WPF + 轻量 Win11 DWM 暗色标题栏 / Mica P/Invoke（`DwmSetWindowAttribute`），**零第三方 NuGet 运行时依赖**；`Desktop` 仅因 `NotifyIcon` 启用 `UseWindowsForms` |
| D3 | **配置与日志路径** | `--config` 显式参数优先 + `%LOCALAPPDATA%\scene-switch\scenes.json` 兜底（缺文件时 Desktop 引导复制示例或采集当前快照）；日志与现有 `JsonlTransitionLogger.DefaultLogPath` 对齐为 `%LOCALAPPDATA%\scene-switch\logs\transitions.jsonl` |
| D4 | **进程形态** | `SceneSwitch.Desktop` 接管日常托盘常驻与全局热键（共享 `Local\SceneSwitch.Tray` 单实例互斥锁）；`SceneSwitch.Cli` 退居命令行脚本与排障入口 |
| D5 | **`SDC_SAVE_TO_DATABASE`** | 保持关闭（会话级生效，不写入 Windows 显示配置数据库） |

> 以上 5 项为后续所有 Slice 的硬约束，不得在实现中静默偏离；如需变更须先更新本文件与 [ADR-0002](adr/0002-wpf-native-dwm-host-and-paths.md)。

---

## 3. 与 V1 的兼容策略

1. **配置 schema 兼容**：保持 `schema_version: 1` 不变。`volume_percent` 为可选 `int?` 字段，V1 旧配置加载后为 `null`；**`null` 表示不改音量**，保持 V1 行为完全一致；非 `null` 时须为 `0..100`，越界在加载期报可读错误。
2. **行为回归基线**：V1 的 107 项单测全部保留并通过；V2 新行为只允许通过新配置字段或新入口（`Desktop`、新 CLI 参数）显式启用，不改变既有命令行默认行为（`apply` 仍按幂等调和与单向 `PendingConfirm` 语义执行）。
3. **默认路径迁移兼容**：CLI 既有的「当前目录 `./scenes.json`」隐式约定被 `SceneConfigPaths.Resolve(...)` 取代：`--config` 显式参数优先，否则使用 `%LOCALAPPDATA%\scene-switch\scenes.json`；`capture --output` 同样遵循该规则。旧用户需迁移配置时显式传 `--config` 或把文件放到默认目录。
4. **日志兼容**：`JsonlTransitionLogger` 的 JSONL 记录格式与 `DefaultLogPath`（`%LOCALAPPDATA%\scene-switch\logs\transitions.jsonl`）保持不变，V1 已产生的日志可直接作为 V2「切换历史」页数据源。
5. **分层与 ACL 不变**：继续遵守四层倒置（`Interface → Application → Domain ← Infrastructure`）与零第三方运行时依赖；OS/硬件调用只允许出现在 `Infrastructure` 的防腐层内。

---

## 4. 四页 UI 功能规格（`SceneSwitch.Desktop`）

### 4.1 总览（Overview）
- 显示当前场景推断结果（基于实时显示拓扑与默认音频端点与配置场景比对），以及当前生效的 `Scene` 名称、显示拓扑摘要、默认音频端点摘要。
- 提供「切换到卧室办公」「切换到客厅游戏」主操作按钮，行为与托盘/热键一致（含 `PendingConfirm` 倒计时弹窗与逆序回滚），执行中禁用重复触发并展示 `RejectedBusy` 语义。
- 显示当前配置路径与日志路径；配置文件缺失时给出「复制示例配置」或「采集当前快照为新场景」引导入口。

### 4.2 场景配置（Scenes）
- 列出 `scenes.json` 中全部 `Scene`，支持编辑 `display_name`、`require_confirm`、`confirm_timeout_secs`、各显示器目标（匹配键、主屏、分辨率、刷新率、坐标、旋转、DPI）、音频目标（匹配键、`set_communications_role`、`volume_percent`）与 Steam 策略。
- `volume_percent` 编辑器：`null`（不改音量）或整数 `0..100`，并在界面明示单位与 `null` 语义。
- 保存前做与 `JsonSceneRepository` 一致的校验（`schema_version`、必填字段、热键可解析且不冲突），保存采用同目录临时文件原子替换；不允许保存非法配置。

### 4.3 切换历史（History）
- 读取 `JsonlTransitionLogger` 写出的 `%LOCALAPPDATA%\scene-switch\logs\transitions.jsonl`，按时间倒序展示每条 `Transition` 的 `transition_id`、场景、`Outcome`、耗时、`Steps`、`Warnings`、`Errors`。
- 支持按结果（如 `RolledBackTimeout` / `CommittedWithWarnings`）与场景筛选；单行损坏的 JSONL 需被跳过并在界面提示，而不是让整页崩溃。

### 4.4 设置与托盘（Settings & Tray）
- 托盘图标与右键菜单：场景切换项（动态由配置生成）、打开主窗口、查看日志目录、退出。
- 全局热键配置与状态展示：复用 `SceneSwitch.Application.Hotkeys.HotkeyParser`，注册冲突以可读告警提示且不崩溃。
- 配置路径设置：展示/切换当前配置路径（显式路径优先，默认 `%LOCALAPPDATA%\scene-switch\scenes.json`）；开机自启开关写入 `HKCU\...\Run`（仅当前用户，可随时关闭）。
- 窗口外观：原生 WPF + 轻量 DWM 暗色标题栏 / Mica（`DwmSetWindowAttribute`），在系统不支持时优雅降级为普通暗色标题栏；进程级单实例共享 `Local\SceneSwitch.Tray` 互斥锁，已有实例运行时新实例直接退出并提示。

---

## 5. 可机检验收标准（AC-V2-1..AC-V2-6）

1. **AC-V2-1 默认路径收敛**：`SceneConfigPaths.DefaultDirectory` / `DefaultConfigPath` 分别为 `%LOCALAPPDATA%\scene-switch` 与 `%LOCALAPPDATA%\scene-switch\scenes.json`；`Resolve(null)` / `Resolve("")` / `Resolve("   ")` 返回 `DefaultConfigPath`；显式相对或绝对路径返回 `Path.GetFullPath(...)`；`--help` 输出包含默认配置路径说明。
2. **AC-V2-2 共享纯逻辑热键解析**：`HotkeyParser` 位于 `SceneSwitch.Application.Hotkeys` 且零 Win32 / WinForms 依赖；`SceneSwitch.Application.csproj` 仅引用 `Domain`；既有 `HotkeyParserTests` 全部通过且公开签名与行为不变。
3. **AC-V2-3 编排器零行为变更**：`TransitionOrchestrator.ApplyAsync` 拆分后，全部既有 107 项单测通过；`TransitionOutcome`、`ActionExecutionRecord`、`Warnings`、`Errors` 与日志/消息文本逐字一致；只读冒烟 `apply livingroom-game --config docs/examples/scenes.example.json --dry-run` 退出码为 `0`，`apply livingroom-game --mock --timeout` 退出码为 `1` 且结果为 `RolledBackTimeout`。
4. **AC-V2-4 `volume_percent` 激活与回滚**：`volume_percent: null` 不调用任何音量写入接口；非 `null` 时目标端点音量被设置为指定百分比并可被逆序回滚恢复；`IAudioEndpointVolume` 全部 COM 调用封装在 `Infrastructure/Audio` 内，假后端单测覆盖降级与回滚路径。
5. **AC-V2-5 Desktop 四页与单实例**：`SceneSwitch.Desktop` 可独立启动并呈现总览 / 场景配置 / 切换历史 / 设置与托盘四页；配置文件缺失时提供复制示例或采集当前快照的引导；与 `tray` 共享 `Local\SceneSwitch.Tray` 互斥锁，同一时刻只允许一个托盘常驻实例；`Desktop` 仅启用 `UseWindowsForms`，零第三方 NuGet 运行时依赖。
6. **AC-V2-6 显示会话级生效**：`SetDisplayConfig` 调用始终不传 `SDC_SAVE_TO_DATABASE`（`0x200`）；不写入、不修复 Windows 显示配置数据库；`dotnet format --verify-no-changes`、`dotnet build`（0 warnings / 0 errors）、`dotnet test` 三连全绿。

---

## 6. 路线图（Slice 2.1–2.5）与安全边界

| 切片 | 目标闭环 | 对应验收 |
|---|---|---|
| **Slice 2.1**（本切片） | 固化 V2 文档契约（`PRD-V2` / `ADR-0002`）；新增 `SceneConfigPaths` 收敛默认路径并接入 CLI 与 `PrintUsage()`；下沉 `HotkeyParser` 到 `Application.Hotkeys`；零行为变更拆分 `TransitionOrchestrator.ApplyAsync` | AC-V2-1 / AC-V2-2 / AC-V2-3（前半） |
| **Slice 2.2** | `Infrastructure/Audio` 激活 `volume_percent`（`IAudioEndpointVolume` ACL + 假后端单测 + 逆序回滚），保持 `null` 兼容 | AC-V2-4 |
| **Slice 2.3** | 建立 `SceneSwitch.Desktop`（WPF 工程、DWM 暗色标题栏 / Mica、四页导航骨架、配置仓库读写与单实例互斥） | AC-V2-5（骨架） |
| **Slice 2.4** | `Desktop` 四页功能完整（总览 / 场景配置 / 切换历史 / 设置与托盘）+ 托盘常驻与全局热键接管 + 配置文件缺失引导 + 可选 `HKCU\...\Run` 自启 | AC-V2-5 |
| **Slice 2.5** | 端到端真机验证、回归与收尾（`Desktop` + CLI 双入口冒烟、日志/历史校验、三连门禁与复盘） | AC-V2-1..AC-V2-6 全量 |

### 安全边界（全程适用）
- **显示**：`SDC_SAVE_TO_DATABASE` 保持关闭，切换仅会话级生效；严禁改动本机真实显示拓扑、DPI、默认音频、系统音量、注册表或启停 Steam 作为开发/测试副作用。
- **回滚**：PreConfirm Action 逆序回滚；`volume_percent` 与音频端点、显示拓扑共享同一回滚语义；回滚单步失败不中断其余步骤，最终返回 `RollbackPartialFailure` 并给出人工恢复指引。
- **依赖**：零第三方 NuGet 运行时依赖；`Desktop` 仅因 `NotifyIcon` 启用 `UseWindowsForms`；不新建 `SceneSwitch.Desktop` 以外的越界工程。
- **进程**：`Desktop` 与 `tray` 共享 `Local\SceneSwitch.Tray` 单实例互斥锁；开机自启仅写 `HKCU\...\Run` 且可关闭。
- **测试**：所有自动化测试只能经 Fake/内存后端驱动，不触真实 Win32/COM；真机冒烟只允许只读命令或 `--dry-run` / `--mock`，严禁启动阻塞式 `tray`。

---

## 7. V2.1 体验打磨与自定义脚本契约

> 本节记录 V2.1 打磨阶段已拍板的 Q1–Q5 决策，作为 Slice 2.6 及后续 Slice 2.8 的实现真源。

### Q1 Desktop 全中文化
- `SceneSwitch.Desktop` 面向用户的界面文案（标题、按钮、标签、提示、错误消息）全部使用简体中文；`SceneSwitch.Cli` 与托盘菜单同步中文化。
- JSON / JSONL 的机器字段名与枚举值（如 `schema_version`、`display_name`、`volume_percent`、`big_picture`、`Committing`、`CommittedWithWarnings`）保持英文稳定，不做本地化翻译，确保旧配置、旧日志与跨版本解析兼容。

### Q2 音频设置精简为两项
- Desktop 场景配置页的音频区只暴露两项用户可编辑设置：
  1. **声音设备**下拉：来源为当前与历史枚举到的音频输出端点，已离线/拔出的端点以保留项形式展示，避免用户打开配置时目标设备暂时不可见而丢失匹配。
  2. **目标音量**：取值 `null`（不改音量）或 `0..100` 整数，并在界面明确标注「仅在切换场景时设置一次，不锁定系统音量」；切换完成后系统音量滑块仍可自由调节。
- 后台默认保持 `set_communications_role` 同步（不新增 UI 开关），保持 V1/V2 既有默认行为不变。

### Q3 可选自定义脚本
- 每个场景可声明可选 `script` 对象：`{ "path": "...", "args": "...", "timeout_secs": 30 }`；`args` 可省略，`timeout_secs` 省略时默认 `30` 秒，显式指定时须为 `1..3600`，`path` 必须非空白。
- 自定义脚本由 `CustomScriptAction` 执行：`Id = "script"`，`Phase = PostConfirm`，`Order = 20`（排在 Steam `Order = 10` 之后）。
- 执行策略：
  - 支持 `.ps1`（优先 `pwsh.exe`，缺失时回退 `powershell.exe`，参数 `-NoProfile -ExecutionPolicy Bypass -File "<path>" [args]`）、`.bat` / `.cmd`（`cmd.exe /d /c ""<path>" [args]"`）、`.exe` 或其他扩展名（直接作为可执行文件名），工作目录为脚本所在目录。
  - 进程以无窗口方式启动（`CreateNoWindow = true`、`UseShellExecute = false`），重定向并并发排空 stdout/stderr；超时后终止整个进程树。
  - 向脚本注入环境变量 `SCENE_SWITCH_SCENE_ID`、`SCENE_SWITCH_SCENE_NAME`、`SCENE_SWITCH_TRANSITION_ID`。
- 失败语义：脚本缺失、启动失败、超时或非 0 退出码一律记为 `Degraded`（进入警告，不触发回滚，不阻断已确认的显示/音频/Steam 切换）；退出码 0 记为 `Succeeded`。
- `PreflightAsync` 始终返回 `Ok()`，脚本文件暂时移动或缺失绝不阻断切屏；`DiffAsync` 在未配置脚本时返回 `NoChange("no_script")`，配置时返回 `Changed` 计划项。
- 配置兼容：`script` 为可选字段，缺失时等价 `null`，`schema_version` 保持 `1`；保存时若场景未配置脚本则不输出 `script` 字段。

### Q4 定制多尺寸 `.ico` 图标
- 为 `SceneSwitch.Desktop` 与 `SceneSwitch.Cli` 提供统一定制的 `.ico` 图标（含 16/24/32/48/64/128/256 等多尺寸图像），覆盖可执行文件图标、主窗口标题栏、任务栏与系统托盘（`NotifyIcon`）四处，保持暗色主题下的清晰识别度。

### Q5 新增显示器从未用过的 `AvailableMonitors` 选择
- 场景配置页新增显示器时，改为从当前 `AvailableMonitors` 列表中选择一台显示器，并自动填充其真实参数（`edid_key`、`friendly_name`、`monitor_path`、分辨率、刷新率、坐标、旋转、DPI 等）。
- 现有显示器配置表格移除过窄的 `edid_key` 与 `monitor_path` 列，避免长路径撑破布局；匹配键改为在详情区以只读/可展开方式展示与编辑。

