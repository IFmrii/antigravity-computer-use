# Changelog

All notable changes to **Antigravity Computer Use** are documented in this file.

## [1.4.0] - 2026-12-26

### Added
- **原生 WPF 授权窗口智能贴靠与极简角标模式**：
  - 接入 Windows UI Automation（`UIAutomationClient` / `UIAutomationTypes`）自动探测 Antigravity 宿主窗口与真实聊天输入框（`Message input` / `surface-composer`），支持首次弹出快速锚定、宽度自适应（`370..860` DIP）、多行输入框高度跟踪、Win32 Owner 自然层级绑定及跨屏 DPI（`WM_DPICHANGED`）实时适配。
  - 当 Antigravity 宿主窗口最小化、隐藏或被 DWM Cloak 时，自动解绑 Owner 并无缝切换为 320 DIP 右下角无焦点置顶极简授权卡片（`CompactRequest`），强制披露程序核心能力标签（如 `[截屏/键鼠操作]`、`[读界面/查窗口]`）或授权期限后缀，防止不可信摘要隐藏高危动作；宿主恢复后自动切回完整贴靠模式并完整保留勾选与期限状态。
  - 极简模式下遇到未识别权限请求时，主按钮改为「查看原文」，点击仅展开完整原文卡片并重新触发新的 2 秒防误触锁定（`OriginalReviewLocked`），防止误双击直接授权。
  - 新增状态悬浮卡零碰撞避让引擎（`ComputePlacement` / `PlaceAvoidingStatus`），在多显示器、高 DPI（150% / 200%）及窄屏幕下自动避让或单调收缩安全带，绝不遮挡「撤销权限」按钮；无安全放置空间时立即安全拒绝关闭。
  - 扩充 `tests/ApprovalTests.cs` 极简模式、二次锁定、高 DPI 多行输入、负坐标副屏与状态卡避让测试套件（新增 `compact-program`、`compact-locked`、`compact-light` 离屏渲染场景）。
- **低 Token 辅助功能树过滤与只读文档压缩**：
  - `src/program-policy.mjs` 新增受限只读字符串/数组过滤白名单：`split(sep, limit)`（仅顶层、1–4 字符字面量 + `1..2000` 显式整数上限、最多 4 次）、`join(sep)`（仅顶层、0–4 字符字面量、最多 4 次）、`trim()`（无参）、`indexOf(needle[, pos])`（1–64 字符字面量 + 可选非负整数偏移），仍严格禁止正则、循环与回调嵌套。
  - `src/result.mjs` 新增 `compactAccessibilityText`，在调用 `getAccessibilityTree` 时自动将格式合规且超过 240 码点的只读 `Document`（`valueWritable=false`）正文安全截断至 160 码点（按 Unicode 码点切分，不破坏代理对，不影响 `Edit`/`Text` 控件），大幅降低长网页/文档场景的 Token 消耗。
  - 同步升级 `skills/antigravity-computer-use/SKILL.md` 与 `cua_get_api_reference` 默认 `summary`，补充树过滤示例、同阶段只读合并、低分辨率初看截图与异步 UI 复查规范。
- **任务结束本地清理闭环**：
  - `cua_reset` 延迟至上游会话关闭且 `cleanupRun` 完成删除本地运行时截图、图片缓存与临时工作目录后再返回，并附加 `CLEANUP_STATUS=ok` / `CLEANUP_STATUS=failed` 确认提示与 `local-state-cleaned` 诊断事件。
  - Skill 补充任务完成后的收尾清理规范，并严禁任务中途重置或通过 Shell 手动删除 `.state` / `.cache`。

