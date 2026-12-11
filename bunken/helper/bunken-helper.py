#!/usr/bin/env python3
"""文献管理（bunken）の「Claude Code 中継」。

Web 版の文献管理から、この PC の Claude Code（claude コマンド）を呼び出して、
論文の翻訳・要約・質問をさせる。Claude Code は claude.ai のサブスクリプション（Pro / Max）
の範囲で動くので、API の従量課金はかからない（ただしプランの利用上限は減る）。

DeepL の API キーを入れておくと、Claude を呼ばずに DeepL でもすぐ訳せる（文の訳・PDF まるごとの訳）。
DeepL の API はブラウザから直接呼べない（キーを守るため）ので、この中継が代わりに呼ぶ。キーはこの PC の中にだけ保存する。

頼まれ方は 2 通り:
1. 同じ PC のブラウザから直接（http://127.0.0.1:8789）
2. 遠隔: 自分の非公開 GitHub リポジトリ（論文倉庫）の jobs/ に置かれた依頼を数秒ごとに見に行き、
   答えを results/ に書く。家のスマホ・Windows から、大学の Mac の Claude Code を使える。

- 外部ライブラリなし（Python 3.8 以上の標準機能だけ）
- ブラウザからは、この PC の中（127.0.0.1）・決まった Origin・合言葉（トークン）つきの要求だけ受け付ける
- Claude には PDF を読む（Read）以外の道具を使わせない（コマンド実行・書き換え・Web 検索は禁止）
- API キーの環境変数は外して起動する（もし設定されていても従量課金にならないように）

使い方: python3 bunken-helper.py   （Mac は start-mac.command、Windows は start-windows.bat をダブルクリック）
"""
import base64
import hashlib
import json
import os
import re
import secrets
import shutil
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

VERSION = 6
# 自動起動（Mac は install-mac.command で登録）で動いているとき 1。このときだけブラウザから更新・再起動できる
SERVICE = os.environ.get("BUNKEN_SERVICE") == "1"
UPDATE_URL = os.environ.get("BUNKEN_UPDATE_URL", "https://skmax3.github.io/Research_tools/bunken/helper/bunken-helper.py")
PORT = int(os.environ.get("BUNKEN_PORT", "8789"))
HOME = os.path.join(os.path.expanduser("~"), ".bunken-helper")
PDFS = os.path.join(HOME, "pdfs")
REMOTE_FILE = os.path.join(HOME, "remote.json")
DEEPL_FILE = os.path.join(HOME, "deepl.json")
DEEPL_API = os.environ.get("BUNKEN_DEEPL_API", "").rstrip("/")  # テスト用
GH_API = os.environ.get("BUNKEN_GH_API", "https://api.github.com").rstrip("/")
POLL_SEC = float(os.environ.get("BUNKEN_POLL", "6"))
ORIGINS = {"https://skmax3.github.io", "http://localhost:8765", "http://127.0.0.1:8765"}
ORIGINS |= {o.strip() for o in os.environ.get("BUNKEN_ORIGINS", "").split(",") if o.strip()}
MAX_PDF = 60 * 1024 * 1024
RUNNING = threading.Semaphore(2)  # 同時に動かす claude は 2 つまで
# PDF を読む以外は禁止する
DENY = "Bash,Edit,Write,MultiEdit,NotebookEdit,WebFetch,WebSearch,Task,Agent,Glob,Grep"


def secret_file(path, text):
    with open(path, "w", encoding="utf-8") as f:
        f.write(text)
    try:
        os.chmod(path, 0o600)
    except OSError:
        pass


def load_token():
    os.makedirs(PDFS, exist_ok=True)
    path = os.path.join(HOME, "token")
    if os.path.exists(path):
        with open(path, encoding="utf-8") as f:
            t = f.read().strip()
            if t:
                return t
    t = secrets.token_hex(4)  # 8 文字。この PC の中だけで使う合言葉
    secret_file(path, t)
    return t


def find_claude():
    p = shutil.which("claude")
    if p:
        return p
    home = os.path.expanduser("~")
    cands = [
        os.path.join(home, ".local", "bin", "claude"),
        os.path.join(home, ".claude", "local", "claude"),
        "/opt/homebrew/bin/claude",
        "/usr/local/bin/claude",
        os.path.join(home, ".local", "bin", "claude.exe"),
        os.path.join(os.environ.get("APPDATA", ""), "npm", "claude.cmd"),
    ]
    for c in cands:
        if c and os.path.isfile(c):
            return c
    return None


