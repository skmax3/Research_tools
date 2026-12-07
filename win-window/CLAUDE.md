# 窓割り（win-window）の開発メモ

Mac 版 `mac-window/` の Windows 版。使い方は README.md。C#（.NET 8、Windows Forms）、NuGet なし。返答・UI・コメントは日本語。

## ビルドと確認
- ユーザーの Windows PC では .NET 8 SDK が使える。push の前に手元で確かめる:
  `dotnet run --project win-window.Tests -c Release` と `dotnet build win-window/MadoWariWin.csproj -c Release`
- GitHub Actions（`.github/workflows/win-window.yml`）が同じことを行い、main に入るとリリース `madowari-win-latest` を作り直す。
- 計算は、画面に触らないファイル（`Geometry` `Presets` `Layouts` `KeyCombo` `Shortcuts` `MadoWariUrl` `WindowRule` `Plan`）に置いてテストする。数値は Mac 版 `Tests/main.swift` と同じ。
- リポジトリは同期フォルダ（OneDrive など）の外に置く。

## ファイルの役割
| ファイル | 役割 |
|---|---|
| `Program.cs` | 二重起動の防止、2 つ目の起動の引数を動いているほうへ伝える |
| `TrayApp.cs` | トレイ、操作の呼び出し、`madowari://`、自動開始 |
| `HotKeys.cs` | RegisterHotKey。`Shortcut.Ready` の操作だけ登録する |
| `WindowMover.cs` | ショートカットの操作（場所へ・上下・画面移動・元に戻す） |
| `Arranger.cs` | まとめて並べる（プリセット・AI・パネル）、最小サイズの並び直し、今の配置の読み取り |
| `Plan.cs` | どのウィンドウをどの枠に入れるか（画面に触らない） |
| `AppLauncher.cs` | アプリの起動方法を覚えて起動する |
| `PanelForm.cs` | 配置パネル |
| `Windows.cs` / `Win32.cs` | ウィンドウと画面の読み書き、直前の前面ウィンドウの記録 |
| `SettingsForm.cs` / `SettingsPages.cs` / `Toast.cs` | 設定の窓、場所の名前の一瞬表示 |
| `Config.cs` / `Updater.cs` | 設定の保存とログ、自動更新 |

## 注意
- 座標は物理ピクセル（Per-Monitor DPI v2）。すき間は画面の拡大率を掛ける。
- ウィンドウは見た目の枠（`DWMWA_EXTENDED_FRAME_BOUNDS`）で合わせる。拡大率の違う画面へ移ると 1 回ではずれるので、2 回合わせる。
- `Shortcut.id` は `madowari://run/<id>` の公開名。変えない。
- この PC は Komorebi（自動整列はオフ、画面ごとのワークスペース）と併用。whkd は Ctrl+Alt+←→・1〜3、Ctrl+Alt+Shift+1〜3・T、Ctrl+Alt+P を使う。whkd はキーを横取りするので、登録に成功しても効かないことがある。
- クリップ棚（win-clipboard）は Ctrl+Alt+S と Alt+Shift+X を使う。
- モニターは 3 枚。Dell 4K が作業用で、ほかの 2 枚は常時表示のダッシュボード。窓割りから勝手にそこへ並べない。

## 段階
- 段階 1（済）: 1 つのウィンドウを動かす・画面移動・元に戻す・場所の名前・設定・`madowari://`・自動開始
- 段階 2（済・ユーザーの確認待ち）: 配置パネル、プリセット（Alt+Shift+1〜9）、AI と並べる（初期は Claude デスクトップ）、最小サイズ対応（`Fit.Refit`）。並べる画面の設定（初期はマウスのある画面。プリセットは一番大きい画面）
- 段階 3: 隣のウィンドウへ移る・入れ替え（Alt+Shift+S）、この画面を整理（手前の数個だけ残して最小化）、まとめて元に戻す
- 作らない: ステージマネージャ、デスクトップの切り替え、タブにまとめる、境目でカーソルを止める

各段階の終わりで止まり、ユーザーが実機で試してから次へ進む。
