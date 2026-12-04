# Nexora AI Linux 客户端

两种形态，**自动选择**，不装依赖也能跑：

1. **原生窗口** — 系统有 WebKit2GTK（PyGObject + GTK3）时，开一个独立窗口，带进度条、返回、刷新、错误重试。
2. **浏览器应用模式** — 没有 WebKit、或者只有 GTK4 版 WebKit 的机器，自动调用 Chrome / Chromium / Edge / Brave / Vivaldi 的 `--app` 开一个无地址栏窗口，登录态存在独立目录里，不污染日常浏览器配置。

## 目录内容

| 文件 | 作用 |
|---|---|
| `nexora.py` | 主程序（WebKit2GTK 4.1/4.0/4.1-ns，浏览器兜底） |
| `com.nexoraai.app.desktop` | 桌面应用菜单项 |
| `nexora.png` | 应用图标（仓库不收录二进制，发行包里有） |
| `install.sh` | 安装/卸载（自动识别 9 种包管理器） |
| `run.sh` | 不安装直接运行 |

## 安装

```bash
chmod +x install.sh
./install.sh                     # 系统级，自动装依赖
./install.sh --user              # 只装到 ~/.local，不碰系统目录
./install.sh --user --no-deps    # 不装依赖（NixOS / SteamOS / Silverblue）
./install.sh --dry-run           # 先看它要做什么
./install.sh --uninstall         # 卸载
```

装完在应用菜单搜 **Nexora AI**，或终端 `nexora`。

## 先体检再启动

```bash
./run.sh --check
```

会打印发行版、Python、图形会话、WebKit 是否可用、找到的兜底浏览器，以及针对你这台机器的依赖安装命令。样例：

```
系统      : Ubuntu 22.04.4 LTS
Python    : 3.10.12
图形会话  : 有
WebKit    : 可用
浏览器兜底: /usr/bin/google-chrome (chromium)
结论      : 可以运行（原生窗口模式）
```

## 手动运行

```bash
./run.sh                # 自动
./run.sh --browser      # 强制浏览器应用模式
./run.sh --url https://nexora-ai.top/chat
```

## 各发行版依赖包

`install.sh` 已经按下面这张表自动装，装不上会回退到浏览器模式，不会卡住。

| 发行版 | 包管理器 | WebKit 包 | 备注 |
|---|---|---|---|
| Ubuntu 22.04+ / Debian 12+ / Mint / Deepin / UOS / Kali | apt | `gir1.2-webkit2-4.1` | 4.1 |
| Ubuntu 20.04 / Debian 11 | apt | `gir1.2-webkit2-4.0` | 自动回退 |
| Fedora 38+ / RHEL 9+ | dnf | `webkit2gtk4.1` | 4.1 |
| RHEL 8 / Rocky 8 / Alma 8 / CentOS Stream 8 | dnf/yum | `webkit2gtk3` | 4.0，自动回退 |
| Arch / Manjaro / EndeavourOS / CachyOS | pacman | `webkit2gtk-4.1` | 4.1 |
| openSUSE Leap / Tumbleweed | zypper | `webkit2gtk3` | 4.0 |
| Alpine | apk | `webkit2gtk-4.1` | 需先装桌面环境 |
| Void | xbps | `webkit2gtk` | |
| Solus | eopkg | `webkit2gtk` | |
| Gentoo | emerge | `net-libs/webkit-gtk` | |
| NixOS / SteamOS / Silverblue / Bazzite | — | — | 用 `--user --no-deps`，走浏览器模式 |

## 为什么能跨发行版

- WebKit 的 typelib 名字在不同发行版不一样（`WebKit2` 4.1、`WebKit2` 4.0、少数构建叫 `WebKit` 4.1），程序会逐个探测，只选能在 GTK3 上用的，GTK4 的 `WebKit` 6.0 不匹配本 UI，直接跳过。
- GTK3 不可用、WebKit 全部探测失败、或者干脆是个只装了浏览器的精简系统，都会落到浏览器应用模式，而不是抛一堆 traceback。
- 没有图形会话（纯 SSH）会直接说明，不会卡在 `Gtk.init` 失败。
- 配置和登录态统一放 `~/.local/share/nexora-hive`，遵循 `XDG_DATA_HOME`。

## 已知限制

- Wayland 下窗口标题/图标由合成器决定，部分桌面（GNOME）不显示自定义标题栏图标，正常现象。
- 浏览器兜底模式下没有顶部返回/刷新按钮，用浏览器快捷键（Alt+← / F5）。
- 未在全部发行版实机验收，`--check` 的输出就是给目标机器做验收用的。