TOKEN = load_token()
CLAUDE = find_claude()


def child_env():
    env = dict(os.environ)
    # 従量課金の API キーではなく、サブスクリプションのログインで動かす
    for k in ("ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN"):
        env.pop(k, None)
    return env


def pdf_path(h):
    return os.path.join(PDFS, h + ".pdf")


def valid_hash(h):
    return bool(re.fullmatch(r"[0-9a-f]{24}", str(h or "")))


def save_images(req):
    """依頼についてきた画像（図）を作業フォルダに置く。戻り値はファイル名の一覧"""
    names, total = [], 0
    for im in (req.get("images") or [])[:16]:
        try:
            data = base64.b64decode(str(im.get("data", "")))
        except (ValueError, AttributeError):
            continue
        total += len(data)
        if total > 20 * 1024 * 1024:
            break
        ext = "jpg" if data[:3] == b"\xff\xd8\xff" else "png" if data[:8] == b"\x89PNG\r\n\x1a\n" else ""
        if not ext:
            continue
        name = "img-" + hashlib.sha256(data).hexdigest()[:16] + "." + ext
        with open(os.path.join(PDFS, name), "wb") as f:
            f.write(data)
        names.append(name)
    return names


def build_prompt(req):
    """PDF の場所とページの指示を前に付ける"""
    h = req.get("hash")
    prompt = str(req.get("prompt", ""))
    imgs = req.get("_images") or []
    if imgs:
        lst = "、".join(f"「{n}」（図{i + 1}）" for i, n in enumerate(imgs))
        prompt = (f"作業フォルダの画像 {lst} を Read ツールで順に見てください。ほかのファイルは読まないでください。\n\n" + prompt)
    if not h or req.get("session"):
        return prompt  # PDF なし、または会話の続き（PDF は読んだあと）
    name = h + ".pdf"
    pages = str(req.get("pages") or "").strip()
    if pages:
        head = (f"論文の PDF は作業フォルダの「{name}」です。まず Read ツールで、このファイルの {pages} ページだけを読んでください"
                f"（pages: \"{pages}\" を指定）。")
    else:
        head = (f"論文の PDF は作業フォルダの「{name}」です。まず Read ツールでこのファイルを読んでください。"
                "10 ページを超える場合は pages を指定して 20 ページずつ、最後まで読んでください。")
    return head + "読み終えたら、ほかのファイルは読まずに、次の依頼に答えてください。\n\n" + prompt