### Changed
- **预览管道、服务端诊断与构建加固**：
  - `src/preview.mjs` 引入异步队列与 `drain` 背压控制（8 MiB 待处理图像上限）；`native/Preview.cs` 改为延迟创建预览控件并在切换/退出时及时释放图像与菜单句柄。
  - `src/server.mjs` 优化 MCP 帧缓冲切片减少不必要拷贝、限制缓存 API 参考体积上限（128 KiB）、新增 `panelMs` 状态卡耗时统计并在取消路径防重复累计；精简 `src/approval.mjs` 表单构建逻辑。
  - `scripts/Build.ps1` 增加防重解析点校验（`Assert-NoReparsePoint`）、`/optimize+` 编译优化、产物双向同步与逐文件 SHA-256 核验及默认自动清理 staging 目录（新增 `-KeepStaging`）；`scripts/Build-Approval.ps1` 将 `-Test` 输出隔离至 `.cache/approval-preview` 并同步更新 `docs/TEST-REPORT.md`。
  - `native/Registration.cs` 将 v1.2.0 / v1.3.0 原版 `SKILL.md` 哈希加入平滑原地升级白名单，支持从旧版本备份并无痛升级至 1.4.0。

## [1.3.0] - 2026-12-23

### Added
- **MCP 原生 Elicitation 授权与多通道控制**：
  - 支持 MCP `elicitation/create` 表单授权协议，新增 `AG_CUA_APPROVAL_MODE`（`wpf` / `auto` / `elicitation`）与 `AG_CUA_ELICIT_TIMEOUT_MS` 配置。
  - 新增白名单脱敏诊断日志 `.state/diagnostics.jsonl`（单条 ≤ 1024 B，总大小 256 KiB 硬上限自动轮转，轮转失败放弃追加，绝不记录代码正文或屏幕内容）。
  - 新增 `tests/elicitation.test.mjs` 12 阶段单元与端到端回归测试套件。
- **Windows NTFS 完整性级别检查与自修复**：
  - 新增 `scripts/PackageIntegrity.cs`，为 `node.exe`、`dsh-cua-windows.exe`、`cua-approval.exe`、`cua-preview.exe`、`cua-register.exe` 提供语言无关的完整性检测与仅限 Medium 的自动修复。
  - `Install.cmd`、`native/Registration.cs` 与 `scripts/Check-Environment.ps1` 集成 Low Integrity 检测（返回退出码 `12` 及免提权修复说明）。

### Fixed
- **修复部分客户端下无弹窗直接拒绝问题**：Windows 平台默认授权通道设为本机原生 `wpf` 弹窗，避免客户端在 `initialize` 声明 `capabilities.elicitation` 但不渲染交互界面时直接拒绝执行；`auto` 模式下仅对严格 JSON-RPC `-32601`（Method Not Found，无 `result` 且 `error.message` 为字符串）回退至本机 WPF，拒绝/取消/超时/畸形错误严格 fail-closed 绝不二次弹窗。
- **修复写入次数展示缺陷**：统一 `writes` 校验范围为 `0..22` 安全整数并正确展示潜在写入/输入次数，避免写入操作在授权表单中被误标为只读。
- **修复状态面板取消竞态**：修复 `ensureStatusPanel` 初始化等待期间请求被取消时的竞态与误轮转问题。
- **增强原生授权程序与预览异常可观测性**：`cua-approval.exe` 区分用户拒绝/超时（退出码 `1`）与内部异常（退出码 `2` 并仅向 `stderr` 输出 .NET 异常类名）；`src/preview.mjs` 增加 `preview-unavailable` 启动错误日志。

### Changed
- **Windows 原生 Helper 捕获与输入加固**：
  - `WindowCapture.cs`、`ProcessIntegrity.cs` 区分 Low Integrity 与提权/受保护窗口（`0x80070005`）截图拒绝并返回明确指引。
  - `Input.cs` 新增子句柄归属校验（`RequireRecipient`）与消息投递校验（`RequirePosted`）；同步加固 `ClipboardPaste.cs`、`NativeServer.cs`、`Applications.cs`、`DesktopExecutor.cs`、`SharedRuntime.cs`、`Win32.cs`、`Windows.cs`。
- 精简 `native/Approval.cs` / `native/Approval.xaml` 冗余预览控件，刷新 `docs/approval/` 示例图并更新 `tests/ApprovalTests.cs`、`tests/windows-desktop.mjs`。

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
