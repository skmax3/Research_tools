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

- PDF のファイル名が「2013_Lentink_題名.pdf」「Guo_2012_題名.pdf」の形なら、年・著者・題名を読み取る（DOI があれば Crossref の情報で上書きできる）。前の版で取り込んだ文献も起動時に直す。

## どんな論文か分かるように（概要カード・ジャンル）
- **概要カード**: Claude が PDF を読み、`card = {one（どんな論文か 2 文）, keywords[], method, result, fwr（FWR・卒論との関係）, at}` を作る。ジャンル・研究の種類（`kind`）・アブストラクト原文（`abstract`）と訳（`absJa`）も、空なら埋める。JSON で返させて読む。
  - 編集画面の「Claude で概要カードを作る」、一覧の上の「📝 概要カードをまとめて作る（N 本）」（PDF があってカードがないものを 1 本ずつ。押すと止める）。読む画面を開かずに、その論文の PDF で頼む（`withPaper`）。
  - 一覧（カード）に「どんな論文か」・ジャンル・種類・キーワード、編集画面に方法・結果・FWR との関係・アブストラクト（原文と訳を並べる）。
  - Crossref にアブストラクトがあれば、DOI で取得したときに `abstract` に入れる。「アブストラクトを訳す」は DeepL など（下）で訳す。
- **ジャンル**（Notion のセレクト風、1 本に 1 つ）: 初期値は FWR 研究向けの 10 個。「🏷 ジャンル」で追加・名前・色（9 色）・順番・削除。名前を変えると文献にも反映。一覧 `genres` と更新時刻 `genresAt` は IndexedDB `kv.genres` に置き、同期では新しい方を採用。
- **見せ方**: カード／表（タイトル・どんな論文か・ジャンル・種類・年・著者・状態・★）／ジャンル別（かんばん。ドラッグでジャンルを変える）。ジャンルで絞り込み、「ジャンル順」の並べ方。

## かんたん翻訳（Claude を呼ばずにすぐ訳す）
- 読む画面の「すぐ訳す」タブ: 「📋 コピーした文を訳す」（クリップボードを読む）か、貼ると訳す。段落（長いものは文の切れ目で 700 字ほど）ごとに原文と訳を並べる。行末の改行はつなぐ（ハイフンは残す）。Claude で訳す（用語メモつき）ボタンも残す。
- 使う翻訳（⚙︎ 設定「かんたん翻訳」）: 自動（この端末の中継の DeepL → ブラウザ内蔵の翻訳（`Translator` API、使える状態のときだけ。答えが遅ければ 3 秒で見切る）→ 論文倉庫経由で大学の Mac の DeepL → DeepL のサイトを開くリンク）／DeepL／ブラウザ／DeepL のサイト。
- **DeepL の API はブラウザから直接呼べない（CORS で止める仕様）** ので、中継が代わりに呼ぶ。キーは中継の PC の `~/.bunken-helper/deepl.json` にだけ保存（ブラウザ・論文倉庫には置かない）。キーの末尾が `:fx` なら Free（`api-free.deepl.com`）。
  - 中継: `POST /deepl/key`（保存し `/v2/usage` で確かめる）、`/deepl/usage`、`/deepl/text`（`/v2/translate`、EN→JA）、`/deepl/doc`（`/v2/document` → 状態を見て → `/result`。訳した PDF を返す）。`GET /status?quick=1` は claude のバージョンを調べずに速く返す（`deepl: true/false` つき）。
  - 用語集（「原語 = 訳語」）は DeepL の用語集（`/v2/glossaries`）にして使う。内容が同じなら作り直さない。
  - 遠隔の依頼: `jobs/<id>.json` の `type` が `deepl`（`texts` → `{texts}`）、`deepl-doc`（訳した PDF を倉庫の `pdfs/<hash>-ja.pdf` に置く）。
- **PDF まるごと DeepL で訳す**（ページ訳タブ）: レイアウトそのままの日本語 PDF。端末内（`files` の `ja:<hash>`）に保存し、`p.ja = {hash, at, up}`。読む画面の上の「原文／訳（DeepL）」で切り替え（同じページ）。同期で倉庫にも置く。DeepL は 1 本を最低 5 万字と数えるので、無料枠（月 50 万字）では月 10 本ほど。

