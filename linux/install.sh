#!/usr/bin/env bash
# Nexora AI Linux 客户端安装脚本
#
# 用法:
#   ./install.sh                # 系统级安装（需要 root/sudo，自动装依赖）
#   ./install.sh --user         # 仅当前用户（装到 ~/.local，不碰系统目录）
#   ./install.sh --user --no-deps   # 只装程序，依赖自己解决（NixOS/不可变系统用这个）
#   ./install.sh --dry-run      # 只打印将要做什么
#   ./install.sh --uninstall    # 卸载
set -euo pipefail
cd "$(dirname "$0")"

USER_MODE=0
NO_DEPS=0
DRY_RUN=0
UNINSTALL=0

for arg in "$@"; do
    case "$arg" in
        --user)      USER_MODE=1 ;;
        --no-deps)   NO_DEPS=1 ;;
        --dry-run)   DRY_RUN=1 ;;
        --uninstall) UNINSTALL=1 ;;
        -h|--help)   sed -n '2,12p' "$0"; exit 0 ;;
        *) echo "[!] 未知参数: $arg"; exit 1 ;;
    esac
done

if [ "$USER_MODE" -eq 1 ]; then
    BIN_DIR="$HOME/.local/bin"
    ICON_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor/256x256/apps"
    DESKTOP_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
else
    BIN_DIR=/usr/local/bin
    ICON_DIR=/usr/share/icons/hicolor/256x256/apps
    DESKTOP_DIR=/usr/share/applications
fi

run() {
    if [ "$DRY_RUN" -eq 1 ]; then
        echo "  [dry] $*"
    else
        "$@"
    fi
}

# ------------------------------------------------------------ 卸载
if [ "$UNINSTALL" -eq 1 ]; then
    echo "[*] 卸载 Nexora AI（$( [ "$USER_MODE" -eq 1 ] && echo 用户级 || echo 系统级 )）"
    run rm -f "$BIN_DIR/nexora"
    run rm -f "$ICON_DIR/nexora.png"
    run rm -f "$DESKTOP_DIR/com.nexoraai.app.desktop"
    echo "[OK] 已移除程序与菜单项（配置与登录态保留在 ~/.local/share/nexora-hive）"
    exit 0
fi

# ------------------------------------------------------------ 前置判断
if ! command -v python3 >/dev/null 2>&1; then
    echo "[!] 没有 python3，先装：apt install python3 / dnf install python3 / pacman -S python"
    exit 1
fi

SUDO=""
if [ "$USER_MODE" -eq 0 ] && [ "$(id -u)" -ne 0 ]; then
    if command -v sudo >/dev/null 2>&1; then
        SUDO="sudo"
    else
        echo "[!] 不是 root 也没有 sudo，改用 --user 安装"
        exit 1
    fi
fi

if [ -f /run/ostree-booted ]; then
    echo "[i] 检测到不可变系统（Silverblue/Bazzite/SteamOS 等）"
    echo "    系统包无法直接装，建议：./install.sh --user --no-deps"
    echo "    客户端会自动用浏览器应用模式运行。"
fi

# ------------------------------------------------------------ 依赖
pkg_install() {
    # $1 = 说明, 其余 = 包名
    local label="$1"; shift
    echo "[*] $label -> $*"
    if [ "$DRY_RUN" -eq 1 ]; then
        echo "  [dry] 安装依赖: $*"
        return 0
    fi
    case "$PM" in
        apt)    $SUDO apt-get update -qq && $SUDO apt-get install -y "$@" ;;
        dnf)    $SUDO dnf install -y "$@" ;;
        yum)    $SUDO yum install -y "$@" ;;
        pacman) $SUDO pacman -Sy --noconfirm --needed "$@" ;;
        zypper) $SUDO zypper --non-interactive install "$@" ;;
        apk)    $SUDO apk add --no-cache "$@" ;;
        xbps)   $SUDO xbps-install -Sy "$@" ;;
        eopkg)  $SUDO eopkg install -y "$@" ;;
        emerge) $SUDO emerge --noreplace "$@" ;;
        *)      return 1 ;;
    esac
}

