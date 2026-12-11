#!/bin/sh
# 文献管理の中継の「自動起動」をやめる（ダブルクリック）。
# 論文の PDF・合言葉・DeepL のキー（~/.bunken-helper）は消さない。また使うときは install-mac.command か start-mac.command。
LABEL="io.github.skmax3.bunken-helper"
launchctl bootout "gui/$(id -u)/$LABEL" 2>/dev/null
rm -f "$HOME/Library/LaunchAgents/$LABEL.plist"
rm -rf "$HOME/.bunken-helper/app"
echo "✅ 中継の自動起動をやめました（中継は止まりました）。このウィンドウは閉じてかまいません。"
