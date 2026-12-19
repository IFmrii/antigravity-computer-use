# 第三方许可

- DeepSeek Harness MIT，来源为官方标签 `dsh-v0.3.0-rc.3` 对应提交 `181d6850adc0aee018af2e4d66def7f42f23e3be`。上游许可为 [LICENSE](LICENSE)，上游第三方清单为 [DEEPSEEK_THIRD_PARTY_NOTICES.md](vendor/DEEPSEEK_THIRD_PARTY_NOTICES.md)。
- Acorn 8.15.0 依据 MIT 许可分发，见 [ACORN_LICENSE](vendor/ACORN_LICENSE)。交付的 `vendor/acorn.mjs` 为原样发布文件。
- Node.js 24.24.0 的许可与随 Node.js 发行的第三方许可位于安装包的 `runtime/NODE_LICENSE`。官方发行包及可执行文件的 SHA256 位于源码的 `config/node-win-x64.json`。
- npm 依赖版本与完整性信息位于 `config/runtime-lock.json` 和包内的 `runtime/package-lock.json`。`runtime/node_modules` 保留各模块发行时附带的许可文件。
- Windows Helper 使用上游 NuGet 锁定依赖，见 `native/upstream/windows/entry/packages.lock.json` 和相邻协议项目的锁文件。原生 macOS 组件包含 Cua Driver 与图标的独立许可，见相应源码目录。
- Windows API Code Pack 8.0.15.2 许可见 [Windows API Code Pack](vendor/WINDOWS_API_CODE_PACK_LICENSE.md)，.NET Foundation 的 MIT 许可见 [.NET](vendor/DOTNET_LICENSE.txt)。固定版本的完整上游源归档与本项目源码包同在 dist 下。
