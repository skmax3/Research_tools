# 研究ツール集（research_tools）

FWR 研究で使う小さなWebツールをまとめたリポジトリです。ブラウザだけで動き、スマホのホーム画面にアプリとして追加できます。

**公開ページ:** https://skmax3.github.io/Research_tools/ （GitHub Pages を有効にした後）

| ツール | フォルダ | 説明 |
|---|---|---|
| 写真寸法メモ | [`photo-memo/`](photo-memo/) | 写真に矢印・寸法線・コメント・番号を書き込み、画像として書き出す |
| Macへ送る | [`clip-send/`](clip-send/) | iPhone の写真・スクショ・テキストを、端末で暗号化して Mac のクリップ棚へ送る（AirDrop の代わり。すべての端末の履歴を色ラベルつきで見られる。動画は、送る前に iPhone の中で、画質を保ったまま自動で軽くする（解像度・コマ数・向き・音声はそのまま。HDR・10bit は、そのまま送る。「元のまま」にすると変換しない。iOS 16.4 以降）。中継サーバーは [`clip-relay/`](clip-relay/)） |
| 文献管理 | [`bunken/`](bunken/) | 卒論用の文献管理。DOI・BibTeX・PDF フォルダから登録し、状態・タグ・メモで整理、BibTeX（LaTeX）と参考文献リストに書き出す。PDF の横で Claude が翻訳・要約・質問に答える読む画面つき（手元の Claude Code を使えば追加料金なし）。自分の非公開 GitHub リポジトリで、どの端末からでも同じ論文を読め、家から大学の Mac の Claude Code にも頼める。Claude が作る概要カードと Notion 風のジャンル（表・ボード）、DeepL ですぐ訳す機能、形を崩さず PDF を日本語にする機能（DeepL＋Claude）、訳すたびに増える用語帳つき |
| クリップボード | [`clipboard/`](clipboard/) | テキスト・画像・ファイルをためて、順番を決めてコピー・番号付き保存。表→Markdown/LaTeX変換や記号パレットも |

### Mac アプリ（Xcode でビルドして使う）

| アプリ | フォルダ | 説明 |
|---|---|---|
| クリップ棚（Android） | [`android-clipboard/`](android-clipboard/) | バックグラウンドで待ち続けて、Mac・iPhone・Windows から届いたものをクリップボードに入れる。共有メニュー・クイック設定のタイルで送る。タイルから履歴パネルも開ける。[最新版](https://github.com/skmax3/Research_tools/releases/tag/clipshelf-android-latest) |
| クリップ棚（Windows） | [`win-clipboard/`](win-clipboard/) | タスクトレイに住んで、Mac・iPhone・Android とクリップボードをやり取り（Alt+Shift+X で Mac と同じ履歴パネル、Ctrl+Alt+S で送信、届いたら Ctrl+V で貼れる）。[最新版](https://github.com/skmax3/Research_tools/releases/tag/clipshelf-win-latest) |
| 窓割り（Windows） | [`win-window/`](win-window/) | タスクトレイに住んで、Ctrl+Alt＋左手のキーで手前のウィンドウを 1/2・1/3・2/3・1/4 に置く。配置パネル、Alt+Shift+1〜9 の配置プリセット、AI（Claude）と並べる。`madowari://` で Logi Options+・Macro Deck からも呼べる。[最新版](https://github.com/skmax3/Research_tools/releases/tag/madowari-win-latest) |
| クリップ棚 | [`mac-clipboard/`](mac-clipboard/) | ⌘C を自動記録し、⇧⌘X で画面下から履歴を出して貼り付け |
| 窓割り | [`mac-window/`](mac-window/) | 4K モニター向けのウィンドウ配置。⌃⌥A で作業中のウィンドウの横に AI を出す、⌃⌥1〜9 で「AI＋執筆＋PDF」などを一発で並べる |

### Windows 用（ダブルクリックで使う）

| ツール | フォルダ | 説明 |
|---|---|---|
| 画面切り替え | [`win-display-switch/`](win-display-switch/) | PC と Mac で 2 台のモニター（4K・FHD）を入れ替える `.bat`。4K でゲーム ⇄ Mac 作業 |

今後の予定は [ROADMAP.md](ROADMAP.md) を参照。

---

## はじめての設定：GitHub Pages を有効にする（最初の1回だけ）
1. このリポジトリのページ（https://github.com/skmax3/Research_tools ）を開く
2. 上のタブの **Settings**（歯車）を押す（スマホでは横スクロール or「…」の中）
3. メニューの **Pages** を押す
4. 「Build and deployment」で **Source: Deploy from a branch**、**Branch: main / (root)** を選んで **Save**
5. 数分後、ページ上部に公開URLが表示される

## スマホのホーム画面に追加する
1. Safari で `https://skmax3.github.io/Research_tools/photo-memo/` を開く
2. 共有ボタン（□に↑）→ **ホーム画面に追加**
3. 以後はアイコンから起動（一度開けばオフラインでも起動できる）

## Mac で使う
- Safari で公開URLを開き、メニューの **ファイル → Dockに追加** でアプリのように使える
- ネットなしで使いたい場合は、各フォルダの `index.html` をダウンロードしてダブルクリックでもOK

## ツールを増やす・直すとき（Claude Code）
1. Claude Code で新しいセッションを始めるとき、リポジトリに **skmax3/Research_tools** を選ぶ
2. 「◯◯するツールを作って」「写真寸法メモの△△を直して」と頼む
3. Claude が作業用ブランチに保存し、頼めば **プルリクエスト**（変更の提案）を作る
4. GitHub で **Pull requests** タブ → その提案を開く → **Merge pull request** → **Confirm merge**
5. 数分で公開ページに反映される（ホーム画面のアプリは次回起動時に最新になる）

## 用語メモ
- **リポジトリ**: プロジェクトのフォルダ＋変更履歴。ここでは「研究ツール集」1つにまとめている
- **ブランチ**: 本流（main）と別に作業する枝。公開されるのは main だけ
- **プルリクエスト**: ブランチの変更を main に取り込む提案。マージ＝取り込み実行
- **push**: 変更を GitHub に送ること。Claude Code のクラウド環境は使い終わると消えるので push が必須
