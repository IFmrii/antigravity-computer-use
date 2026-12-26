# 修改清单

## 1.4.0

- **原生 WPF 授权窗口智能贴靠与极简角标模式**：在 `native/Approval.cs` / `native/Approval.xaml` 中接入 Windows UI Automation 定位 Antigravity 宿主真实输入框并动态适配宽度、多行高度与跨屏 DPI，通过 Win32 Owner 绑定自然跟随宿主窗口；宿主最小化或不可见时无缝切换为右下角 320 DIP 极简授权卡片（`CompactRequest`），强制披露程序能力标签或授权期限，对未识别权限点击「查看原文」后重新触发 2 秒二次锁定；内置状态悬浮卡零碰撞避让引擎，确保多屏高 DPI 下绝不遮挡「撤销权限」按钮。
- **低 Token 辅助功能树过滤与只读文档压缩**：`src/program-policy.mjs` 放行严格受限的 `split(sep, limit)`、`join(sep)`、`trim()`、`indexOf(needle[, pos])` 只读过滤方法；`src/result.mjs` 新增 `compactAccessibilityText` 自动压缩超长只读 `Document` 节点值（保留完整结构与 Unicode 代理对安全）；同步升级 `skills/antigravity-computer-use/SKILL.md` 与 `cua_get_api_reference` 默认 `summary` 的高效操作指引。
- **任务收尾清理闭环与状态确认**：`src/server.mjs` 将 `cua_reset` 响应延后至 `cleanupRun` 清理本地运行时截图与缓存完成后返回，输出 `CLEANUP_STATUS=ok|failed` 及 `local-state-cleaned` 诊断日志；Skill 明确任务结束后统一调用 `cua_reset` 清理并禁止手动删 `.state` / `.cache`。
- **预览背压、性能与构建加固**：`src/preview.mjs` 与 `native/Preview.cs` 增加 8 MiB 队列背压、延迟 UI 创建与严格资源释放；`src/server.mjs` 优化帧切片、新增 `panelMs` 耗时与参考缓存上限；`scripts/Build.ps1` 增加防重解析点检查、`/optimize+` 与 `native/win-x64` 双路径 SHA-256 同步校验；`scripts/Build-Approval.ps1` 隔离测试输出目录；`native/Registration.cs` 支持从 1.2.0 / 1.3.0 原版 Skill 平滑备份升级；扩充 `tests/ApprovalTests.cs` 与 `tests/policy.test.mjs`。

## 1.3.0

- **授权通道选择与原生 MCP Elicitation 支持**：新增 MCP 原生 `elicitation/create` 表单授权协议及 `AG_CUA_APPROVAL_MODE`（`wpf` / `auto` / `elicitation`）控制；Windows 默认启用稳定的原生 WPF 弹窗，避免客户端上报 `capabilities.elicitation` 却未展示表单导致的无弹窗拒绝。`auto` 模式下仅在严格 JSON-RPC `-32601` 错误且无 `result` 时自动回退至本机 WPF，用户拒绝、取消、超时或畸形响应均严格 fail-closed，绝不二次弹窗。
- **授权表单安全性、状态卡与诊断日志加固**：修复数字类型 `writes`（`0..22` 安全整数）在授权表单中的校验与展示，防止写入操作被误标为只读；修复悬浮状态卡初始化期间取消请求的竞态；新增白名单脱敏诊断日志 `.state/diagnostics.jsonl`（单条 ≤ 1024 字节、256 KiB 自动轮转、绝不记录代码正文或屏幕内容）；原生 `cua-approval.exe` 区分用户拒绝/超时（退出码 `1`）与内部异常（退出码 `2` 并仅输出 .NET 异常类名）。
- **WPF 弹窗精简与截图刷新**：精简 `Approval.cs` / `Approval.xaml` 冗余控件，更新 `ApprovalTests.cs` 与 `docs/approval/` 示例图，新增完整 12 阶段 `tests/elicitation.test.mjs` 回归测试。
- **Windows 低完整性检测与 Medium 完整性自修复**：新增 `scripts/PackageIntegrity.cs`，联动 `Registration.cs`、`Install.cmd`、`Check-Environment.ps1`，在安装与环境检查时对 5 个核心可执行文件执行语言无关的 NTFS 完整性级别检查与仅限 Medium 的免提权修复（Low Integrity 下返回退出码 `12` 与指引）。
- **Windows 原生 Helper 捕获、输入与剪贴板加固**：增强 `WindowCapture.cs` 与 `ProcessIntegrity.cs` 对 Low Integrity 与提权/受保护窗口（`0x80070005`）拒绝的精确报错；`Input.cs` 新增目标子句柄归属校验（`RequireRecipient`）与投递结果检查（`RequirePosted`）；加固 `ClipboardPaste.cs`、`NativeServer.cs`、`Applications.cs`、`DesktopExecutor.cs`、`SharedRuntime.cs`、`Win32.cs`、`Windows.cs` 及 `src/preview.mjs` 异常诊断。

