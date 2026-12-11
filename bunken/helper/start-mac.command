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
# 自動起動（install-mac.command）にしてあれば、もう裏で動いている
if [ -f "$HOME/Library/LaunchAgents/io.github.skmax3.bunken-helper.plist" ]; then
  echo "✅ 中継は自動起動で、もう裏で動いています（このウィンドウは閉じてかまいません）。"
  echo "   更新はブラウザの文献管理 →「⚙︎ 設定」→「中継を最新版にする」から。"
  echo "   自動起動をやめるときは uninstall-mac.command をダブルクリック。"
  exit 0
fi
# 中継が動いている間は Mac をスリープさせない（家から頼まれたときに受け取れるように）。画面は消えてよい
exec caffeinate -is python3 bunken-helper.py
