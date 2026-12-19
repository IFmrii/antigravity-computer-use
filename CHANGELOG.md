# Changelog

All notable changes to **Antigravity Computer Use** are documented in this file.

## [1.2.0] - 2026-12-19

### Added
- **新版原生 WPF 授权弹窗与状态悬浮卡**：
  - 全新深色 / 浅色双主题切换与精致入场/退场动效、错峰显现与呼吸脉冲指示灯。
  - 代码预览区升级为带语法高亮的 `RichTextBox`，辅助快速核对模型实际执行脚本。
  - 新增可折叠「风险提示」面板与「查看详细信息」面板，展示调用方法、近期授权记录、Skill 路径与运行工作区。
  - 首次应用或系统键鼠授权新增统一时效选择（**仅本次** / **15 分钟** / **当前会话**）；新增勾选式必要权限核对清单（取消任一项自动禁用「允许」）。
  - 新增可拖动「已授权」悬浮状态卡，支持倒计时显示、点击「撤销权限」或聚焦状态下 1.5 秒内连按 3 次 `Esc` 立即撤销。
  - 支持通过环境变量 `AG_CUA_PANEL_IDLE_MS`（默认 `1500` ms）控制悬浮状态卡在空闲时自动收起，下次调用时自动唤出。
- **极简低 Token 技能与分段 API 参考**：
  - 精简 `skills/antigravity-computer-use/SKILL.md` 至 32 行（约 2.1 KB），大幅降低会话加载 Token 占用。
  - `cua_get_api_reference` 默认返回轻量 `summary`，支持按需传 `section` 参数查询 `discovery`、`accessibility`、`screenshot`、`input`、`policy` 或 `full`。
  - 新增 `approval-timing` 与 `program-timing` 结构化耗时日志（仅输出至 stderr，不含敏感参数或截图）。
- **Windows 原生 Helper 诊断与稳定性增强**：
  - `DesktopWindows.cs` 与 `DesktopSession.cs` 新增窗口枚举诊断统计（`diagnostics`）与 Job UI 限制查询，优化 `APP_IDENTITY_UNAVAILABLE` 容错与内部审批/预览窗口排除逻辑。
  - 代理层与 AST 策略新增原型污染键拦截（`__proto__`、`constructor`、`prototype`）及诊断字段白名单。
- **平滑原地升级**：安装器自动核验 1.1.0 原版 Skill 哈希并先备份后升级，保护用户自定义修改与其他来源配置。

### Changed
- 到期、撤销或执行 `cua_reset` 时自动销毁旧 DSH 上游进程并无感重建新会话，确保旧句柄与变量彻底失效。
- 扩充策略单元测试、WPF 离屏多场景渲染测试与状态卡管道测试。

## [1.1.0] - 2026-12-18

### Added
- Windows 授权确认程序全面迁移至原生 WPF + 内嵌 XAML 与每显示器 DPI 清单，移除网页/CDN 依赖。
- 通过子进程 stdin 结构化传递代码、说明、方法与授权字段，所有外部内容均按纯文本渲染。
- 保留 2 秒防误触锁定、55 秒自动拒绝、65 秒父进程兜底与单调时钟校验。
- 引入原生 `cua-register.exe` 注册器与命名互斥量，支持空白配置兼容与配置前原样备份。

## [1.0.0] - 2026-12-18

### Added
- 基于 DeepSeek Harness `dsh-v0.3.0-rc.3` 完成 Windows x64 本地 MCP 代理与 Antigravity Skill 初始移植。
- 实现 AST 语法子集校验、敏感程序黑名单、固定 `read-only` 沙箱、图像/文本限额、急停与托盘控制。
- 适配普通用户环境下的 Windows Job DACL 权限，提供离线自包含 ZIP 构建脚本与原生插件清单。
