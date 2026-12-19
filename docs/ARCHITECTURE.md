# 架构与上游证据

上游标签 `dsh-v0.3.0-rc.3` 的提交为 `181d6850adc0aee018af2e4d66def7f42f23e3be`。官方 HTTPS 下载使用完整提交路径，源码 tar.gz 的 SHA256 为 `c9dfe779417290630454f59700bd42d96e7f72c08388cd0874b53c68ddf1d135`。已阅读 LICENSE、AGENTS、SAFETY、README、工作区锁文件、CLI 构建及原生工程配置。源码副本见 `vendor/upstream` 和 `native/upstream`。

| 环节 | 固定提交的实现 |
| --- | --- |
| Profile 组成 | `cua-mcp/cordis.patch.yml` 挂载会话、附件、权限、子进程、工作目录、沙箱、本机提供方。空 preset 加 llm hub 用于构造 Agent，没有安装模型适配器。 |
| 注册和调用 | `cua/src/tool-registration.ts` 按 Agent 注册 CUA 的私有绑定与持久 PTC 程序工具。`cua-mcp/src/server.ts` 通过 MCP SDK 动态列出真实 DSH 工具定义，然后进入维护活动与工具注册表。 |
| 会话和句柄 | 每个 stdio 连接创建一个 Agent。`cua/src/bridge.ts` 把应用与窗口方法映射到内部请求。`application-access.ts` 检查 Agent 授权和原生句柄。窗口对象和最新快照由会话持有，过期后需重新观察。 |
| 进程沙箱 | `cua/src/tool-registration.ts` 使用 Node PTC 持久执行，禁用脚本持久化。上游 Windows `sandbox-local` 使用受限令牌，标记为部分隔离。本项目再以解析器收敛可调用语法，并固定 `read-only`。 |
| 原生 Windows | `native-runtime.ts` 启动连接器并连接受限命名管道。`SharedRuntime.cs` 校验同用户、服务身份和可执行文件摘要。`NativeServer.cs` 消费逐行 JSON 请求、控制帧、取消和清理。 |
| UIA 和输入 | `DesktopExecutor.cs`、`Accessibility.cs`、`PatternActions.cs` 实施 UI Automation 模式。`Input.cs` 按场景选择窗口消息或系统输入。原生启动清单位于 `entry/app.manifest`。坐标通过 `cua/src/coordinates.ts` 和原生窗口信息映射。 |
| 截图 | `WindowCapture.cs` 捕获指定窗口。`cua/src/index.ts` 计算与识别坐标一致的请求图像。`cua-mcp/src/projection.ts` 读同一压缩版本，输出 inline Base64 `image`，代理保留 MIME 和字节。 |
| 授权 | `cua-mcp/src/consent.ts` 默认发出 MCP elicitation。本项目对上游提供能力声明，将结论绑定到本地对话框，仅映射临时授权。代理拒绝不认识的选项。 |
| 取消 | `cua-mcp/src/server.ts` 将请求取消传到维护活动和 native held-input cleanup。重置释放程序环境，连接 EOF 释放 Agent、原生连接和会话授权。 |
| 动画与投屏 | `cua-animations` 订阅 `cua/operation-submit`、`cua/operation-prepare` 等宿主事件。`app-cast` 使用自己的帧采集、转发和接收。原版 MCP 不挂载动画或投屏 UI。本项目以独立 WinForms 窗口展示已返回的截图和请求坐标，未连接实时投屏。 |

Google 记录了 MCP stdio、`enabledTools`、`timeoutSeconds`、Skill 按需加载和原生插件配置。软件检测到 Antigravity App 2.41.3.0、Antigravity CLI 1.5.9 和 Windows 10.0.26100 x64。App 与 CLI 的版本各自记录。 [MCP 配置](https://antigravity.google/docs/mcp/) [插件格式](https://antigravity.google/docs/build-plugins/) [Skill 发现](https://antigravity.google/docs/skills/)

## macOS

上游 Swift 原生提供方及 app-cast 同伴组件保留。在具有 Xcode 和 Swift 6、Node.js、npm 和 Python 3 的 Mac 上执行 `sh scripts/Build-macOS.sh`。脚本只在项目缓存中准备 LibreOffice Kit 0.2.5，调用上游 build_app.py 构建开发版并使用默认本地签名。移植的确认对话框是 Windows 实现，macOS 会拒绝程序访问。macOS 构建和 GUI 均待验证。

## 连接与原生协议

客户端以换行分隔的 JSON-RPC 2.0 发送 initialize 和 initialized。代理在上游连接声明表单 elicitation，截获询问并交给本地窗口。上游 list 的三项工具经白名单返回。每个上游进程使用一个独立工作区，使用 App 和 Window 对象时先取得当前 Agent 所持的不透明访问句柄。重置清理执行变量、坐标预览和上游授权。

Windows 入口在 cua-windows/src/native-runtime.ts，按 SHA256、instanceId 和超时参数启动 --serve 连接器。首个 ready 帧要求协议 1 和对应 runtimeKey。native-transport.ts 连接私有命名管道，SharedRuntime.cs 维护 lease。NativeServer.cs 分离 STA、MTA、输入和观察线程。请求、取消和响应的数据结构可从 native/upstream/windows/protocol.schema.json 及 cua/src/native-client.ts 核对。这里没有本地 HTTP 服务。macOS 的 Swift 提供方独立于 Windows 连接器。

预览仅在启用 AG_CUA_PREVIEW 后接收已返回的单张截图。src/preview.mjs 只解析同名变量的顶层直接调用和字面量坐标。若有多个截图、复杂表达式或元素动作，无法可靠匹配就省略标记。轨迹表示请求位置，无法确认操作效果或用户真实鼠标位置。WebP 使用运行时已有的 sharp 转为 PNG，图片通过 stdin 交给 Preview.cs。


## 1.2.0 授权窗口与上游生命周期

- src/approval.mjs 通过 UTF-8 标准输入发送 program-v2 或 application-v2。程序窗口仅对退出码 10 放行。应用窗口首次可返回 12、13 或 10，分别对应一次、15 分钟和会话。11 意味着紧急停止。其他结果均拒绝。旧客户端仍可发送 program 或 application。
- 首次确认应用时，代理启动同一可执行文件的 active 模式，等待 ready 后才向上游返回会话许可。管道后续消息仅包含授权类型和剩余秒数。状态卡关闭或失联会触发撤销。定时器由 Node 代理独立维护，另有状态卡倒计时。
- src/server.mjs 终止旧进程后重放 initialize 与 initialized，屏蔽第二次握手的响应。切换期间最多缓存 48 帧，不重放已派发的操作。旧会话的变量、权限、预览和工作区均不继承。进程关闭失败时停止连接。
