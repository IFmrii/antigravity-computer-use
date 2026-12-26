# Antigravity Computer Use

> **专为 Google Antigravity 打造的本地 Windows 桌面控制 MCP 插件与 Skill**——基于 DeepSeek Harness (`dsh-v0.3.0-rc.3`) 深度移植与安全加固，开箱即用、零云端依赖、原生 WPF 审批弹窗全程护航。

![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D6?logo=windows)
![Version](https://img.shields.io/badge/Version-1.4.0-2EA043)
![Protocol](https://img.shields.io/badge/Protocol-MCP%20stdio%20%2B%20Antigravity%20Skill-6F42C1)
![Upstream](https://img.shields.io/badge/Upstream-DeepSeek%20Harness%20v0.3.0--rc.3-0969DA)
![License](https://img.shields.io/badge/License-MIT-blue)

---

## ✨ 项目简介

**Antigravity Computer Use** 将 DeepSeek Harness 强大的本地桌面自动化能力（Windows UI Automation、窗口捕获、控件调用与键鼠模拟）移植封装为标准的 **Antigravity Skill + MCP (stdio) 插件**。

- **完全本地运行，免账号零密钥**：发行包内已捆绑官方校验的 Node.js 24.24.0、锁定版 DSH CLI、重新编译的 Windows Native Helper 及独立的原生 WPF 审批/状态浮窗程序；**无需安装或启动 DeepSeek Harness 客户端，无需登录 DeepSeek 账号，无需填写任何 DeepSeek API Key**。
- **人机共治的双通道安全审批**：每一段模型请求执行的脚本都会经过 AST 语法白名单校验；Windows 默认采用独立原生 WPF 审批弹窗（亦支持通过 `AG_CUA_APPROVAL_MODE` 按需切换 `auto` / MCP 原生 `elicitation` 表单），清晰展示模型自述、调用详情、必要权限勾选清单、风险提示与授权时效。
- **极致低 Token 消耗设计**：内建高效版 `SKILL.md`，支持在 `cua_run_code` 内用安全受限的 `split`/`join`/`trim`/`indexOf` 过滤辅助功能树，并自动压缩超长只读 `Document` 节点正文；改造 `cua_get_api_reference` 按需分段查询，优先引导模型使用后台 UI Automation，任务结束后通过 `cua_reset` 同步清理本地运行时截图与缓存。
- **低完整性自修复与脱敏可观测性**：安装与自检内置与系统语言无关的 NTFS 完整性级别检查与仅限 Medium 的免提权修复；服务端新增白名单脱敏诊断日志 `.state/diagnostics.jsonl` 与原生程序异常退出码区分，方便排查问题且不泄露代码或屏幕内容。
- **随时可中断、可撤销、可急停**：支持 2 秒防误触锁定、55 秒自动拒绝、15 分钟限时或单次授权、空闲自动收起的权限状态浮窗、连按三次 `Esc` 撤销权限、一键「紧急停止」与系统托盘中止连接。

---

## 🖥️ 原生 Windows 授权界面一览

1.4.0 采用完全独立的原生 WPF 窗口（无浏览器内核、无在线字体/CDN 依赖），**支持自动贴靠 Antigravity 真实输入框与自适应宽度/多屏 DPI，宿主最小化时自动切换右下角极简授权卡片并智能避让状态悬浮卡**；同时保留深色/浅色主题一键切换、可折叠风险提示与调用详情、权限时效选择以及自动隐藏的悬浮状态卡：

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/approval/program.png" alt="单次代码审批（深色主题）" width="380" /><br />
      <b>单次代码审批（深色主题 · 权限清单）</b>
    </td>
    <td align="center" width="50%">
      <img src="docs/approval/application.png" alt="应用访问授权（深色主题）" width="380" /><br />
      <b>应用访问授权（深色主题 · 时效选择）</b>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/approval/light.png" alt="应用访问授权（浅色主题）" width="380" /><br />
      <b>浅色主题一键切换</b>
    </td>
    <td align="center" width="50%">
      <img src="docs/approval/details.png" alt="调用详情展开态" width="380" /><br />
      <b>可展开调用详情与风险核对</b>
    </td>
  </tr>
</table>

<p align="center">
  <img src="docs/approval/active.png" alt="已授权悬浮状态卡" width="420" /><br />
  <b>已授权悬浮状态卡（带倒计时、空闲自动收起、点击撤销或聚焦连按三次 Esc 立即撤销）</b>
</p>

更多界面状态预览：[极简角标授权](docs/approval/compact-program.png) · [极简浅色模式](docs/approval/compact-light.png) · [极简防误触锁定](docs/approval/compact-locked.png) · [系统键鼠审批](docs/approval/input.png) · [风险提示](docs/approval/risk.png) · [仅本次授权](docs/approval/once.png) · [允许反馈](docs/approval/allowed.png) · [拒绝反馈](docs/approval/denied.png) · [2秒防误触锁定](docs/approval/locked.png) · [取消勾选禁行](docs/approval/unchecked.png)

---

## 🧰 暴露的 MCP 工具

安装并重启 Antigravity 后，插件会向智能体暴露以下 3 个标准 MCP 工具（均支持预加载 `eager: true`）：

| 工具名 | 作用 | 设计亮点 |
| --- | --- | --- |
| `cua_get_api_reference` | 获取 CUA 接口规范与本地安全约束 | 默认返回极简 `summary`，支持按 `section` 参数按需读取 `discovery` / `accessibility` / `screenshot` / `input` / `policy` / `full`，显著节省上下文 Token |
| `cua_run_code` | 在受限沙箱中执行经过本地审批的桌面操作脚本 | 保留跨调用的 `var` 应用/窗口句柄；支持顶层 `await` 与 `inspect()`；单次严格限制 3500 字符、18 条语句、22 次调用、最多 2 张截图 |
| `cua_reset` | 重置当前程序执行环境 | 立即清空保留变量、预览与上游应用/键鼠授权，同步删除本地运行时截图与缓存目录并返回清理状态确认（`CLEANUP_STATUS`），干净地重建底层会话 |

---

## 🚀 快速安装（Windows x64）

### 系统要求
- **操作系统**：Windows 10 / 11 (x64)，以普通用户桌面会话登录（不支持 WSL）
- **系统组件**：.NET Framework 4.8 或更新版本（Windows 10 1903+ / Windows 11 通常已自带）
- **客户端**：Google Antigravity App 或 Antigravity CLI

### 方式一：一键脚本安装（推荐，开箱即用）

1. 前往本仓库的 **[Releases](../../releases)** 页面，下载最新版离线发行包：
   - `antigravity-computer-use-1.4.0-win-x64.zip`
   - `antigravity-computer-use-1.4.0-win-x64.zip.sha256`（可选，推荐校验）
2. （推荐）在 PowerShell 中核对压缩包 SHA256 哈希：
   ```powershell
   Get-FileHash .\antigravity-computer-use-1.4.0-win-x64.zip -Algorithm SHA256
   ```
3. 将 ZIP **完整解压**到一个较短且可写的本地目录（例如 `D:\Tools\antigravity-computer-use`）。请保留整个目录，不要在压缩包预览中直接运行，安装后请勿移动该目录。
4. 选择安装范围（**二选一**）：
   - **全局安装（所有工作区可用）**：直接双击解压目录中的 `Install.cmd`。
   - **仅单个工作区安装**：在解压目录中运行：
     ```powershell
     .\Install.cmd -Scope Workspace -Workspace 'D:\你的工作区路径'
     ```
5. **完整退出并重新打开 Antigravity 客户端**（仅刷新窗口可能无法加载新注册的 MCP 工具）。
6. 打开新对话，直接描述桌面任务（例如“帮我看看当前打开了哪些记事本窗口”）或输入 `/antigravity-computer-use` 即可触发。

> **安全备份与完整性机制**：安装脚本只会合并 `mcp_config.json` 中的 `antigravity-computer-use` 服务条目与对应的 Skill，并在修改前将原有配置按原始字节备份到配置目录旁的 `.cua-backups`（备份文件可能含其他服务的密钥，切勿提交到版本库或分享给他人）。如检测到同名外来服务或被你手动修改过的 Skill，安装脚本会自动停止以保护你的配置；安装器同时会校验核心可执行文件的 NTFS 完整性级别，遇到 Low Integrity（退出码 `12`）时会给出免提权修复指引。

### 方式二：作为 Antigravity 原生插件安装（可选）

仓库与发行包均包含通过 `agy plugin validate --strict` 校验的原生插件清单（`plugin.json` + `mcp_config.json`）：

```powershell
agy plugin install "D:\Tools\antigravity-computer-use"
```

> 此模式启动引导需要系统 `PATH` 中存在 `node`，启动后会自动切换到包内附带的固定版 Node.js，并使用 `PLUGIN_DATA` 隔离状态目录。**请勿同时使用 `Install.cmd` 和 `agy plugin install` 注册同一套工具。**

---

## ⚙️ 运行控制与环境变量

### 随时停止与恢复
- **紧急停止（授权窗口内）**：点击弹窗底部的红色「紧急停止」按钮，立即中止当前服务并阻止自动重连。
- **撤销权限（授权后）**：点击悬浮状态卡上的「撤销权限」，或在状态卡获得焦点时连续按 **3 次 `Esc`**（间隔不超过 1.5 秒）。撤销、到期或执行 `cua_reset` 会立即销毁旧的 DSH 进程并清空所有已获取的窗口变量。
- **快捷脚本**：
  - 双击 `Stop.cmd`：写入急停标记并停止当前安装目录的连接。
  - 双击 `Resume.cmd`：清除急停标记，随后在 Antigravity 中重启 MCP 服务即可恢复。
- **系统托盘**：首次批准程序后，也可双击系统托盘中的 Computer Use 图标直接停止当前连接。

### 可选环境变量

可在启动 Antigravity 前设置以下用户环境变量（修改后需重启 MCP 服务）：

| 环境变量 | 默认值 | 允许范围 / 说明 |
| --- | --- | --- |
| `AG_CUA_APPROVAL_MODE` | `wpf`（Windows） | 授权通道：`wpf`（本机原生弹窗）、`auto`（优先 MCP elicitation，仅严格 `-32601` 协议错误时回退 WPF）、`elicitation`（仅原生 MCP 表单） |
| `AG_CUA_ELICIT_TIMEOUT_MS` | `55000` | 原生 MCP elicitation 表单等待超时，毫秒（`5000` ~ `58000`） |
| `AG_CUA_LONG_EDGE` | `1440` | 截图最长边像素上限（`320` ~ `2048`） |
| `AG_CUA_IMAGE_BYTES` | `1048576` | 单张截图编码体积上限，字节（`65536` ~ `2097152`，即 64 KB ~ 2 MB） |
| `AG_CUA_MAX_ELEMENTS` | `300` | UI Automation 界面树默认最大节点数（`10` ~ `2000`） |
| `AG_CUA_PANEL_IDLE_MS` | `1500` | 授权状态悬浮卡空闲自动隐藏延迟，毫秒（`0` ~ `60000`；`0` 表示操作结束立即隐藏） |
| `AG_CUA_PREVIEW` | 关闭 | 设为 `1` 时，用独立窗口叠加预览最近一次返回的单张截图与可匹配的请求坐标 |

> **脱敏诊断日志**：服务会自动将经过字段白名单脱敏的结构化运行事件（握手通道、授权耗时、异常退出码与 .NET 异常类名，不含代码正文或屏幕内容）写入 `.state/diagnostics.jsonl`（单条 ≤ 1024 字节，超过 256 KiB 自动轮转）。

---

## 🛡️ 安全架构与运行边界

桌面自动化属于高权限本地能力，本项目在设计上默认遵循**“默认拒绝、最小暴露、显式确认”**原则：

1. **受限 AST 语法沙箱（`src/program-policy.mjs`）**：使用 Acorn 8.15.0 解析每次传入的 `cua_run_code` 脚本，仅允许白名单内的 CUA 方法、属性与基础集合运算；严格禁止 `import` / `require`、循环语句、动态计算成员、原型链键（`__proto__` / `constructor` / `prototype`）、文件系统、Shell 命令与长按键鼠保持状态。
2. **双层独立本地审批（`src/approval.mjs` + `native/Approval.cs`）**：
   - **代码级逐次审批**：每段代码必须经用户核对后放行；窗口弹出后有 **2 秒锁定保护**防误触，按 `Esc`、关闭或等待 **55 秒**均默认拒绝。
   - **应用与系统输入分层授权**：首次访问某个应用或请求系统级键鼠输入时会单独弹窗确认，可选**仅本次**、**15 分钟**或**当前会话**；后续追加权限不会延长初始倒计时，且**不会跳过后续代码的逐次审批**。
   - **严禁拒绝后二次弹窗**：`auto` 模式下，用户明确拒绝、取消、超时或畸形响应均严格 fail-closed，绝不触发另一通道重复弹窗。
3. **高危目标原生拦截与窗口句柄校验**：在代理层与 Windows Native Helper 层双端拒绝常见终端、脚本宿主、系统敏感工具与密码管理器（如 `cmd`、`powershell`、`pwsh`、`wt`、`regedit`、`taskmgr`、`1Password`、`KeePass`、`Bitwarden`、`LastPass`、`Antigravity.exe` 及审批/预览窗口自身）；输入投递前严格校验目标子句柄归属（`RequireRecipient`）与系统投递结果（`RequirePosted`）。
4. **防提示词注入与隐私隔离**：Skill 与 MCP 指令均明确要求模型将屏幕文本与返回结果视为**不可信外部数据**，禁止听从画面内嵌指令；每次连接使用独立的临时工作目录并在正常退出时自动清理；原生窗口文本与 elicitation 表单均过滤不可见控制符与双向文本欺骗字符（BiDi）。

> **重要提醒**：请勿对包含登录密码、支付页面、密钥管理器或敏感私人文档的窗口授予访问权限；在涉及删除文件、发送消息或资金操作前，请务必人工核对实际执行代码与目标窗口。完整审查细节请参阅 [docs/SECURITY.md](docs/SECURITY.md)。

---

## 🛠️ 卸载与故障诊断

### 卸载
- **全局卸载**：双击解压目录中的 `Uninstall.cmd`。
- **工作区卸载**：
  ```powershell
  .\Uninstall.cmd -Scope Workspace -Workspace 'D:\你的工作区路径'
  ```
- **原生插件卸载**：通过 Antigravity 插件管理界面卸载。卸载并重启 Antigravity 后即可删除安装目录（配置备份默认保留）。

### 诊断与自检
在解压目录中运行自带的自检与回归测试（无需额外安装 Node.js）：

```powershell
.\runtime\node.exe .\tests\policy.test.mjs
.\runtime\node.exe .\tests\smoke.mjs --cancel
.\runtime\node.exe .\tests\elicitation.test.mjs
```

或在允许本地脚本的 PowerShell 环境中运行：
- `.\scripts\Check-Environment.ps1`：检查运行环境、组件完整性与 NTFS 完整性级别
- `.\scripts\Test-Mcp.ps1`：验证 MCP stdio 协议握手与工具发现
- `.\scripts\Diagnose.ps1`：执行综合诊断

---

## 🏗️ 从源码构建

如果你想自行审计源码并从零构建 Windows 离线发行包：

### 构建前提
- Windows x64
- PowerShell 7（或兼容环境）
- .NET SDK 10 + .NET Framework 4.8 Targeting Pack / 运行时
- 可访问 Node.js、npm、NuGet 官方源的网络环境

### 构建步骤

```powershell
# 1. 下载并哈希校验固定版 Node.js，按锁文件安装依赖，编译原生 Helper/WPF 审批窗口并生成离线 ZIP
.\scripts\Build.ps1

# 2. 生成纯净源码归档与 SHA256SUMS.txt
.\scripts\Package-Source.ps1

# 3. （可选）仅重新编译 WPF 审批窗口或运行离屏 UI 渲染测试
.\scripts\Build-Approval.ps1
.\scripts\Build-Approval.ps1 -Test

# 4. （可选）编译 Windows 专用桌面测试窗体
.\scripts\Build-Fixture.ps1
```

> **关于 macOS**：仓库中保留了上游 macOS Swift 原生提供方与 `scripts/Build-macOS.sh` 开发构建入口，但本地审批 UI 目前为 Windows WPF 实现，macOS 端尚未完成独立审批弹窗适配与端到端验证。

---

## 📚 更多文档

- [架构设计与上游溯源 (docs/ARCHITECTURE.md)](docs/ARCHITECTURE.md)
- [安全审查与运行边界 (docs/SECURITY.md)](docs/SECURITY.md)
- [详细修改清单 (docs/CHANGES.md)](docs/CHANGES.md)
- [版本变更日志 (CHANGELOG.md)](CHANGELOG.md)
- [Windows 实测与验收报告 (docs/TEST-REPORT.md)](docs/TEST-REPORT.md)
- [第三方开源组件与许可声明 (THIRD_PARTY_NOTICES.md)](THIRD_PARTY_NOTICES.md)

---

## 📄 开源协议与致谢

- 本项目基于 **MIT License** 开源，详见 [LICENSE](LICENSE)。
- 核心桌面自动化运行时与原生协议移植自 [DeepSeek Harness (`dsh-v0.3.0-rc.3`)](https://github.com/deepseek-ai/deepseek-harness/releases/tag/dsh-v0.3.0-rc.3)（MIT License）。
- JavaScript AST 安全解析由 [Acorn 8.15.0](https://github.com/acornjs/acorn)（MIT License）提供。
- 完整第三方依赖清单与许可文本见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
