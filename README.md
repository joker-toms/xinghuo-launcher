# 星火启动器（GNN）

> 面向 Windows 的 Minecraft Java 版第三方启动器 · C# / .NET 8 · WPF

**如果本项目对你有帮助，欢迎通过爱发电支持持续开发：**

## ❤️ 赞助与支持

- **爱发电主页：** <https://ifdian.net/a/xinghuolauncher>
- 赞助方案：**￥5.00 / 月（纯赞助，不包含付费软件权益）**
- 您的支持将用于启动器开发、测试与分发维护。感谢每一位支持者！

---

## 简介

星火启动器（项目代号 GNN）是一款独立开发的 Minecraft Java 版第三方启动器。项目坚持**自建启动核心、规则可解释、界面可维护**：

- 版本安装管线：版本 JSON、客户端 jar、库 / natives、资源索引与资源对象、SHA-1 校验、实例描述符落盘
- 启动核心：版本继承链、类路径构建、参数模板、Forge 兼容处理、进程托管
- 崩溃诊断：可解释的日志规则包与证据链，支持常见崩溃场景归因
- 账户与联机：微软正版登录（OAuth Device Flow / XSTS / Minecraft 资料核对）、外置登录扩展
- 安装与分发：Windows 安装包、便携包、代码签名与自更新通道
- 中英双语界面与协议，安装时可选择安装位置与语言

## 界面与特性

- 工作台导航：资源库、实例管理、版本安装、日志诊断、设置与个性化
- 个性化：调色盘选色、强调色 / 基调 / 背景渐变 / 字体缩放
- 资源导入：资源类页签与自动翻译 mod 页签支持拖拽导入
- 登录引导：一键打开浏览器完成正版授权，自动完成 Xbox Live / XSTS / Minecraft 资料核对（内置 Azure 公共客户端 ID）
- 赞助支持：设置页内置「赞助支持 / 捐助渠道」入口

## 技术栈

| 项 | 选择 |
|---|---|
| 语言 / 运行时 | C# / .NET 8 |
| 界面 | WPF + MVVM |
| 分层 | `GNN.Core` / `GNN.Rules` / `GNN.App` / `GNN.Tests` |
| 规则包 | JSON 规则包，支持热更新 |
| 测试 | xUnit 单元测试与界面自检 |
| 目标平台 | Windows 10 1809+ / Windows 11 x64 |

## 目录结构

```text
.
├─ GNN.sln
├─ Directory.Build.props
├─ NOTICE.md
├─ README.md
├─ src/
│  ├─ GNN.Core/       启动核心、安装管线、网络、账户与安全（密文见 protected/）
│  ├─ GNN.Rules/      崩溃诊断规则包与加载校验（密文见 protected/）
│  └─ GNN.App/        WPF 客户端（ViewModels / Views / Themes / assets）
├─ protected/         核心源码加密归档 core-source.enc
├─ tools/             核心源码解密脚本
├─ tests/
│  └─ GNN.Tests/      xUnit 测试
├─ installer/         NSIS 安装脚本、签名脚本与公开证书
└─ docs/              用户协议、软件许可协议与开发文档
```

## 核心源码保护

为保护核心知识产权，`src/GNN.Core` 与 `src/GNN.Rules` 的源码**不以明文公开**，而是以加密归档形式存放于：

- `protected/core-source.enc`（AES-256-CBC + PBKDF2-HMAC-SHA256，200,000 次迭代）
- 解密脚本：`tools/decrypt-core.ps1`（需要联系作者获取解密密码）

公开仓库保留客户端外壳 `src/GNN.App`、测试、安装与签名脚本、协议文档。若需从源码完整构建，请先使用密码解密：

```powershell
.\tools\decrypt-core.ps1 -Password "<解密密码>"
```

解密后会在 `src\GNN.Core` 与 `src\GNN.Rules` 还原源码，再执行构建命令。**请勿将解密后的核心源码提交到公开仓库。**

## 构建

环境要求：Windows 10/11 x64、.NET 8 SDK。

```powershell
dotnet build GNN.sln -c Release
dotnet test tests\GNN.Tests\GNN.Tests.csproj -c Release
```

运行要求：.NET 8 Desktop Runtime（或使用自包含发布版本）。

## 协议与声明

- 用户协议：[`docs/用户协议.txt`](docs/用户协议.txt)
- 软件许可协议：[`docs/软件许可协议.txt`](docs/软件许可协议.txt)
- 原创性与第三方声明：[`NOTICE.md`](NOTICE.md)

## 免责声明

星火启动器（GNN）是独立开发的第三方工具，**不是 Mojang Studios、Microsoft 或网易的官方产品**，与上述公司无任何关联、赞助或认可关系。Minecraft 是 Mojang Synergies AB 的商标。使用本软件即表示您同意用户协议与软件许可协议，并应通过微软官方渠道获取和游玩 Minecraft。

## 赞助

本项目通过爱发电接受自愿赞助：

- 爱发电：<https://ifdian.net/a/xinghuolauncher>
- 赞助为纯支持性质，不提供付费软件权益，也不影响软件功能。

感谢所有支持者！⭐