## 🇯🇵 PDF を日本語に（DeepL＋Claude、形を崩さない）
- 読む画面の「ページ訳」タブの「🇯🇵 PDF を日本語に（DeepL＋Claude）」。図・式・ページの形はそのままで、文だけを日本語に置きかえた PDF を作る。結果は `p.ja = {hash, at, up, by: 'pdfja'}`（`hash` は作った PDF の SHA-256 先頭 24 桁、端末内 `files` の `ja:<hash>`、倉庫の `pdfs/<hash>-ja.pdf`）。上の「原文／日本語」で切り替え。
- 仕組み（`pdfja.js`。外部ライブラリなし・ブラウザでも Node でも動く）:
  1. **読む**: PDF を自前で読む（xref／オブジェクトストリーム／Flate・LZW など／暗号 RC4・AES-128・AES-256 の空パスワード）。フォント（ToUnicode・Encoding/Differences・字形名・幅）を解釈し、1 字ずつの位置・大きさ・フォントを出す。フォームの BBox や `re W n` の外の字（見えない字）は除く。
  2. **まとめる**: 字 → 行 → 段落。段の切れ目（多くの行で同じ位置にある広いすき間）で分け、字下げ・短い行で段落を分ける。表や記号表は 1 行ずつ訳す。
  3. **見分ける**: 本文・見出し・題名・図表の説明・図の中の文字（小さい字）・訳さないもの（参考文献の後・数式が多いもの・毎ページのヘッダー／フッター・メールや DOI・著者名など題名以外の大きな字）。
  4. **訳す**: 本文は **DeepL**（`tag_handling: xml`）。文中の数式（数式用フォント）と上付き・下付きは `<m i="3"/>` の印にして送り、訳のあとで元のフォントのまま描き直す。DeepL の用語集 = ⚙︎ 設定の用語集＋📖 用語帳。
  5. **Claude（1 回だけ・少ないトークン）**: ①用語帳にない専門用語の**候補**（手元で数えた 2〜3 語の語句・略語など最大 80 個。本文は送らない）から専門用語を選んで訳す → 用語帳に足す ②画像の図（最大 10 枚・長い辺 1000px に縮める）の中の英語を、位置（0〜1000）つきで読む → 白い四角で隠して日本語を書く。線で描いた図の文字は DeepL が訳す。Claude Code（中継・遠隔）と API キーで使える（claude.ai に手で渡す設定では省く）。
  6. **書く**: 消す字は内容ストリームの `TJ` の中で同じ幅の空き（数値）に置きかえ、ほかの字の位置は動かさない。日本語は埋め込まないフォント（本文 `HeiseiMin-W3`、見出し・図の文字 `HeiseiKakuGo-W5`、`UniJIS-UCS2-HW-H`）で、元の段落の枠に入るように字の大きさを調整（下に余白があれば 3 行ぶんまではみ出してよい）。禁則（行頭の「、。）」など・行末の「（」）と両端そろえ。PDF は暗号を外して全部書き直す（新しい内容は自前の deflate で圧縮）。
- 中継 v4: `/deepl/text` は `tags`（数式の印を残す）と、多い文を 50 文・3 万字ずつに分けて送る。用語集を作り直すときは古いものを消す。`/ask`・遠隔の依頼は `images: [{data: base64, type}]` を受け取り、作業フォルダに `img-<hash>.png|jpg` として置いて Claude Code に Read で見せ、終わったら消す。
- 中継 v5: DeepL が 429・5xx を返したら 2・4・8 秒待って送り直す。4000 か所・40 万字を超えたら切らずにエラー。用語集は 1 つずつ作り（ロック）、作れないときは前に作った `bunken-` の用語集を片づけてもう一度。それでもだめなら用語集なしで訳して `glossError` を返す（アプリはその訳を使い回し用に覚えない）。遠隔の結果に `v`（中継の版）を書き、依頼の `min` より古い中継なら断る（アプリは図・数式の印つきの依頼に `min: 4` をつけ、古い中継の答えは使わない）。
- PDF の日本語化: 複数か所で使われるフォーム（XObject）の中の文字は消さずに英語のまま残す。文字を消すのは日本語を描けたところだけ。回転・裏返しで置かれた画像は図の中の字の位置合わせをしない。
- 用語帳の同期: 「出てきた論文」はいつも足し合わせる。訳・覚えた・消した は `at`（編集した時刻）が新しいほうを使う。論文を足すだけでは `at` を進めない。
- 読む順は段組みを考える（段をまたぐ段落で区切り、その間は左の段 → 右の段）。「References」より後ろを英語のまま残す判定もこの順で行う。題名は 1 ページ目の大きな字のうち「字の大きさ × 語数」が最大の段落。
- 回った字（グラフの縦軸の名前など）も、字の向きにそろえた座標で 1 行にまとめて訳し、同じ向きで描く。3 ページ以上に同じ文が出る余白の縦書き（雑誌名・原稿の印）は英語のまま。
- 訳の使い回し: 文ごとの訳を端末内（`kv` の `jatr:<PDF の hash>`、そのとき使った用語集も）に覚え、作り直すときは DeepL に送らない。用語集で訳が変わった語・消えた語を含む文だけ訳し直す。
- 字数の目安: 本文 1 本 2〜8 万字（参考文献は除く）。DeepL Free は月 50 万字。