def run_claude(req, emit):
    """claude -p を動かし、emit({type: text|reset|status|session|done|error}) で途中経過を返す。
    戻り値は最後の done / error の内容。"""
    if not CLAUDE:
        e = {"type": "error", "error": "claude コマンドが見つかりません。Claude Code を入れて、ターミナルで一度 claude を起動してログインしてください"}
        emit(e)
        return e
    sess = req.get("session")
    if sess and not re.fullmatch(r"[0-9a-fA-F-]{8,64}", str(sess)):
        sess = None
    cmd = [CLAUDE, "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
           "--permission-mode", "dontAsk", "--allowedTools", "Read", "--disallowedTools", DENY]
    if req.get("system"):
        cmd += ["--append-system-prompt", str(req["system"])[:20000]]
    model = str(req.get("model") or "")
    if re.fullmatch(r"[a-z0-9.\-]{2,40}", model):
        cmd += ["--model", model]
    if sess:
        cmd += ["--resume", sess]
    imgs = save_images(req)
    cmd.append(build_prompt(dict(req, session=sess, _images=imgs)))

    with RUNNING:
        try:
            proc = subprocess.Popen(cmd, cwd=PDFS, env=child_env(), stdin=subprocess.DEVNULL,
                                    stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8")
        except OSError as e:
            r = {"type": "error", "error": f"claude を起動できません: {e}"}
            emit(r)
            return r
        err_lines = []
        threading.Thread(target=lambda: err_lines.extend(proc.stderr), daemon=True).start()
        result = None
        try:
            emit({"type": "status", "text": "Claude Code を起動しました"})
            for line in proc.stdout:
                try:
                    o = json.loads(line)
                except ValueError:
                    continue
                t = o.get("type")
                if t == "system" and o.get("subtype") == "init":
                    emit({"type": "session", "session": o.get("session_id", "")})
                elif t == "stream_event" and not o.get("parent_tool_use_id"):
                    ev = o.get("event") or {}
                    if ev.get("type") == "content_block_start" and (ev.get("content_block") or {}).get("type") == "tool_use":
                        emit({"type": "reset"})
                        emit({"type": "status", "text": "PDF を読んでいます…"})
                    elif ev.get("type") == "content_block_delta" and (ev.get("delta") or {}).get("type") == "text_delta":
                        emit({"type": "text", "text": ev["delta"].get("text", "")})
                elif t == "result":
                    result = {"type": "done", "text": o.get("result") or "", "session": o.get("session_id", ""),
                              "error": bool(o.get("is_error")), "subtype": o.get("subtype", "")}
                    emit(result)
            proc.wait(timeout=30)
            if not result:
                tail = "".join(err_lines)[-600:].strip()
                hint = ""
                if re.search(r"log ?in|auth|credential", tail, re.I):
                    hint = "（ターミナルで claude を一度起動してログインしてください）"
                result = {"type": "error", "error": f"Claude Code が答えずに終わりました{hint}: {tail or proc.returncode}"}
                emit(result)
            return result
        finally:
            if proc.poll() is None:
                proc.kill()
            for n in imgs:
                try:
                    os.remove(os.path.join(PDFS, n))
                except OSError:
                    pass


# ───────── DeepL（キーはこの PC にだけ保存） ─────────
class GlossError(RuntimeError):
    pass


DEEPL_WAIT = float(os.environ.get("BUNKEN_DEEPL_WAIT", "2"))  # 混んでいたときに待つ秒（2, 4, 8 秒）


class DeepL:
    def __init__(self):
        self.lock = threading.Lock()
        self.cfg = {}
        try:
            with open(DEEPL_FILE, encoding="utf-8") as f:
                self.cfg = json.load(f)
        except (OSError, ValueError):
            self.cfg = {}

    @property
    def on(self):
        return bool(self.cfg.get("key"))

    def set(self, key):
        self.cfg = {"key": key.strip()} if key.strip() else {}
        secret_file(DEEPL_FILE, json.dumps(self.cfg))

    def base(self):
        if DEEPL_API:
            return DEEPL_API
        return "https://api-free.deepl.com" if self.cfg.get("key", "").endswith(":fx") else "https://api.deepl.com"

    def req(self, method, path, body=None, ctype="application/json", raw=False, timeout=60, retries=3):
        if not self.on:
            raise RuntimeError("DeepL の API キーがこの中継に入っていません（⚙︎ 設定 →「かんたん翻訳」で入れる）")
        data = json.dumps(body).encode("utf-8") if ctype == "application/json" and body is not None else body
        r = urllib.request.Request(self.base() + path, data=data, method=method, headers={
            "Authorization": "DeepL-Auth-Key " + self.cfg["key"], "User-Agent": "bunken-helper",
            **({"Content-Type": ctype} if data is not None else {})})
        for i in range(retries + 1):
            try:
                with urllib.request.urlopen(r, timeout=timeout) as res:
                    b = res.read()
                    return b if raw else (json.loads(b) if b else {})
            except urllib.error.HTTPError as e:
                if i < retries and (e.code == 429 or e.code >= 500):  # 混んでいる・一時的な不調 → 少し待ってもう一度
                    time.sleep(min(30, DEEPL_WAIT * 2 ** i))
                    continue
                return self._fail(e)
            except urllib.error.URLError as e:
                raise RuntimeError(f"DeepL につながりません: {e.reason}") from e

    @staticmethod
    def _fail(e):
        try:
            msg = e.read()[:300].decode("utf-8", "replace")
        except Exception:  # noqa: BLE001
            msg = ""
        hint = {403: "DeepL の API キーが正しくありません", 456: "今月の DeepL の無料枠（50 万字）を使い切りました",
                429: "DeepL が混んでいます。少し待ってもう一度", 413: "大きすぎて DeepL に送れません"}.get(e.code, "DeepL のエラー")
        raise RuntimeError(f"{hint}（{e.code}: {msg}）") from e

    def glossary(self, gloss):
        """用語集（「原語 = 訳語」の行）を DeepL の用語集にする。同じ内容なら作り直さない"""
        rows = []
        for line in str(gloss or "").splitlines():
            if "=" in line:
                a, b = (x.strip().replace("\t", " ") for x in line.split("=", 1))
                if a and b:
                    rows.append(f"{a}\t{b}")
        if not rows:
            return None
        tsv = "\n".join(rows)
        h = hashlib.sha256(tsv.encode("utf-8")).hexdigest()[:16]
        with self.lock:  # 同時に 2 つ作らない
            if self.cfg.get("glossHash") == h and self.cfg.get("glossId"):
                return self.cfg["glossId"]
            body = {"name": "bunken-" + h, "source_lang": "en", "target_lang": "ja", "entries": tsv, "entries_format": "tsv"}
            try:
                g = self.req("POST", "/v2/glossaries", body)
            except RuntimeError:
                # 上限に達しているかもしれないので、前に作った bunken- の用語集を片づけてもう一度
                try:
                    for x in self.req("GET", "/v2/glossaries").get("glossaries", []):
                        if str(x.get("name", "")).startswith("bunken-"):
                            try:
                                self.req("DELETE", f"/v2/glossaries/{x.get('glossary_id')}", raw=True)
                            except RuntimeError:
                                pass
                    self.cfg.pop("glossId", None)
                    g = self.req("POST", "/v2/glossaries", body)
                except RuntimeError as e:
                    raise GlossError(str(e)) from e
            old = self.cfg.get("glossId")
            if old:  # 古い用語集は消す（DeepL の用語集の数には上限がある）
                try:
                    self.req("DELETE", f"/v2/glossaries/{old}", raw=True)
                except RuntimeError:
                    pass
            self.cfg.update(glossHash=h, glossId=g.get("glossary_id"))
            secret_file(DEEPL_FILE, json.dumps(self.cfg))
            return self.cfg["glossId"]

    def gloss_safe(self, gloss):
        """用語集が作れなくても訳はする。(id, エラーの文) を返す"""
        try:
            return self.glossary(gloss), ""
        except GlossError as e:
            return None, "用語集を DeepL に渡せませんでした（用語帳なしで訳しました）: " + str(e)[:200]

    def text(self, texts, gloss="", tags=False):
        """文の一覧を訳す。多いときは 50 文・3 万字ずつに分けて送る。
        tags=True なら <m i="1"/> のような印（数式の場所）を残す。(訳, 用語集のエラー) を返す"""
        texts = [str(t) for t in texts]
        if not texts:
            raise RuntimeError("訳す文が空です")
        if len(texts) > 4000 or sum(len(t) for t in texts) > 400000:
            raise RuntimeError(f"一度に訳すには長すぎます（{len(texts)} か所・{sum(len(t) for t in texts):,} 字。4000 か所・40 万字まで）")
        gid, gerr = self.gloss_safe(gloss)
        out, batch, size = [], [], 0

        def send():
            body = {"text": batch, "target_lang": "JA", "source_lang": "EN"}
            if gid:
                body["glossary_id"] = gid
            if tags:
                body["tag_handling"] = "xml"
            r = self.req("POST", "/v2/translate", body, timeout=120)
            got = [t.get("text", "") for t in r.get("translations", [])]
            if len(got) != len(batch):
                raise RuntimeError("DeepL の答えの数が合いません")
            out.extend(got)

        for t in texts:
            if batch and (len(batch) >= 50 or size + len(t) > 30000):
                send()
                batch, size = [], 0
            batch.append(t)
            size += len(t)
        if batch:
            send()
        return out, gerr

    def usage(self):
        return self.req("GET", "/v2/usage")

    def doc(self, pdf, name="paper.pdf", gloss=""):
        """PDF をまるごと訳す（レイアウトはそのまま）。訳した PDF を返す"""
        bnd = "bunken" + secrets.token_hex(8)
        parts = []
        fields = {"target_lang": "JA", "source_lang": "EN"}
        gid, _ = self.gloss_safe(gloss)
        if gid:
            fields["glossary_id"] = gid
        for k, v in fields.items():
            parts.append(f'--{bnd}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode())
        parts.append(f'--{bnd}\r\nContent-Disposition: form-data; name="file"; filename="{name}"\r\n'
                     f'Content-Type: application/pdf\r\n\r\n'.encode() + pdf + b"\r\n")
        parts.append(f"--{bnd}--\r\n".encode())
        d = self.req("POST", "/v2/document", b"".join(parts), ctype="multipart/form-data; boundary=" + bnd, timeout=180)
        did, dkey = d["document_id"], d["document_key"]
        t0 = time.time()
        while True:
            time.sleep(min(5, max(0.2, float(os.environ.get("BUNKEN_DEEPL_POLL", "3")))))
            st = self.req("POST", f"/v2/document/{did}", {"document_key": dkey})
            if st.get("status") == "done":
                break
            if st.get("status") == "error":
                raise RuntimeError("DeepL が PDF を訳せませんでした: " + str(st.get("error_message") or st.get("message") or ""))
            if time.time() - t0 > 20 * 60:
                raise RuntimeError("DeepL の PDF の訳が 20 分たっても終わりません")
        return self.req("POST", f"/v2/document/{did}/result", {"document_key": dkey}, raw=True, timeout=300)


DEEPL = DeepL()


# ───────── 遠隔（論文倉庫 = 非公開 GitHub リポジトリ の jobs/ を見に行く） ─────────
class Remote:
    def __init__(self):
        self.cfg = {}
        self.last_poll = 0
        self.last_error = ""
        self.done = 0
        self.lock = threading.Lock()
        try:
            with open(REMOTE_FILE, encoding="utf-8") as f:
                self.cfg = json.load(f)
        except (OSError, ValueError):
            self.cfg = {}
        threading.Thread(target=self.loop, daemon=True).start()

    def set(self, repo, token, enabled):
        with self.lock:
            self.cfg = {"repo": repo, "token": token, "enabled": bool(enabled)}
            secret_file(REMOTE_FILE, json.dumps(self.cfg))
            self.last_error = ""

    @property
    def on(self):
        return bool(self.cfg.get("enabled") and self.cfg.get("repo") and self.cfg.get("token"))

    def info(self):
        return {"enabled": self.on, "repo": self.cfg.get("repo", ""), "lastPoll": self.last_poll,
                "lastError": self.last_error, "done": self.done}

    # GitHub の contents API
    def gh(self, method, path, body=None, raw=False):
        url = f"{GH_API}/repos/{self.cfg['repo']}/contents/{urllib.parse.quote(path)}"
        data = json.dumps(body).encode("utf-8") if body is not None else None
        req = urllib.request.Request(url, data=data, method=method, headers={
            "Authorization": "Bearer " + self.cfg["token"],
            "Accept": "application/vnd.github.raw" if raw else "application/vnd.github+json",
            "X-GitHub-Api-Version": "2022-11-28",
            "User-Agent": "bunken-helper",
            "Content-Type": "application/json",
        })
        try:
            with urllib.request.urlopen(req, timeout=60) as r:
                b = r.read()
                return b if raw else (json.loads(b) if b else {})
        except urllib.error.HTTPError as e:
            if e.code == 404:
                return None
            raise RuntimeError(f"GitHub {e.code}: {e.read()[:200].decode('utf-8', 'replace')}") from e

    def put_json(self, path, obj, sha=None, msg="bunken: result"):
        body = {"message": msg, "content": base64.b64encode(json.dumps(obj, ensure_ascii=False).encode("utf-8")).decode()}
        if sha:
            body["sha"] = sha
        r = self.gh("PUT", path, body)
        return (r or {}).get("content", {}).get("sha")

    def loop(self):
        while True:
            if self.on:
                try:
                    self.poll()
                    self.last_error = ""
                except Exception as e:  # noqa: BLE001 ネットが切れても止まらない
                    self.last_error = str(e)[:300]
                self.last_poll = time.time()
            time.sleep(POLL_SEC)

    def poll(self):
        items = self.gh("GET", "jobs") or []
        for it in items if isinstance(items, list) else []:
            name = it.get("name", "")
            if not re.fullmatch(r"[0-9a-z]{6,40}\.json", name):
                continue
            meta = self.gh("GET", "jobs/" + name)
            if not meta:
                continue
            try:
                if meta.get("content"):
                    job = json.loads(base64.b64decode(meta["content"]).decode("utf-8"))
                else:  # 1MB を超えると GitHub は中身を返さない（図の画像つきの依頼など）→ そのまま取ってくる
                    job = json.loads((self.gh("GET", "jobs/" + name, raw=True) or b"").decode("utf-8"))
            except (ValueError, RuntimeError):
                job = None
            # 受け取った印に jobs/ から消す（ほかの中継と取り合わないように）
            try:
                self.gh("DELETE", "jobs/" + name, {"message": "bunken: take job", "sha": meta["sha"]})
            except RuntimeError:
                continue
            if not job:
                continue
            threading.Thread(target=self.work, args=(name[:-5], job), daemon=True).start()

    def work(self, jid, job):
        path = f"results/{jid}.json"
        sha = None
        try:
            sha = self.put_json(path, {"status": "running", "at": time.time(), "v": VERSION}, msg="bunken: running")
            if int(job.get("min") or 0) > VERSION:
                raise RuntimeError("大学の Mac の中継が古い版です。⚙︎ 設定 →「🔄 大学の Mac の中継を最新版にする」を押してください（それもできないときは、大学の Mac で GitHub Desktop の「Pull origin」を押してから bunken/helper/install-mac.command を 1 回ダブルクリック）")
            h = job.get("hash")
            if h:
                if not valid_hash(h):
                    raise RuntimeError("PDF の名前が正しくありません")
                if not os.path.exists(pdf_path(h)):
                    data = self.gh("GET", f"pdfs/{h}.pdf", raw=True)
                    if not data or not data.startswith(b"%PDF"):
                        raise RuntimeError("論文倉庫に PDF がありません（同期してからもう一度）")
                    with open(pdf_path(h), "wb") as f:
                        f.write(data)
            kind = job.get("type") or "ask"
            if kind == "update":
                out = {"status": "done", **self_update()}
                self.put_json(path, {**out, "v": VERSION}, sha=sha, msg="bunken: done")
                self.done += 1
                restart_soon()
                return
            if kind == "deepl":
                texts, gerr = DEEPL.text(job.get("texts") or [], job.get("gloss", ""), bool(job.get("tags")))
                out = {"status": "done", "texts": texts, "glossError": gerr}
            elif kind == "deepl-doc":
                with open(pdf_path(h), "rb") as f:
                    ja = DEEPL.doc(f.read(), gloss=job.get("gloss", ""))
                body = {"message": "bunken: DeepL の訳", "content": base64.b64encode(ja).decode()}
                try:
                    self.gh("PUT", f"pdfs/{h}-ja.pdf", body)
                except RuntimeError as e:
                    if "422" not in str(e):  # もうある
                        raise
                out = {"status": "done", "ja": h}
            else:
                r = run_claude(job, lambda o: None)
                out = ({"status": "done", "text": r.get("text", ""), "session": r.get("session", ""), "error": r.get("error", False)}
                       if r.get("type") == "done" else {"status": "error", "error": r.get("error", "")})
        except Exception as e:  # noqa: BLE001
            out = {"status": "error", "error": str(e)[:500]}
        out["v"] = VERSION
        try:
            self.put_json(path, out, sha=sha, msg="bunken: done")
            self.done += 1
        except Exception as e:  # noqa: BLE001
            self.last_error = str(e)[:300]


def self_update():
    """GitHub Pages から最新の中継を取ってきて、自分を置きかえる（自動起動のときだけ）"""
    if not SERVICE:
        raise RuntimeError("この中継はターミナルから起動されているので、ブラウザからは更新できません。"
                           "bunken/helper/install-mac.command を一度ダブルクリックして自動起動にしてください")
    try:
        with urllib.request.urlopen(urllib.request.Request(UPDATE_URL, headers={"User-Agent": "bunken-helper", "Cache-Control": "no-cache"}), timeout=60) as r:
            code = r.read()
    except (urllib.error.URLError, OSError) as e:
        raise RuntimeError(f"最新版を取ってこられません: {e}") from e
    m = re.search(rb"^VERSION = (\d+)$", code, re.M)
    if not code.startswith(b"#!/usr/bin/env python3") or b"bunken-helper" not in code or not m:
        raise RuntimeError("取ってきたものが中継のプログラムではありません")
    try:
        compile(code, "bunken-helper.py", "exec")
    except SyntaxError as e:
        raise RuntimeError(f"取ってきた中継が壊れています: {e}") from e
    me = os.path.abspath(__file__)
    shutil.copyfile(me, me + ".bak")  # 1 つ前の版を残しておく
    tmp = me + ".new"
    with open(tmp, "wb") as f:
        f.write(code)
    os.replace(tmp, me)
    return {"ok": True, "from": VERSION, "to": int(m.group(1))}


def restart_soon():
    """返事を送ってから終わる。自動起動（launchd）がすぐ起動し直す"""
    def bye():
        time.sleep(1.0)
        os._exit(0)
    threading.Thread(target=bye, daemon=True).start()


REMOTE = None


class Handler(BaseHTTPRequestHandler):
    server_version = "bunken-helper"

    def log_message(self, fmt, *args):  # 静かにする
        pass

    # ---- 共通 ----
    def origin_ok(self):
        o = self.headers.get("Origin")
        return o is None or o in ORIGINS

    def cors(self):
        o = self.headers.get("Origin")
        if o in ORIGINS:
            self.send_header("Access-Control-Allow-Origin", o)
            self.send_header("Vary", "Origin")
        self.send_header("Access-Control-Allow-Headers", "content-type, x-bunken-token, x-bunken-hash")
        self.send_header("Access-Control-Allow-Methods", "GET, POST, OPTIONS")
        self.send_header("Access-Control-Allow-Private-Network", "true")
        self.send_header("Access-Control-Max-Age", "600")

    def reply(self, code, obj):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(code)
        self.cors()
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def guard(self):
        if not self.origin_ok():
            self.reply(403, {"error": "このページからは使えません"})
            return False
        if self.headers.get("x-bunken-token", "") != TOKEN:
            self.reply(401, {"app": "bunken-helper", "error": "合言葉が違います"})
            return False
        return True

    def do_OPTIONS(self):
        self.send_response(204 if self.origin_ok() else 403)
        self.cors()
        self.end_headers()

    # ---- GET /status ----
    def do_GET(self):
        if self.path.split("?")[0] != "/status":
            return self.reply(404, {"error": "not found"})
        if not self.guard():
            return
        ver = ""
        if CLAUDE and "quick" not in self.path:
            try:
                ver = subprocess.run([CLAUDE, "--version"], capture_output=True, text=True, timeout=20, env=child_env()).stdout.strip()
            except Exception as e:  # noqa: BLE001
                ver = f"（確認できません: {e}）"
        self.reply(200, {"app": "bunken-helper", "version": VERSION, "claude": CLAUDE or "", "claudeVersion": ver,
                         "remote": REMOTE.info(), "deepl": DEEPL.on, "service": SERVICE})

    # ---- POST /pdf, /ask, /remote ----
    def do_POST(self):
        route = self.path.split("?")[0]
        if not self.guard():
            return
        n = int(self.headers.get("Content-Length") or 0)
        if n > MAX_PDF:
            return self.reply(413, {"error": "PDF が大きすぎます"})
        data = self.rfile.read(n)
        if route == "/pdf":
            h = hashlib.sha256(data).hexdigest()[:24]
            if not data.startswith(b"%PDF"):
                return self.reply(400, {"error": "PDF ではありません"})
            with open(pdf_path(h), "wb") as f:
                f.write(data)
            return self.reply(200, {"hash": h})
        try:
            req = json.loads(data.decode("utf-8"))
        except ValueError:
            return self.reply(400, {"error": "JSON が読めません"})
        if route == "/ask":
            return self.ask(req)
        if route.startswith("/deepl/"):
            return self.deepl(route, req)
        if route == "/update":
            try:
                r = self_update()
            except RuntimeError as e:
                return self.reply(409, {"error": str(e)})
            self.reply(200, r)
            restart_soon()
            return None
        if route == "/remote":
            repo = str(req.get("repo", ""))
            if req.get("enabled") and not re.fullmatch(r"[\w.-]+/[\w.-]+", repo):
                return self.reply(400, {"error": "リポジトリ名は「ユーザー名/名前」の形で"})
            REMOTE.set(repo, str(req.get("token", "")), bool(req.get("enabled")))
            return self.reply(200, {"remote": REMOTE.info()})
        self.reply(404, {"error": "not found"})

    def deepl(self, route, req):
        try:
            if route == "/deepl/key":
                DEEPL.set(str(req.get("key", "")))
                if not DEEPL.on:
                    return self.reply(200, {"deepl": False})
                try:
                    u = DEEPL.usage()
                except RuntimeError:
                    DEEPL.set("")
                    raise
                return self.reply(200, {"deepl": True, "usage": u})
            if route == "/deepl/usage":
                return self.reply(200, {"deepl": DEEPL.on, "usage": DEEPL.usage() if DEEPL.on else None})
            if route == "/deepl/text":
                texts, gerr = DEEPL.text(req.get("texts") or [], req.get("gloss", ""), bool(req.get("tags")))
                return self.reply(200, {"texts": texts, "glossError": gerr})
            if route == "/deepl/doc":
                h = req.get("hash")
                if not valid_hash(h) or not os.path.exists(pdf_path(h)):
                    return self.reply(409, {"need": "pdf"})
                with open(pdf_path(h), "rb") as f:
                    ja = DEEPL.doc(f.read(), gloss=req.get("gloss", ""))
                self.send_response(200)
                self.cors()
                self.send_header("Content-Type", "application/pdf")
                self.send_header("Content-Length", str(len(ja)))
                self.end_headers()
                self.wfile.write(ja)
                return None
        except RuntimeError as e:
            return self.reply(502, {"error": str(e)})
        return self.reply(404, {"error": "not found"})

    def ask(self, req):
        h = req.get("hash")
        if h and (not valid_hash(h) or not os.path.exists(pdf_path(h))):
            return self.reply(409, {"need": "pdf"})
        self.send_response(200)
        self.cors()
        self.send_header("Content-Type", "application/x-ndjson; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        gone = {"v": False}

        def emit(obj):
            if gone["v"]:
                return
            try:
                self.wfile.write((json.dumps(obj, ensure_ascii=False) + "\n").encode("utf-8"))
                self.wfile.flush()
            except (BrokenPipeError, ConnectionResetError):
                gone["v"] = True  # ページ側が閉じられた（claude は最後まで動かす）

        run_claude(req, emit)


def main():
    global REMOTE
    try:
        srv = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
    except OSError as e:
        print(f"❌ ポート {PORT} を使えません（もう起動している？）: {e}")
        sys.exit(1)
    REMOTE = Remote()
    print("──────────────────────────────────────────")
    print(" 文献管理 × Claude Code 中継  を起動しました")
    print("──────────────────────────────────────────")
    print(f" 合言葉: {TOKEN}")
    print("   文献管理の「⚙︎ 設定」→「Claude Code」に入れてください。")
    if CLAUDE:
        print(f" claude コマンド: {CLAUDE}")
    else:
        print(" ⚠️ claude コマンドが見つかりません。Claude Code を入れて、ターミナルで claude を一度起動してログインしてください。")
    print(" DeepL: " + ("API キーあり（Claude を呼ばずにすぐ訳せます）" if DEEPL.on else "未設定（使うなら ⚙︎ 設定 →「かんたん翻訳」でキーを入れる）"))
    if REMOTE.on:
        print(f" 🌐 遠隔: 論文倉庫 {REMOTE.cfg.get('repo')} の依頼を {POLL_SEC:g} 秒ごとに見に行きます（家のスマホなどから使えます）")
    if SERVICE:
        print(" 自動起動で動いています（Mac を起動するたびに自動で動きます）。更新はブラウザの ⚙︎ 設定から。")
    else:
        print(" 使っている間は、このウィンドウを開いたままにしてください（閉じると止まります）。")
    if sys.platform == "darwin" and not SERVICE:
        try:
            subprocess.run(["pbcopy"], input=TOKEN, text=True, timeout=5)
            print(" （合言葉はクリップボードにもコピーしました）")
        except Exception:  # noqa: BLE001
            pass
    sys.stdout.flush()
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        print("\n止めました。")


if __name__ == "__main__":
    main()
