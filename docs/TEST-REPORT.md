# Windows 实测与验收

## 1.2.0 模板适配

2026 年 12 月 19 日在 Windows x64 上复核了最终 ZIP。插件严格校验、隔离安装与卸载、旧版 Skill 迁移与备份、个人修改保护、真实 DSH 能力查询、取消、重置后重新发现工具、急停与恢复均通过。策略测试 6 项通过。Windows 提供方仍报告文件沙箱只有部分强制保障。

Antigravity CLI 1.5.9 在空白测试配置下生成了三个工具定义。ACP 创建对话返回 Authentication required，完整发布验收脚本因此以失败退出。未复用登录凭据。tests/installed.ps1 另行只读核验本机桌面版的注册路径、已安装 Skill 哈希和三个工具定义，见 installed-1.2.0.jsonl。这项检查不代表已通过模型调用。

本机安装器首次向全局备份目录暂存新版 Skill 时遭到拒绝。已验证安装来源与 1.1.0 哈希，使用 Windows 文件操作备份并原子替换该 Skill，随后复核了新旧文件，MCP 配置哈希保持不变。此结果与独立目录中的自动迁移测试分开记录。

发布验证使用 tests/release.ps1，依次检查原生文件、Antigravity 插件严格验证、隔离安装与卸载、MCP 取消及会话重建、原版能力发现、急停和真实 CLI 的 ACP 工具发现。最终日志随源码包提供，见 release-1.2.0.jsonl。

同一份 WPF 源码离屏渲染 12 个场景，涵盖深浅主题、代码、详情、系统输入、授权时效、状态卡、拒绝反馈、长文本和旧协议。逻辑宽度 370 至 560，渲染倍率 1 和 1.5。检查了按钮边界、代码一致性、取消勾选后的禁用、三种时效、Esc 间隔及超时边界。见 approval/results.txt 和 approval 目录的预览。

本机运行 tests/status.mjs，真实状态卡通过管道报告就绪，在短倒计时后触发撤销回调。策略测试见 policy-results.txt。真实 MCP 取消后执行 cua_reset，在同一条 stdio 连接重新列出三个工具。首次应用授权、15 分钟完整等待、人工撤销和 Gemini 端到端桌面操作尚未联合验收。没有替用户点击允许。

人工复核时请在无敏感内容的测试应用上发起请求。先取消一个必要项并确认按钮禁用，再拒绝此次请求。新请求选「仅本次」，检查完成后状态卡消失且旧变量失效。下一轮选 15 分钟，验证新增权限不会重置计时。聚焦状态卡按三次 Esc，检查下一轮需重新授权。最后测试会话范围和重置。

## 1.1.0 授权界面

tests/ApprovalTests.cs 和正式窗口共用 Approval.cs 与嵌入的 XAML。已离屏渲染九组场景，检查单次操作、调用详情、旧版请求、应用权限、键鼠权限、原文切换、长代码及长应用名。逻辑尺寸包括 510 × 470、700 × 526、700 × 568、820 × 650，渲染倍率为 1 和 1.5。历史测试记录见 1.1.0 源码包。这里的倍率测试未覆盖实际跨显示器移动。

检查了代码文本一致性、两秒锁定和 55 秒到期的边界值、默认拒绝、停止分支、未知原文保留以及双向文本控制符拒绝。真实 MCP 调用用 inspect(1) 触发等待并取消，见 approval-smoke.jsonl。测试没有代替用户点击允许，也没有等待完整 55 秒。

重新生成预览时，在源码目录运行 scripts/Build-Approval.ps1 -Test，然后从独立临时目录运行构建出的 .cache/approval-preview/approval-tests.exe。只构建确认程序可运行 scripts/Build-Approval.ps1。

## 早期版本与桌面能力基线

测试主机为 Windows 10.0.26100 x64，Antigravity App 2.41.3.0，Antigravity CLI 1.5.9。通过 CLI 的 ACP 会话和生成的工具 Schema 验证发现能力。未调用在线模型，未修改个人 Antigravity 注册配置。

## 集成测试