## 📖 用語帳
- `vocab: [{en, ja, papers: [文献 id], at, added, by: 'claude'|'me', known, del?}]`（`kv` の `vocab`、倉庫の `library.json` の `vocab` で同期。語ごとに新しい `at` が勝つ。消したものは `del: true` で残す）。
- 「PDF を日本語に」のたびに Claude が選んだ専門用語が増え、用語帳にある語がその論文に出てきたら「出てきた論文」に足す。用語帳にある語は次から Claude に聞かない（使うほどトークンが減る）。
- 画面: さがす・並べ替え（よく出る順・新しい順・ABC）・まだ覚えていないものだけ・訳の手直し（次から DeepL もその訳）・追加・削除・CSV 保存・🎴 カードで覚える（覚えていない語から、よく出る順に 30 語）。

## 読む画面（Claude で翻訳・要約）
- 一覧の「📖 読む」／編集画面の「📖 読む（翻訳・要約）」で開く。左に PDF（ブラウザの PDF ビューア、`#page=N` でページ移動）、右に Claude の欄。
  スマホ幅では「PDF / Claude」を切り替える。← → でページ移動、Esc で一覧へ。前回のページを覚えていて、一覧に「📖 読む p.5」と出る。
- ページ訳: そのページを訳す。「ページを変えたら自動で訳す」をオンにすると、開いたページを訳し、次のページも先に訳しておく。
- 要約: 決まった見出し（ひとことで／目的／方法／結果／結論／FWR との関係／押さえる図・式）でまとめる。「要点メモに入れる」で「ひとことで」を要点メモへ。
- 質問: 論文について会話する（文献ごとに履歴を保存）。⌘/Ctrl+Enter で送信。
- 貼って訳す: PDF で選んでコピーした文を貼ると訳す（PDF は送らないので安い）。
- 結果（ページ訳・要約・会話）は文献データの `ai` に保存し、バックアップ・`bunken-library.json` にも入る。同じページを2回頼まない。
- 設定（⚙︎ 設定）で「どの Claude を使うか」を選ぶ。用語集（「原語 = 訳語」、FWR 用の初期値あり）・文体は共通。
  1. **Claude Code（この PC）**（既定・追加料金なし）: PC で中継 `helper/` を起動し、その PC の Claude Code（サブスクリプションでログイン）に頼む。自動訳も使える。
  2. **claude.ai に手で渡す**（追加料金なし・準備不要・iPhone 可）: 依頼文（ルール・用語集つき）をコピーして claude.ai を開く → PDF をドラッグして送信 → 返事を貼り戻して保存。質問の2問目からは同じチャットに続けて貼る。自動訳は使えない。
  3. **API キー**（別料金）: Claude API を直接呼ぶ。料金の目安と合計を表示。