install_deps() {
    if   command -v apt-get >/dev/null 2>&1; then PM=apt
    elif command -v dnf     >/dev/null 2>&1; then PM=dnf
    elif command -v yum     >/dev/null 2>&1; then PM=yum
    elif command -v pacman  >/dev/null 2>&1; then PM=pacman
    elif command -v zypper  >/dev/null 2>&1; then PM=zypper
    elif command -v apk     >/dev/null 2>&1; then PM=apk
    elif command -v xbps-install >/dev/null 2>&1; then PM=xbps
    elif command -v eopkg   >/dev/null 2>&1; then PM=eopkg
    elif command -v emerge  >/dev/null 2>&1; then PM=emerge
    else
        echo "[!] 没识别出包管理器。请手动安装 PyGObject + GTK3 + WebKit2GTK，"
        echo "    或直接 ./install.sh --user --no-deps 走浏览器模式。"
        return 1
    fi

    case "$PM" in
        apt)
            # 4.1 优先，老发行版回退 4.0
            pkg_install "Debian/Ubuntu 系" python3-gi python3-gi-cairo \
                gir1.2-gtk-3.0 gir1.2-webkit2-4.1 || \
            pkg_install "Debian/Ubuntu 系（回退 WebKit 4.0）" python3-gi python3-gi-cairo \
                gir1.2-gtk-3.0 gir1.2-webkit2-4.0
            ;;
        dnf|yum)
            pkg_install "Fedora/RHEL 系" python3-gobject gtk3 webkit2gtk4.1 || \
            pkg_install "Fedora/RHEL 系（回退 WebKit 4.0）" python3-gobject gtk3 webkit2gtk3
            ;;
        pacman) pkg_install "Arch 系" python-gobject gtk3 webkit2gtk-4.1 ;;
        zypper) pkg_install "openSUSE" python3-gobject gtk3 webkit2gtk3 ;;
        apk)    pkg_install "Alpine" py3-gobject3 gtk+3.0 webkit2gtk-4.1 ;;
        xbps)   pkg_install "Void" python3-gobject gtk+3 webkit2gtk ;;
        eopkg)  pkg_install "Solus" python3-gobject gtk3 webkit2gtk ;;
        emerge) pkg_install "Gentoo" dev-python/pygobject gnome-base/gtk+ net-libs/webkit-gtk ;;
        *)
            echo "[i] 这个包管理器没有预置依赖表，跳过。客户端没有 WebKit 会自动用浏览器模式。"
            return 1
            ;;
    esac
}

if [ "$USER_MODE" -eq 1 ]; then
    echo "[*] 用户级安装：跳过系统依赖。"
elif [ "$NO_DEPS" -eq 1 ]; then
    echo "[*] --no-deps：跳过依赖安装。"
else
    install_deps || true
fi

# ------------------------------------------------------------ 落文件
echo "[*] 安装到 $BIN_DIR"
run mkdir -p "$BIN_DIR" "$ICON_DIR" "$DESKTOP_DIR"
if ! run install -m 0755 nexora.py "$BIN_DIR/nexora"; then
    echo "[!] 写入 $BIN_DIR/nexora 失败（权限不足或目录不可写）"
    exit 1
fi
if [ -f nexora.png ]; then
    run install -m 0644 nexora.png "$ICON_DIR/nexora.png" || \
        echo "[i] 图标没装上，不影响运行"
else
    echo "[i] 包里没有 nexora.png，跳过图标"
fi
run install -m 0644 com.nexoraai.app.desktop "$DESKTOP_DIR/com.nexoraai.app.desktop" || \
    echo "[i] 菜单项没装上，不影响运行"

if [ "$DRY_RUN" -eq 0 ]; then
    command -v update-desktop-database >/dev/null 2>&1 && \
        update-desktop-database "$DESKTOP_DIR" >/dev/null 2>&1 || true
    command -v gtk-update-icon-cache >/dev/null 2>&1 && \
        gtk-update-icon-cache -f -t "$(dirname "$ICON_DIR")" >/dev/null 2>&1 || true
fi

echo
echo "[OK] 安装完成。"
echo "     应用菜单里搜 Nexora AI，或终端执行：nexora"
echo "     环境体检：nexora --check"
echo "     没有 WebKit 的机器：nexora --browser（Chrome/Chromium/Edge 应用窗口）"
