#!/bin/sh
# 文献管理 × Claude Code 中継を起動する（Finder でダブルクリック）。
# 使っている間はターミナルのウィンドウを開いたままにする。
cd "$(dirname "$0")" || exit 1
# Claude Code の置き場所（ネイティブ版・Homebrew）を探せるように
PATH="$HOME/.local/bin:$HOME/.claude/local:/opt/homebrew/bin:/usr/local/bin:$PATH"
export PATH
if ! command -v python3 >/dev/null 2>&1; then
  echo "❌ python3 がありません。ターミナルで  xcode-select --install  を実行してから、もう一度開いてください。"
  exit 1
fi
# 中継が動いている間は Mac をスリープさせない（家から頼まれたときに受け取れるように）。画面は消えてよい
exec caffeinate -is python3 bunken-helper.py