### Claude Code 中継（`helper/`）
- `bunken-helper.py`（Python 3 標準ライブラリだけ）。Mac は `start-mac.command`、Windows は `start-windows.bat`（Python が必要）をダブルクリック。
- 自動起動（中継 v6、Mac）: `install-mac.command` を 1 回ダブルクリックすると、`bunken-helper.py` を `~/.bunken-helper/app/` に写し（書類フォルダの外なので、裏で動かしても macOS のファイル保護に止められない）、LaunchAgent `~/Library/LaunchAgents/io.github.skmax3.bunken-helper.plist`（RunAtLoad・KeepAlive・`caffeinate -is`・`BUNKEN_SERVICE=1`・ログは `~/.bunken-helper/helper.log`）に登録する。ターミナルで動いている中継は止める。合言葉は前と同じ。やめるときは `uninstall-mac.command`。自動起動にしてあると `start-mac.command` は「もう動いています」と出して終わる。
- 更新（`POST /update`、遠隔は依頼 `{type: 'update', min: 6}`）: 自動起動のときだけ。GitHub Pages の `bunken/helper/bunken-helper.py` を取ってきて、先頭行・`VERSION = n`・`compile()` で確かめてから自分を置きかえ（前の版は `.bak`）、返事のあと終了 → launchd が起動し直す。アプリは ⚙︎ 設定 の「🔄 中継を最新版にする」「🔄 大学の Mac の中継を最新版にする」で使い、`/status` の `version`・`service` を「つながるか試す」に出す。アプリの `HELPER_LATEST` は中継の `VERSION` と同じにしておく（古い中継だと、開いたときに知らせる）。
- `127.0.0.1:8789` だけで待ち受け。Origin が `https://skmax3.github.io`（とテスト用の localhost:8765）で、合言葉（`~/.bunken-helper/token`、起動時に表示）が合う要求だけ受け付ける。Chrome の Private/Local Network Access 用に `Access-Control-Allow-Private-Network: true` を返す。
- `POST /pdf`（PDF 本体 → `~/.bunken-helper/pdfs/<sha256 先頭24桁>.pdf`）、`POST /ask`（JSON。PDF がなければ 409 → アプリが送ってから再送）、`GET /status`。
- `/ask` は `claude -p --output-format stream-json --verbose --include-partial-messages --permission-mode dontAsk --allowedTools Read --disallowedTools Bash,Edit,Write,…` を PDF のフォルダを作業場所にして実行し、NDJSON（text / reset / session / done / error）で返す。ページ訳は Read の `pages` でそのページだけ読ませる。質問の2問目からは `--resume <セッション>`。
- `ANTHROPIC_API_KEY` / `ANTHROPIC_AUTH_TOKEN` は外して起動する（従量課金にならないように）。同時実行は 2 つまで。

### どこでも同期（論文倉庫）
- ユーザー自身が作った **非公開** GitHub リポジトリ（例 `bunken-data`、「論文倉庫」）と、そのリポジトリの Contents だけ読み書きできる fine-grained トークンを「☁️ 同期」に入れる。トークンはその端末の IndexedDB にだけ保存。
- 2 台目からは、設定済みの端末の「設定をコピー」で出る `bunken-sync:<repo>:<token>` を貼るだけ。
- 倉庫の中身: `library.json`（`{app, version, saved, deleted:{id:消した時刻}, papers:[…]}`。`file` は端末ごとなので入れない）、`pdfs/<sha256 先頭24桁>.pdf`（「PDF も倉庫に置く」がオンのとき。1 本 40MB まで）。
- 同期のタイミング: 起動時、画面に戻ったとき（30 秒あけて）、保存の 4 秒後、「今すぐ同期」。GitHub contents API（`api.github.com`）を直接呼ぶ。
- まとめ方: `updated` が新しい方を採用。ただし PDF の場所・読んだページは手元のまま、訳（`ai.pages`）は両方を合わせる。消した文献は `deleted` の印でほかの端末でも消す。書き込みが重なったら（409/422）読み直して 3 回まで再挑戦。
- 手元に PDF がない文献は、倉庫から取ってきて端末内（IndexedDB `files` の `cloud:<hash>`）にとっておく。

### 家・スマホから大学の Mac の Claude Code を使う
- 大学の Mac で中継を起動し、⚙︎ 設定 の「この PC を家・スマホから使えるようにする」を押すと、中継が `~/.bunken-helper/remote.json` に倉庫とトークンを覚え、6 秒ごとに倉庫の `jobs/` を見に行く（`start-mac.command` は `caffeinate -is` でスリープを止める）。
- 家の端末: 「どこの Claude Code を使うか」が自動なら、`127.0.0.1:8789/status` に 1.5 秒でつながらなければ倉庫経由にする。`jobs/<id>.json`（`{hash, pages, prompt, session, system, model, created}`）を置き、`results/<id>.json` を 3 秒ごとに見る。
- 中継: 依頼を見つけたら消して（取り合い防止）、`results/<id>.json` に `{status:'running'}`、PDF がなければ `pdfs/` から取って、Claude Code を実行し `{status:'done', text, session}` を書く。家の端末は読んだら消す。
- 60 秒受け取られなければ依頼を取り下げて「Mac で中継が動いているか」を案内。15 分で打ち切り。返事は最後にまとめて表示（少しずつは出ない）。
- スマホ: 「claude.ai に手で渡す」では、共有に対応していれば「Claude アプリに送る（PDF＋依頼文）」（Web Share）。読む画面に「↗ PDF」（別タブで開く）。Android は PDF をページ内に出せないので Claude 側から開く。

