# Nexora Client

一个 Windows 桌面 AI 客户端。原生 WinForms，.NET 8，单进程，无 Electron、无内嵌浏览器。

Linux 上另有一个独立的薄壳客户端（WebKit2GTK，没有 WebKit 时自动落到浏览器应用模式），源码在 `linux/`，不属本文件描述的构建链。

默认连 Nexora 的托管服务；也可以在设置里换成自己的 API Key，直连 DeepSeek、豆包、Kimi、智谱、OpenAI、Gemini、Grok、Claude，或者填自己服务器的地址。

**这个仓库是客户端。不含模型，不含服务端实现，也不代替任何模型服务商。**

## 三种接入方式

| 方式 | 说明 | 费用 |
|---|---|---|
| 托管服务（默认） | 登录 Nexora 账号，按账号额度使用 | 免费额度 + 可选付费 |
| 第三方 API Key | 设置 → 接口，选一家，填自己的 Key | 由你和服务商直接结算 |
| 自建服务 | 设置 → 接口 → 自定义，填地址与模型名 | 你自己的服务器成本 |

选第三方或自建时，请求由本机直接发往对方，不经过 Nexora 的服务器。

## 构建

需要 .NET 8 SDK 与 Windows。

```
dotnet build src\NexoraHive.csproj -c Release
```

发布单目录版本：

```
dotnet publish src\NexoraHive.csproj -c Release -r win-x64 --self-contained true -o publish
```

产物在 `publish\`。程序不写注册表，不装服务，不建计划任务，卸载就是删目录。

仓库里没有放图标文件。要换图标：把 `logo.ico` 与 `logo.png` 放进 `src\assets\`，然后在 `NexoraHive.csproj` 里恢复 `<ApplicationIcon>assets\logo.ico</ApplicationIcon>`。`logo.png` 的嵌入资源已经是条件包含，文件在就会自动带上。没有图标也能正常编译运行，登录页只是不显示 Logo。

### Linux

```
cd linux
./install.sh --user       # 自动识别 apt/dnf/pacman/zypper/apk 等 9 种包管理器
./run.sh --check          # 环境体检：发行版、WebKit、兜底浏览器
```

不需要 pip，也不需要先装 WebKit：探测不到 `WebKit2 4.1 / 4.0` 时会自动用 Chrome/Chromium/Edge 的应用窗口。详见 `linux/README.md`。

## 换掉默认端点

如果你要接自己的服务端，改 `src\ApiClient.cs` 顶部的三个常量：

```csharp
public const string Server      = "https://api.example.com";  // 你的服务端
public const string PinSha256   = "";                          // 自签证书才需要填
public const string DownloadUrl = "https://example.com/";      // 更新包所在站点
```

`PinSha256` 留空时按系统信任链校验证书；填了就必须一字不差，否则连接直接失败。

要启用更新清单验签，把 `src\Integrity.cs` 里的 `PublicKeyPem` 换成你自己的公钥。留空则跳过清单校验——**这不是推荐配置，只是让仓库开箱能编译**。

## 接口设置存在哪

`%APPDATA%\Nexora Hive\provider.json`

API Key 是明文存这个文件里的，只在本机、只给本进程读。程序不会上传它，也不会写进日志。公用电脑上别填。

## 安全设计上刻意不做的事

这几条是硬约束，不是"暂未实现"：

- **不接受服务端下发端点。** 服务器只能告诉客户端"有新版本"，不能告诉它"连哪台机器、去哪里下载"。远程改通信地址是远控的典型特征。
- **不静默替换自身。** 更新要用户点确认，下载完校验 SHA-256，一个字节不同就拒绝。
- **不常驻心跳。** 版本检查 12 小时一次，只做提示。
- **不碰系统。** 除签名校验用到 `WinVerifyTrust` 外没有 P/Invoke；不注入、不挂钩、不读浏览器数据、不枚举进程。

早期版本因为"未签名 + 云端可改端点 + 可下发下载地址"三项叠加，被 360 判成木马。这三项现在都不存在了。

## 目录

```
src/
  Program.cs          入口、命令行校验模式
  MainForm.cs         主窗口：会话、流式输出、登录
  ApiClient.cs        官方服务的 HTTP 与流式传输
  Providers.cs        第三方接口清单与 OpenAI 兼容传输层
  ProviderForm.cs     接口设置窗口
  ProviderStore.cs    本机配置读写
  Integrity.cs        清单验签、文件哈希、签名校验
  UpdateService.cs    更新检查与下载
  UpdateForm.cs       更新提示窗口
  assets/             图标
linux/
  nexora.py           WebKit2GTK 薄壳 + 浏览器兜底
  install.sh          安装/卸载，9 种包管理器
  run.sh              不安装直接运行
  README.md           发行版依赖对照表
```

## 协议

客户端以 MIT 许可证发布，见 [LICENSE](LICENSE)。

用官方托管服务时，另外适用[用户服务协议](https://nexora-ai.top/terms.html)与[隐私政策](https://nexora-ai.top/privacy.html)。用第三方服务时，适用那一家的条款，与本项目无关。

## 说明

AI 生成的内容可能有错，重要的事自己核一遍。

这个项目很小，维护者也很少。Issue 会看，但不保证响应时间。
