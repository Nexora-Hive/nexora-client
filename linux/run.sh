#!/usr/bin/env bash
# 不安装、直接运行（需已具备 PyGObject/GTK3/WebKit2GTK 系统依赖）
set -euo pipefail
cd "$(dirname "$0")"
exec python3 nexora.py "$@"