### API キーのとき（実装メモ）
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
- 読む画面でボタンを押したとき（自動訳オンならページを変えたとき）だけ、**その論文の PDF と質問**を Claude に送る（Claude Code 中継・claude.ai・API キーのどれか。既定はユーザー自身の Claude Code で、追加料金なし）。メモ・タグ・ほかの論文は送らない。
  - ルート `CLAUDE.md` の「ツールはデータを外部送信しない」への例外（ユーザー許可済み・2026-12-08）。
- かんたん翻訳で DeepL を使うときだけ、**訳す文**（PDF まるごと訳では **その PDF**）を DeepL に送る（中継経由）。ブラウザ内蔵の翻訳は端末の外に送らない。DeepL のサイトを開くときは、その文が URL に入る。
  - ルート `CLAUDE.md` の例外（ユーザー許可済み・2026-12-09）。
- 「☁️ 同期」を設定したときだけ、**文献の一覧（メモ・タグ・訳を含む）と PDF** を、ユーザー自身の非公開 GitHub リポジトリ（論文倉庫）に置く。家から大学の Mac に頼むときの依頼と返事もそこを通る。設定しなければ何も送らない。
  - ルート `CLAUDE.md` の例外（ユーザー許可済み・2026-12-09）。
- API キーはこの端末の IndexedDB に保存（同じ github.io の他のツールと同じ保存場所なので、自分のツールだけを置く前提）。
- Service Worker は同じサイトのファイルだけキャッシュする（Crossref の応答は保存しない）。

## 保存場所
- IndexedDB `bunken`: `kv`（papers 配列・つないだフォルダのハンドル・表示設定）、`files`（アプリ内に取り込んだ PDF）
- データ形式: `{id, type, title, authors[「姓, 名」], year, journal, volume, number, pages, doi, url, tags[], status, stars, summary, usage, note, key, file:{kind:'dir'|'app', path?, name}, added, updated, ai:{summary, pages:{ページ番号: 訳}, chat:[{role,text}], codeSession}, lastPage, opened, cloud:{hash, size}}`
- `kv` にはほかに `sync`（倉庫・トークン・最後の同期時刻）、`tomb`（消した印）、`claude`（Claude の設定）

## 実機でのみ確認できること
- Mac の Chrome でフォルダを選ぶ → 許可 → PDF の取り込み、再起動後に PDF を開くときの許可の出方
- iCloud Drive 上のフォルダで（ダウンロードされていない PDF の扱い）
- Crossref からの取得（このクラウド環境からは接続できず、テストは偽の応答で行った）
- 本物の Claude Code での動作（テストは同じ形式で返す偽の claude コマンド）: PDF の `pages` 指定の読み込み、`--resume`、ログインしていないときの案内
- Chrome の「ローカル ネットワークへのアクセス」許可の出方、Safari から中継につながるか
- claude.ai に手で渡す流れ、API キーでの実際の接続・訳の質・料金（テストは偽の応答）
- PDF ビューアのページ移動 `#page=N`（Chrome / Safari）
- Windows（Chrome / Edge）・OneDrive 上のフォルダ
- iPhone で PDF を取り込んで開く
- 本物の GitHub（非公開リポジトリ・fine-grained トークン）での同期、大きな PDF（1MB 超は raw で取る）の送り受け（テストは偽の GitHub）
- 家から大学の Mac への依頼が届く速さ、Mac がスリープしないこと、Windows の中継での遠隔受付
- iPhone・Android の「Claude アプリに送る」（共有シート）と「↗ PDF」
- 本物の DeepL（API Free のキー・用語集・PDF まるごとの訳の仕上がりと時間）、Chrome の内蔵翻訳（ダウンロードの出方）、iPhone で「コピーした文を訳す」（貼り付けの許可）
- 本物の DeepL・Claude Code での「PDF を日本語に」の仕上がり（数式の印が残るか、図の中の文字の位置の正確さ、かかる時間）。テストは自前の論文 17 本で、偽の訳文を入れて形が崩れないことを確かめた
- 埋め込まないフォント（平成明朝・平成角ゴシック）が Mac / iPhone の Safari・Chrome・Windows の Edge でどの字体で表示されるか
- 本物の Claude Code での概要カード（JSON で返るか、ジャンルの選び方）、ジャンル別のドラッグ（iPhone ではドラッグできないので編集画面で変える）

## 今後の候補
- ユーザーの論文フォルダで試して、ファイル名・DOI の拾い方を調整
- PDF のタイトルを XMP メタデータから読む
- 本文での引用番号の管理（Word 用）、研究室指定の参考文献形式
- 重複の統合画面
