#!/bin/sh
# 文献管理 × Claude Code 中継を「自動起動」にする（Finder で 1 回だけダブルクリック）。
# これ以後、中継は Mac を起動するたびに裏で自動で動き（ターミナルのウィンドウは出ない）、
# 更新・再起動はブラウザの文献管理「⚙︎ 設定」→「中継を最新版にする」からできる。
# やめるときは同じフォルダの uninstall-mac.command をダブルクリック。
cd "$(dirname "$0")" || exit 1
LABEL="io.github.skmax3.bunken-helper"
APP="$HOME/.bunken-helper/app"
PLIST="$HOME/Library/LaunchAgents/$LABEL.plist"
PORT=8789
PATH="$HOME/.local/bin:$HOME/.claude/local:/opt/homebrew/bin:/usr/local/bin:$PATH"
export PATH

echo "──────────────────────────────────────────"
echo " 文献管理の中継を「自動起動」にします"
echo "──────────────────────────────────────────"
PY="$(command -v python3)"
if [ -z "$PY" ] || ! "$PY" -c 'import sys; sys.exit(0 if sys.version_info >= (3, 8) else 1)' 2>/dev/null; then
  echo "❌ python3 がありません。ターミナルで  xcode-select --install  を実行してから、もう一度開いてください。"
  read -r _; exit 1
fi
if ! command -v claude >/dev/null 2>&1; then
  echo "⚠️ claude コマンドが見つかりません。Claude Code を入れて、ターミナルで claude を一度起動してログインしてください（そのあとでも中継は使えます）。"
fi

# 1. 中継のプログラムを ~/.bunken-helper/app に写す（書類フォルダの外に置くと、裏で動かしても Mac に止められない）
mkdir -p "$APP" "$HOME/Library/LaunchAgents" || exit 1
cp bunken-helper.py "$APP/bunken-helper.py" || { echo "❌ コピーできませんでした"; read -r _; exit 1; }

# 2. ターミナルで動いている中継があれば止める（同じポートを使うため）
if curl -s -m 2 "http://127.0.0.1:$PORT/status" 2>/dev/null | grep -q bunken-helper; then
  launchctl bootout "gui/$(id -u)/$LABEL" 2>/dev/null
  for pid in $(lsof -ti "tcp:$PORT" -sTCP:LISTEN 2>/dev/null); do kill "$pid" 2>/dev/null; done
  echo "・動いていた中継を止めました（ターミナルのウィンドウがあれば閉じてかまいません）"
  sleep 1
fi

# 3. 自動起動の登録（ログインしたら起動・止まったら起動し直す・動いている間はスリープしない）
cat > "$PLIST" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key><string>$LABEL</string>
  <key>ProgramArguments</key>
  <array>
    <string>/usr/bin/caffeinate</string><string>-is</string>
    <string>$PY</string><string>$APP/bunken-helper.py</string>
  </array>
  <key>WorkingDirectory</key><string>$APP</string>
  <key>EnvironmentVariables</key>
  <dict>
    <key>PATH</key><string>$PATH</string>
    <key>BUNKEN_SERVICE</key><string>1</string>
    <key>PYTHONUNBUFFERED</key><string>1</string>
  </dict>
  <key>RunAtLoad</key><true/>
  <key>KeepAlive</key><true/>
  <key>ThrottleInterval</key><integer>3</integer>
  <key>StandardOutPath</key><string>$HOME/.bunken-helper/helper.log</string>
  <key>StandardErrorPath</key><string>$HOME/.bunken-helper/helper.log</string>
</dict>
</plist>
EOF
launchctl bootout "gui/$(id -u)/$LABEL" 2>/dev/null
if ! launchctl bootstrap "gui/$(id -u)" "$PLIST"; then
  echo "❌ 自動起動の登録に失敗しました。もう一度ダブルクリックしてみてください。"
  read -r _; exit 1
fi

# 4. 起動したか確かめる
ok=""
for _ in 1 2 3 4 5 6 7 8 9 10; do
  sleep 1
  if curl -s -m 2 "http://127.0.0.1:$PORT/status" 2>/dev/null | grep -q bunken-helper; then ok=1; break; fi
done
TOKEN="$(cat "$HOME/.bunken-helper/token" 2>/dev/null)"
echo ""
if [ -n "$ok" ]; then
  echo "✅ 中継が自動で動くようになりました。"
  echo "   Mac を起動し直しても、自動で動きます（ターミナルを開いておく必要はありません）。"
  echo "   更新はブラウザの文献管理 →「⚙︎ 設定」→「中継を最新版にする」から。"
else
  echo "⚠️ 登録はしましたが、まだ中継の返事がありません。少し待ってからブラウザで「つながるか試す」を押してください。"
  echo "   うまくいかないときは ~/.bunken-helper/helper.log の中身を見てください。"
fi
echo ""
echo " 合言葉: $TOKEN"
echo "   （前と同じです。まだなら文献管理の「⚙︎ 設定」→「Claude Code」に入れてください。クリップボードにもコピーしました）"
printf %s "$TOKEN" | pbcopy 2>/dev/null
echo ""
echo "macOS が「バックグラウンド項目が追加されました」と知らせることがあります。中継なので、そのままで大丈夫です。"
echo "このウィンドウは閉じてかまいません。"
