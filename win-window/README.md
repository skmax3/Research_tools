# 窓割り（Windows）

ショートカットキーで、手前のウィンドウを画面の半分・1/3・2/3・1/4 などにぴったり置くアプリ。タスクトレイ（画面右下）に住む。
Mac 版（`mac-window/`）の Windows 版。設定はこの PC の中だけに保存し、外部には何も送らない（インターネットを使うのは、自分で「最新版にアップデート」を押したときだけ）。

- 必要環境: Windows 10 / 11（64ビット）。.NET などの追加インストールは不要（1つの exe）。
- いまの版は **段階 1**（1 つのウィンドウを動かす）。配置パネル・プリセット・AI と並べる（段階 2）、隣へ移る・入れ替え・整理（段階 3）はこれから。

## 入れ方（最初の1回）
1. [最新版のページ](https://github.com/skmax3/Research_tools/releases/tag/madowari-win-latest)を開き、`MadoWariWin.zip` をダウンロードする
2. zip を右クリック →「すべて展開」
3. エクスプローラーのアドレス欄に `%LOCALAPPDATA%\Programs` と入れて Enter。そこに `MadoWariWin` フォルダを作り、`MadoWariWin.exe` を移す
4. `MadoWariWin.exe` をダブルクリックする
   - 「Windows によって PC が保護されました」と出たら、**「詳細情報」→「実行」**を押す（作者の署名をしていないため）
5. 画面右下のトレイに青いアイコンが出る（隠れていたら `^` を押す）。右クリック →「**Windows の起動時に自動で開始**」にチェック

## キー（初期の設定。トレイ →「設定…」で変えられる）
| キー | 動き |
|---|---|
| Ctrl+Alt+Q | 左半分 → 左 2/3 → 左 1/3（押すたびに切り替え） |
| Ctrl+Alt+R | 右半分 → 右 2/3 → 右 1/3 |
| Ctrl+Alt+D / F / G | 左・中央・右の 1/3（もう一度で上 → 下） |
| Ctrl+Alt+E / T | 左 2/3・右 2/3 |
| Ctrl+Alt+C | 中央 1/2 → 中央に大きく |
| Ctrl+Alt+X | 画面いっぱい |
| Ctrl+Alt+U / I / J / K | 左上・右上・左下・右下の 1/4 |
| Ctrl+Alt+↑ / ↓ | 今の列の上半分・下半分（もう一度で横幅いっぱい） |
| Ctrl+Alt+B | 隣の画面へ移す（同じ割合で。順番に回る） |
| Ctrl+Alt+Z | 元に戻す |

- 動かすのは、いま手前のウィンドウ。ウィンドウは今いる画面の中で並ぶ。
- **動かさないもの**: Macro Deck、Rainmeter、最小化したもの、ツールウィンドウ、タイトルのないもの。
- **管理者として動いているアプリ**は、Windows の決まりで動かせない（通知が出る）。
- Ctrl+Alt+←→・1〜3 は Komorebi が使うので、窓割りでは使わない。Komorebi の「整列のオン・オフ」は Ctrl+Alt+T から **Ctrl+Alt+Shift+T** に移した（`%USERPROFILE%\.config\whkdrc`）。
- このあと足すキー: プリセット **Alt+Shift+1〜9**、入れ替え **Alt+Shift+S**（Ctrl+Alt+S はクリップ棚が使うため）。

## ほかのアプリ・ボタンから呼ぶ（Logi Options+・Macro Deck）
`madowari://run/<id>` で呼べる（Mac 版と同じ id）。アプリを起動すると自動で登録される。対象は、直前に使っていたウィンドウ。

| id | 動き |
|---|---|
| `left` / `right` | 左半分・右半分（くり返しで切り替え） |
| `third-left` / `third-center` / `third-right` | 1/3 |
| `two-left` / `two-right` | 2/3 |
| `center` / `maximize` | 中央・画面いっぱい |
| `top-left` / `top-right` / `bottom-left` / `bottom-right` | 1/4 |
| `up` / `down` | 上半分・下半分 |
| `display-right` / `display-left` | 隣の画面へ |
| `undo` | 元に戻す |

試し方（PowerShell）:

```powershell
Start-Process "madowari://run/left"
```

## 困ったとき
- キーが効かない: ほかのアプリが使っていると、起動時に通知が出る。トレイ →「設定…」で別のキーにする。
- 様子は `%APPDATA%\MadoWariWin\log.txt`、設定は `%APPDATA%\MadoWariWin\config.json`。
- 更新: トレイの右クリック →「最新版にアップデート」。
