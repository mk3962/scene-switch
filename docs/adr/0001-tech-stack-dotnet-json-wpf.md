# ADR-0001：主语言、配置格式与 V2 桌面外壳选型

- **状态**：Accepted（2026-12-19）
- **决策人**：项目作者（结对教练辅助权衡）
- **关联文档**：[PRD.md](../PRD.md) · [SPIKE.md](../SPIKE.md)

## 背景

`scene-switch` 是仅面向 Windows 11 当前主机的双环境一键切换器，V1 需要：
- 直接读写显示拓扑与 Per-Monitor DPI（Windows CCD API）
- 读写默认播放与默认通信音频端点（Core Audio COM / `IPolicyConfig`）
- 提供 CLI 引擎、系统托盘常驻、`PendingConfirm` 置顶倒计时弹窗、全局键盘快捷键与结构化日志
- V2 叠加桌面图形配置面板

本机已就绪工具链（2026-12-19 实测）：`.NET SDK 10.0.302`（含 `Microsoft.WindowsDesktop.App 10.0.10` / `8.0.34`）、`Node v24.24.0` + `pnpm 11.21.0`、`Python 3.12.10`；Rust 与 MSVC Build Tools / Windows SDK 暂未安装。

## 决策

1. **主语言与 Windows API 接入**：选用 **C# / .NET 10**（P/Invoke + COM Interop）。
2. **配置文件格式**：选用 **JSON**（原生 `System.Text.Json`，顶层强制带 `schema_version`，配套 JSON Schema 校验/补全）。
3. **V2 桌面图形外壳**：选用 **.NET 原生桌面（方案 1，WPF 为默认首选，WinUI 3 / Avalonia 作备选）**，与核心引擎同进程、同语言直调。

## 备选方案对比

| 维度 | 选定方案（.NET 10 + JSON + WPF） | 备选 B（Rust + `windows-rs` + Tauri v2） | 备选 C（Node/TS + 外部桥接） |
|---|---|---|---|
| 本机安装成本 | 零安装（SDK + Desktop Runtime 就绪） | 需新装 `rustup` + MSVC + Windows SDK（数 GB） | 零安装 |
| Win32 CCD / COM 适配 | 一等公民，无外部进程胶水层 | 原生强类型，但 `unsafe`/COM 指针心智负担高 | 需额外桥接 C#/PowerShell，链路变长 |
| 托盘/弹窗/热键 | WinForms/WPF 原生支持 | 需额外 crate 或裸 Win32 消息循环 | 同样依赖原生壳 |
| 学习曲线与开发效率 | `interface` + DI 清晰、秒级编译 | 编译慢、入门陡 | 编排快但底层防腐层复杂 |

配置格式备选：
- **TOML**：人类可读且支持注释，但需引入第三方解析库。
- **YAML**：分层清晰支持注释，但缩进敏感且存在隐式类型转换陷阱。
- **JSON**（选定）：零依赖、所有语言原生支持、易于用 JSON Schema 约束 `schema_version`。

## 后果与权衡

- **正面收益**：
  - 零工具链安装即刻进入 Stage 3 / 4；
  - 托盘、倒计时弹窗与 V2 面板可直接复用同一核心类库，零 IPC/序列化成本；
  - 在 [SPIKE.md](../SPIKE.md) 中已用 `net10.0-windows` 实测跑通 CCD 显示/DPI 与 Core Audio COM 只读枚举。
- **已知代价**：
  - 项目强绑定 Windows（符合本项目纯 Win11 定位）；
  - 发布产物需依赖本机 `.NET 10` 运行时（或自包含发布体积偏大）；
  - JSON 原生不支持注释，需通过字段命名清晰度、文档与可选 JSON Schema 弥补。
  - Windows 未公开接口（CCD DPI `-3`/`-4`、`IPolicyConfig`）须严格封装在 Infrastructure 防腐层（ACL）内。
- **重新评估条件**：若未来有跨平台或极小单文件原生分发诉求，再考虑通过独立 CLI/JSON 协议挂载其他前端或迁移核心层。