## 1.2.0

- 原地升级时检查 Skill 的安装来源和 1.1.0 文件哈希，备份后替换。其他来源或本地改写的文件继续保留。

- 参照用户的 HTML 设计重做 WPF 授权窗口，加入主题、权限清单、期限选择、折叠详情、拒绝反馈、授权状态卡和撤销。没有引入浏览器或新依赖。
- 保留逐次程序确认。首次应用或键鼠授权限定整组权限的时效。到期、撤销、重置会更换上游进程，旧窗口变量同时失效。
- 添加窗口渲染、交互状态、时效、进程通信和重置后工具发现测试。更新 Skill、安装包和使用说明。上游 DSH、Windows Helper 与 macOS 源码不变。

## 1.1.0

- Windows 确认程序改用 WPF。内嵌 Approval.xaml 和每显示器 DPI 清单。模型文本、代码和应用名均作为纯文本展示，只有本地内嵌资源能作为界面标记解析。
- 新版服务通过子进程标准输入传送独立的代码、说明、方法和授权字段。1.0.x 的程序请求仍可展示。确认窗口不依赖网页、CDN、在线字体或额外的 UI 运行时。
- 保留授权退出码、两秒保护、55 秒自动拒绝和 65 秒父进程兜底。计时采用单调时钟，并在同意时再次检查是否过期。
- 包含 1.0.1 的安装修复。兼容空白配置，使用 Windows 注册器及命名互斥量，配置变更先备份。服务按官方配置预加载三个工具。

## 基础移植

- 上游 CUA 运行时复用 npm 官方版本 `0.3.0-rc.3`。当前 Windows 安装的六个 CUA 相关 npm 包所附 `src` 与指定提交中的同路径文件逐项比较 SHA256，零差异。macOS npm 包在 Windows 条件安装中缺省。Windows 平台由本项目重建的 Helper 覆盖 npm 自带 Helper。
- 本项目的 `src/server.mjs` 增加 stdio 代理、进程生命周期、受限程序、独立本地确认、应用授权转接、只读启动配置、图像和输出限额及紧急停止。
- `SharedJob.cs` 保留当前用户保护 DACL 并使用当前完整性标签，移除在普通用户测试中导致 Win32 1314 的显式 SACL。在系统拒绝打开 Host 或复制句柄时，继续使用上游连接器已持有的 Job 租约，保留 kill-on-close。其他系统错误仍中止。
- `SharedRuntime.cs` 调用可选的 Host 句柄复制，保留通过 stdin、私有管道和 Job 释放资源。
- `ApplicationAuthorization.cs` 与 `DesktopExecutor.cs` 在选择 Windows 应用时拒绝若干明确的终端、脚本宿主和密码管理器身份。
- `NativeExceptionLog.cs` 将记录原生 first-chance 异常改为显式诊断开关，发布代理不继承该开关。
- 新增 Antigravity Skill、原生插件清单、Windows 安装和卸载脚本、环境及 MCP 检查、离线 ZIP 构建和真实窗口测试。
- 新增 Approval.cs、Preview.cs 和 src/preview.mjs。每个程序由独立窗口确认，默认拒绝。托盘支持停止本连接。可选预览仅接收返回的图片和部分直接坐标调用。对话框、预览和 Antigravity 本身列入原生限制名单。
- 修改上游专用测试窗体 desktop-tests/Program.cs，增加可选前台显示和自身绘制输出，验证窗口权限以外的图像传输。六个原生文件的逐行差异见 [Windows 补丁](windows-native.patch)。
- 固定 Node.js 24.24.0、Acorn 8.15.0 及官方 npm 依赖锁。不装载 DSH 交互式主界面。运行包排除 LibreOffice Windows 本地库、Sherpa Windows 推理库、实验检查器的 DevTools 静态资源、部分映射和调试符号。锁文件仍描述完整安装集，用于复现构建。
- Windows PowerShell 默认策略曾拒绝执行旧安装脚本，已改为 CMD 调用包内 Node.js。未更改系统执行策略。原项目内置的桌面投屏和虚拟指针服务不随 MCP 启动。

官方项目固定提交及相关改动可在 [GitHub 发布页](https://github.com/deepseek-ai/deepseek-harness/releases/tag/dsh-v0.3.0-rc.3) 核对。
