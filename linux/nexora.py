#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Nexora AI Linux 客户端

两种运行形态，自动选择：
  1) WebKit2GTK 原生窗口（PyGObject + GTK3）——系统有可用的 WebKit typelib 时优先
  2) 浏览器应用模式（Chrome/Chromium/Edge/Brave/Vivaldi 的 --app 窗口）——
     系统没有 WebKit、或只有 GTK4 版 WebKit 时兜底，任何发行版都能跑

用法:
  nexora                  # 自动选择
  nexora --browser        # 强制浏览器应用模式
  nexora --check          # 只做环境体检，不启动界面
  nexora --url <URL>      # 打开指定地址
"""
import argparse
import os
import shutil
import subprocess
import sys

HOME_URL = "https://nexora-ai.top"
APP_TITLE = "Nexora AI"
APP_VERSION = "8.1.0"
APP_ID = "com.nexoraai.app"
UA = ("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) "
      "Chrome/120.0 Safari/537.36 NexoraAI/8.1")


# ---------------------------------------------------------------- 基础路径

def data_dir():
    base = os.environ.get("XDG_DATA_HOME") or os.path.join(
        os.path.expanduser("~"), ".local", "share")
    return os.path.join(base, "nexora-hive")


def icon_path():
    here = os.path.dirname(os.path.abspath(__file__))
    candidates = [
        os.path.join(here, "nexora.png"),
        "/usr/share/icons/hicolor/256x256/apps/nexora.png",
        os.path.expanduser("~/.local/share/icons/hicolor/256x256/apps/nexora.png"),
        "/usr/local/share/icons/hicolor/256x256/apps/nexora.png",
        "/usr/share/pixmaps/nexora.png",
    ]
    for p in candidates:
        if os.path.isfile(p):
            return p
    return None


def has_display():
    return bool(os.environ.get("DISPLAY") or os.environ.get("WAYLAND_DISPLAY"))


# ---------------------------------------------------------------- 发行版识别

def os_release():
    info = {}
    try:
        with open("/etc/os-release", encoding="utf-8", errors="replace") as f:
            for line in f:
                line = line.strip()
                if "=" not in line or line.startswith("#"):
                    continue
                k, v = line.split("=", 1)
                info[k.strip()] = v.strip().strip('"')
    except OSError:
        pass
    return info


# 发行版 -> 依赖安装命令（只用于 --check 的提示，不执行）
def dep_hint():
    info = os_release()
    ident = (info.get("ID", "") + " " + info.get("ID_LIKE", "")).lower()
    if "arch" in ident or os.path.exists("/etc/arch-release"):
        return "sudo pacman -S --needed python-gobject gtk3 webkit2gtk-4.1"
    if "alpine" in ident:
        return "sudo apk add py3-gobject3 gtk+3.0 webkit2gtk-4.1"
    if "void" in ident:
        return "sudo xbps-install -S python3-gobject gtk+3 webkit2gtk"
    if "solus" in ident:
        return "sudo eopkg install python3-gobject gtk3 webkit2gtk"
    if "gentoo" in ident:
        return "sudo emerge dev-python/pygobject gnome-base/gtk+ net-libs/webkit-gtk"
    if "nixos" in ident:
        return "nix-shell -p python3Packages.pygobject3 gtk3 webkitgtk  # 或直接用 --browser"
    if "suse" in ident or "opensuse" in ident:
        return "sudo zypper install python3-gobject gtk3 webkit2gtk3"
    if "fedora" in ident or "rhel" in ident or "centos" in ident:
        return "sudo dnf install python3-gobject gtk3 webkit2gtk4.1"
    if ("debian" in ident or "ubuntu" in ident or "deepin" in ident
            or "uos" in ident or "kali" in ident or "linuxmint" in ident):
        return ("sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-3.0 "
                "gir1.2-webkit2-4.1   # 老版本（Debian 11 / Ubuntu 20.04）改成 gir1.2-webkit2-4.0")
    return "未识别的发行版：请安装 PyGObject + GTK3 + WebKit2GTK(4.1 或 4.0)，或直接 nexora --browser"


# ---------------------------------------------------------------- WebKit 探测

def load_webkit():
    """返回 (webkit 模块, 错误说明)。只接受能在 GTK3 上用的 typelib。"""
    try:
        import gi
    except Exception as exc:
        return None, "缺少 PyGObject：%s" % exc
    try:
        gi.require_version("Gtk", "3.0")
    except Exception as exc:
        return None, "缺少 GTK3 typelib：%s" % exc

    last = "未找到任何 WebKit typelib"
    # 4.1 是现代发行版；4.0 覆盖 Debian 11 / Ubuntu 20.04 / RHEL 8；
    # 少数构建把 4.1 的命名空间叫 WebKit。GTK4 的 6.0 不在此列（UI 不兼容）。
    for namespace, version in (("WebKit2", "4.1"), ("WebKit2", "4.0"), ("WebKit", "4.1")):
        try:
            gi.require_version(namespace, version)
            module = __import__("gi.repository." + namespace, fromlist=[namespace])
            return module, ""
        except Exception as exc:
            last = "%s-%s 不可用（%s）" % (namespace, version, exc)
    return None, last


# ---------------------------------------------------------------- 浏览器兜底

# (可执行名, 类型)
BROWSERS = [
    ("google-chrome-stable", "chromium"),
    ("google-chrome", "chromium"),
    ("chromium", "chromium"),
    ("chromium-browser", "chromium"),
    ("microsoft-edge-stable", "chromium"),
    ("microsoft-edge", "chromium"),
    ("brave-browser", "chromium"),
    ("vivaldi-stable", "chromium"),
    ("opera", "chromium"),
    ("firefox", "firefox"),
    ("epiphany", "epiphany"),
]


def find_browser():
    for exe, kind in BROWSERS:
        path = shutil.which(exe)
        if path:
            return path, kind
    return None, None


def run_browser(url, exe, kind):
    base = os.path.join(data_dir(), "browser")
    os.makedirs(base, exist_ok=True)
    if kind == "chromium":
        args = [exe, "--app=" + url,
                "--user-data-dir=" + base,
                "--no-first-run", "--no-default-browser-check",
                "--class=NexoraAI", "--window-size=1280,860"]
    elif kind == "firefox":
        args = [exe, "--new-instance", "--profile", base, "--new-window", url]
    elif kind == "epiphany":
        args = [exe, "--application-mode", url]
    else:
        args = [exe, url]
    subprocess.Popen(args, stdout=subprocess.DEVNULL,
                     stderr=subprocess.DEVNULL, start_new_session=True)
    return args


# ---------------------------------------------------------------- 原生窗口

def run_native(url):
    """成功返回 True；WebKit 不可用返回 (False, 原因)。"""
    webkit, reason = load_webkit()
    if webkit is None:
        return False, reason

    import gi
    from gi.repository import Gtk, GLib  # noqa: F401

    state = {"ok": False}

    class NexoraWindow(Gtk.ApplicationWindow):
        def __init__(self, application):
            super().__init__(application=application, title=APP_TITLE)
            self.set_default_size(1280, 860)
            self.set_position(Gtk.WindowPosition.CENTER)
            self.set_wmclass("NexoraAI", "NexoraAI")
            icon = icon_path()
            if icon:
                try:
                    self.set_icon_from_file(icon)
                except Exception:
                    pass

            root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
            self.add(root)

            header = Gtk.HeaderBar(title=APP_TITLE, show_close_button=True)
            self.set_titlebar(header)

            self.back_btn = Gtk.Button()
            self.back_btn.add(Gtk.Image.new_from_icon_name(
                "go-previous-symbolic", Gtk.IconSize.BUTTON))
            self.back_btn.set_tooltip_text("后退")
            self.back_btn.connect("clicked", lambda *_: self.webview.go_back())
            header.pack_start(self.back_btn)

            self.reload_btn = Gtk.Button()
            self.reload_btn.add(Gtk.Image.new_from_icon_name(
                "view-refresh-symbolic", Gtk.IconSize.BUTTON))
            self.reload_btn.set_tooltip_text("刷新")
            self.reload_btn.connect("clicked", lambda *_: self.webview.reload())
            header.pack_start(self.reload_btn)

            self.progress = Gtk.ProgressBar(halign=Gtk.Align.FILL,
                                            valign=Gtk.Align.START)
            self.progress.set_show_text(False)
            self.progress.set_no_show_all(True)
            root.pack_start(self.progress, False, False, 0)

            overlay = Gtk.Overlay()
            root.pack_start(overlay, True, True, 0)

            self.webview = webkit.WebView()
            self._configure(webkit)
            overlay.add(self.webview)

            self.error_box = self._build_error()
            self.error_box.set_no_show_all(True)
            overlay.add_overlay(self.error_box)

            self.webview.connect("notify::estimated-load-progress", self._on_progress)
            self.webview.connect("notify::title", self._on_title)
            self.webview.connect("load-changed", self._on_load_changed)
            self.webview.connect("load-failed", self._on_load_failed)

            self.current = url
            self.webview.load_uri(url)

        def _configure(self, webkit_module):
            try:
                os.makedirs(data_dir(), exist_ok=True)
                dm = self.webview.get_context().get_website_data_manager()
                dm.set_base_data_directory(data_dir())
                dm.set_base_cache_directory(os.path.join(data_dir(), "cache"))
            except Exception:
                pass
            s = self.webview.get_settings()
            for setter, value in (
                ("set_enable_javascript", True),
                ("set_enable_dom_paste", True),
                ("set_enable_developer_extras", False),
                ("set_enable_media_capabilities", True),
                ("set_enable_html5_database", True),
                ("set_enable_html5_local_storage", True),
                ("set_enable_offline_web_application_cache", True),
                ("set_media_playback_requires_user_gesture", False),
            ):
                try:
                    getattr(s, setter)(value)
                except Exception:
                    pass
            s.set_user_agent(UA)

        def _build_error(self):
            box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=14)
            box.set_halign(Gtk.Align.CENTER)
            box.set_valign(Gtk.Align.CENTER)
            for side in ("top", "bottom", "start", "end"):
                getattr(box, "set_margin_" + side)(40)
            icon = Gtk.Image.new_from_icon_name("network-offline-symbolic",
                                                Gtk.IconSize.DIALOG)
            icon.set_pixel_size(64)
            box.pack_start(icon, False, False, 0)
            self.error_label = Gtk.Label(label="页面加载失败，请检查网络连接")
            self.error_label.get_style_context().add_class("title-3")
            box.pack_start(self.error_label, False, False, 0)
            retry = Gtk.Button(label="重新加载")
            retry.get_style_context().add_class("suggested-action")
            retry.connect("clicked", self._retry)
            box.pack_start(retry, False, False, 0)
            return box

        def _retry(self, _btn):
            self.error_box.hide()
            self.webview.load_uri(self.current)

        def _on_progress(self, webview, _pspec):
            p = webview.get_estimated_load_progress()
            self.progress.set_fraction(p)
            if p >= 1.0:
                self.progress.hide()
            else:
                self.progress.show_all()

        def _on_title(self, webview, _pspec):
            title = webview.get_title()
            if title:
                self.set_title("%s - %s" % (title, APP_TITLE))

        def _on_load_changed(self, webview, event):
            if event == webkit.LoadEvent.STARTED:
                self.error_box.hide()
            self.back_btn.set_sensitive(webview.can_go_back())

        def _on_load_failed(self, webview, load_event, failing_uri, gerror):
            if load_event != webkit.LoadEvent.COMMITTED and failing_uri != self.current:
                return False
            try:
                if gerror.code in (webkit.NetworkError.CANCELLED,):
                    return False
            except Exception:
                pass
            self.error_label.set_text("页面加载失败：%s" % gerror.message)
            self.error_box.show_all()
            self.progress.hide()
            return True

    class NexoraApp(Gtk.Application):
        def __init__(self):
            super().__init__(application_id=APP_ID)
            self.window = None

        def do_activate(self):
            if self.window is None:
                self.window = NexoraWindow(self)
            self.window.present()

    try:
        app = NexoraApp()
        app.run([])
        state["ok"] = True
    except Exception as exc:
        return False, "GTK/WebKit 初始化失败：%s" % exc
    return state["ok"], ""


# ---------------------------------------------------------------- 体检

def check():
    info = os_release()
    name = info.get("PRETTY_NAME") or "未知发行版"
    webkit, reason = load_webkit()
    browser, kind = find_browser()
    print("Nexora AI Linux 客户端 %s" % APP_VERSION)
    print("系统      : %s" % name)
    print("Python    : %s" % sys.version.split()[0])
    print("图形会话  : %s" % ("有" if has_display() else "无（DISPLAY/WAYLAND_DISPLAY 都为空）"))
    print("WebKit    : %s" % ("可用" if webkit else "不可用 - " + reason))
    print("浏览器兜底: %s" % (("%s (%s)" % (browser, kind)) if browser else "未找到"))
    if not webkit:
        print("\n建议安装依赖：\n  %s" % dep_hint())
    if webkit or browser:
        print("\n结论      : 可以运行（%s 模式）" % ("原生窗口" if webkit else "浏览器应用"))
        return 0
    print("\n结论      : 无法运行，先按上面的命令装依赖，或安装 Chrome/Chromium")
    return 2


def main():
    parser = argparse.ArgumentParser(add_help=True, description="Nexora AI Linux 客户端")
    parser.add_argument("--browser", action="store_true", help="强制浏览器应用模式")
    parser.add_argument("--check", action="store_true", help="只体检，不启动界面")
    parser.add_argument("--url", default=HOME_URL, help="启动时打开的地址")
    parser.add_argument("--version", action="version", version=APP_VERSION)
    args = parser.parse_args()

    if args.check:
        return check()

    if not has_display():
        sys.stderr.write("没有检测到图形会话（DISPLAY / WAYLAND_DISPLAY 均为空）。\n"
                         "如果你在 SSH 里，请在有桌面的机器上运行，或用 nexora --check 看环境。\n")
        return 3

    if not args.browser:
        ok, reason = run_native(args.url)
        if ok:
            return 0
        sys.stderr.write("[i] 原生 WebKit 不可用，改用浏览器应用模式：%s\n" % reason)

    exe, kind = find_browser()
    if not exe:
        sys.stderr.write("没有可用的 WebKit，也没找到 Chrome/Chromium/Edge/Firefox。\n")
        sys.stderr.write("装依赖：%s\n" % dep_hint())
        return 2
    run_browser(args.url, exe, kind)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except BrokenPipeError:
        # nexora --check | head 这类管道被提前关闭时不喷 traceback
        try:
            sys.stdout.close()
        except Exception:
            pass
        sys.exit(0)
    except KeyboardInterrupt:
        sys.exit(130)