| 项目 | 实测结论 | 证据 |
| --- | --- | --- |
| 原生 profile | dsh --profile cua-mcp 能握手、列出三个工具并返回 API 参考。首次实际原生调用遇到 Job 权限错误 Win32 1314，调整后又遇到 5。重新编译后 getCapabilities 成功 | helper-results.jsonl、windows-native.patch |
| Antigravity | 原版与适配版分别在独立配置中建立 ACP 会话，均生成 cua_get_api_reference、cua_reset、cua_run_code 的 JSON 定义。未验证桌面 App 内实际模型选择和调用 | antigravity-acp-results.jsonl |
| 安装 | 工作区安装两次、卸载、重装、重复卸载、备份一致性与冲突保护通过。个人全局注册未执行 | install-results.jsonl |
| 程序策略和停止 | 4 组单测通过。审批中取消成功。紧急停止、拒绝重连、恢复、会话数据清理均通过 | policy-results.txt、cancel-results.jsonl、stop-results.jsonl |
| 专用 GUI | 19 项中 14 项通过，20 次封装的程序调用，另有测试客户端直接发出的取消请求。验证应用枚举与拒绝、持久对象、中文写入回读、点击和拖动、后台双击及右键请求、移动、后台组合键、超时、重置及输入释放 | windows-desktop-results.jsonl |
| GUI 失败 | Windows 窗口捕获返回 PERMISSION_DENIED，激活返回 FOREGROUND_DENIED，滚动、系统级组合键、系统指针序列返回 FOREGROUND_REQUIRED。能力声明不保证具体窗口可用 | windows-desktop-results.jsonl |
| 系统记事本 | 启动器退出码为 0，进程列表没有运行中的记事本，未能定位唯一测试窗口。未写入任何记事本文档 | notepad-results.jsonl |
| 图像与预览 | 专用 WinForms 自绘画面经过真实附件存储和上游 MCP 投影，适配器再经 JSON 序列化后解码字节相同。预览程序接受图片、像素坐标、千分比坐标和清空指令后正常退出。未验证真实桌面截图传至 Gemini，未人工核对预览画面 | image-projection-results.jsonl |

桌面测试由独立客户端直连官方 profile 和本项目 Helper。客户端仅对专用测试程序及测试所需的输入授权做自动决定。正式代理每个程序都需要人工批准。完整人工准许路径尚待验收。点击和拖动阶段实际收到两次左键按下和释放，右键也已配对。双击以 dispatch 和事件回读验证，测试按钮的业务点击计数为零。刻意按下 W 后发生超时、重置、断开，最终记录 W:down 和 W:up，按钮状态 None。该证据仅覆盖此窗体观察到的输入。

## 性能

以下为同机各启动一次进程、握手并列出工具、读取参考六次的抽样。内存为读取后的主进程工作集之和，适配版计入代理和 DSH 子进程。此时尚未创建原生操作环境。缓存、系统负载与文件扫描会影响冷启动。原始记录见 benchmark-results.jsonl。

| 指标 | 原版 | 适配版 |
| --- | ---: | ---: |
| 初始化至列出工具 | 1784 ms | 2077 ms |
| 主进程工作集 | 121 MiB | 162 MiB |
| 工具定义 JSON | 5731 B | 2055 B |
| 首次参考请求 | 4.72 ms | 4.85 ms |
| 后五次参考中位数 | 1.08 ms | 0.45 ms |
| 参考正文 | 16632 B | 17942 B |
| 外部参考请求 | 6 | 6 |

代理保留首次结果，后五次直接读取缓存。每次显式请求仍返回完整正文。Skill 要求只加载一次。系统输入说明和本地限制增加了首次参考长度。代理对启动和内存有额外成本。未测量真实模型 token 账单。

独立图像测试的输入为 6454 B PNG。2048 与 1440 长边设置均未触发缩小，输出各 6454 B。320 设置得到 3014 B WebP。真实窗口截图大小没有可用数据。未验证多显示器、不同 DPI 间迁移、macOS、Windows ARM64 和系统强杀后的全部设备状态。

## 复现及人工验收

1. 从源码运行 Build.ps1 和 Build-Fixture.ps1。用包内 node.exe 执行 tests/policy.test.mjs、tests/smoke.mjs --cancel、tests/stop.mjs、tests/image-projection.mjs 与 tests/windows-desktop.mjs。测试会打开项目自有窗口，请留出空闲桌面。桌面测试任何一项失败都会返回非零退出码。
2. 用 PowerShell 运行 tests/install.ps1 -Release 加解压路径。使用包内 node.exe 执行 tests/antigravity-acp.mjs 加 agy.exe 绝对路径，以及 tests/benchmark.mjs。tests/notepad.mjs 需要解压路径作为参数，若已有记事本进程会停止。
3. 在空白工作区安装，开启新对话，先拒绝一次程序或应用授权，确认没有副作用。随后让所选模型查找记事本，在专用空白文档中输入「移植验收 文本 Ω」并回读。仅核准已确认的测试文档。
4. 检查辅助功能树，要求截取一次单窗口图像并描述文本位置。核对工具结果中的图片、模型回答及第二轮对象复用。将窗口移到不同缩放的显示器后重新获取几何和截图。验证滚动、双击、拖动及组合键的实际结果。
5. 依次测试取消、重置、托盘停止、Stop.cmd 与 Resume.cmd。核对无键位或按钮持续按下。卸载并刷新服务，确认其他插件与原配置仍然可用。
