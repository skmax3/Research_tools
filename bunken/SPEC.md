# 文献管理（bunken）仕様メモ

卒論に向けて、読んだ論文・引用する論文を管理する。Zotero ほど大きくなく、FWR 研究で必要なことだけ。

## やること（MVP）
- 追加: DOI（Crossref から書誌情報を取得）／BibTeX 貼り付け・.bib ファイル／PDF ファイル／手入力
- 論文フォルダをつなぐ（Mac の Chrome・Edge。File System Access API）
  - PDF はフォルダに置いたまま。アプリは「フォルダ内の相対パス」だけ覚える
  - サブフォルダ名をタグにする。PDF の中（圧縮されていない部分）から DOI を探し、見つかれば Crossref で書誌情報を取得（確認してから）
  - 一覧（メモ・タグなど）をフォルダ内の `bunken-library.json` に保存・読み込み（自動保存も可）。
    フォルダを iCloud Drive / Google ドライブに置けば、論文や研究データを GitHub に入れずに別の端末と共有できる
- Safari・iPhone はフォルダをつなげないので、PDF をアプリ内（IndexedDB）に取り込む
- 文献ごと: 状態（未読／読んでる／読んだ／引用する）、重要度（★1〜3）、タグ、要点メモ、卒論での使いどころ、その他メモ
- 検索・状態・タグで絞り込み、並べ替え
- 書き出し: BibTeX（.bib）、参考文献リスト（機械学会論文集に近い形）、JSON バックアップ／読み込み（id と更新日時で統合）

## 読む画面（Claude で翻訳・要約）
- 一覧の「📖 読む」／編集画面の「📖 読む（翻訳・要約）」で開く。左に PDF（ブラウザの PDF ビューア、`#page=N` でページ移動）、右に Claude の欄。
  スマホ幅では「PDF / Claude」を切り替える。← → でページ移動、Esc で一覧へ。前回のページを覚えていて、一覧に「📖 読む p.5」と出る。
- ページ訳: そのページを訳す。「ページを変えたら自動で訳す」をオンにすると、開いたページを訳し、次のページも先に訳しておく。
- 要約: 決まった見出し（ひとことで／目的／方法／結果／結論／FWR との関係／押さえる図・式）でまとめる。「要点メモに入れる」で「ひとことで」を要点メモへ。
- 質問: 論文について会話する（文献ごとに履歴を保存）。⌘/Ctrl+Enter で送信。
- 貼って訳す: PDF で選んでコピーした文を貼ると訳す（PDF は送らないので安い）。
- 結果（ページ訳・要約・会話）は文献データの `ai` に保存し、バックアップ・`bunken-library.json` にも入る。同じページを2回頼まない。
- 設定（⚙︎ Claude）: API キー、モデル（既定 Claude Opus 5.5／Sonnet 5.5／Haiku 5.5）、用語集（「原語 = 訳語」、FWR 用の初期値あり）、文体、使った金額の合計（概算・1ドル150円）。

### Claude API の使い方（実装メモ）
- ブラウザから `https://api.anthropic.com/v1/messages` を直接呼ぶ（ビルドなし・SDK なしのため HTTP。ヘッダー `anthropic-dangerous-direct-browser-access: true`、`anthropic-version: 2026-10-21`）。
- PDF は base64 の `document` ブロックで最初のユーザーメッセージの先頭に置き、`cache_control: ephemeral` を付ける → 2回目以降（別ページの訳・要約・質問）は PDF の読み込みがキャッシュから読まれて安い。
- ストリーミング（SSE）で少しずつ表示。thinking ブロックは表示しない。`effort` は訳 `low`、要約・質問 `medium`。
- Opus・Sonnet では、断られたときに別モデルで続ける `fallbacks: "default"`（beta `server-side-fallback-2026-07-01`）を付ける。400 で拒否されたら付けずに再送。
- PDF は約 24MB まで（リクエスト 32MB 上限・base64 で 4/3 倍）。ページ数は PDF 内の `/Type /Pages … /Count N` から推定（取れなければ「?」）。

## Windows
- Windows の Chrome / Edge でそのまま使える（フォルダ接続も可）。Edge なら「…」→「アプリ」→「このサイトをアプリとしてインストール」で、スタートメニューから開けるアプリになる。
- 日本語フォントに Yu Gothic UI / Meiryo を指定。ショートカット表示は Ctrl。
- OneDrive の「クラウドにだけある」PDF は読めないことがある → 「常にこのデバイス上に保持」にするよう案内を出す。
- 起動時、Chrome / Edge でフォルダの許可が残っていれば（「毎回許可する」を選んだ場合）、自動で新しい PDF を探す。

## 外部への送信
- 「DOI で追加」「取得」ボタン、PDF から DOI を見つけたときの確認後だけ、**DOI の文字列だけ**を `api.crossref.org` に送る。
- 読む画面でボタンを押したとき（自動訳オンならページを変えたとき）だけ、**その論文の PDF と質問**を Claude API に送る（ユーザー自身の API キー。料金はユーザーの Console アカウントに請求）。メモ・タグ・ほかの論文は送らない。
  - ルート `CLAUDE.md` の「ツールはデータを外部送信しない」への例外にあたる。ルールへの追記はユーザーの判断待ち。
- API キーはこの端末の IndexedDB に保存（同じ github.io の他のツールと同じ保存場所なので、自分のツールだけを置く前提）。
- Service Worker は同じサイトのファイルだけキャッシュする（Crossref の応答は保存しない）。

## 保存場所
- IndexedDB `bunken`: `kv`（papers 配列・つないだフォルダのハンドル・表示設定）、`files`（アプリ内に取り込んだ PDF）
- データ形式: `{id, type, title, authors[「姓, 名」], year, journal, volume, number, pages, doi, url, tags[], status, stars, summary, usage, note, key, file:{kind:'dir'|'app', path?, name}, added, updated, ai:{summary, pages:{ページ番号: 訳}, chat:[{role,text}]}, lastPage, opened}`

## 実機でのみ確認できること
- Mac の Chrome でフォルダを選ぶ → 許可 → PDF の取り込み、再起動後に PDF を開くときの許可の出方
- iCloud Drive 上のフォルダで（ダウンロードされていない PDF の扱い）
- Crossref からの取得（このクラウド環境からは接続できず、テストは偽の応答で行った）
- Claude API への実際の接続・訳の質・料金（テストは偽の応答。PDF ビューアのページ移動 `#page=N` も実機の Chrome / Safari で確認）
- Windows（Chrome / Edge）・OneDrive 上のフォルダ
- iPhone で PDF を取り込んで開く

## 今後の候補
- ユーザーの論文フォルダで試して、ファイル名・DOI の拾い方を調整
- PDF のタイトルを XMP メタデータから読む
- 本文での引用番号の管理（Word 用）、研究室指定の参考文献形式
- 重複の統合画面
