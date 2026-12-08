#!/usr/bin/env python3
"""文献管理（bunken）の「Claude Code 中継」。

Web 版の文献管理から、この PC の Claude Code（claude コマンド）を呼び出して、
論文の翻訳・要約・質問をさせる。Claude Code は claude.ai のサブスクリプション（Pro / Max）
の範囲で動くので、API の従量課金はかからない（ただしプランの利用上限は減る）。

- 外部ライブラリなし（Python 3.8 以上の標準機能だけ）
- この PC の中（127.0.0.1）からだけ受け付ける
- 公開ページ（skmax3.github.io）など決まった Origin から、合言葉（トークン）つきの要求だけ受け付ける
- Claude には PDF を読む（Read）以外の道具を使わせない（コマンド実行・書き換え・Web 検索は禁止）
- API キーの環境変数は外して起動する（もし設定されていても従量課金にならないように）

使い方: python3 bunken-helper.py   （Mac は start-mac.command をダブルクリック）
"""
import hashlib
import json
import os
import re
import secrets
import shutil
import subprocess
import sys
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

VERSION = 1
PORT = int(os.environ.get("BUNKEN_PORT", "8789"))
HOME = os.path.join(os.path.expanduser("~"), ".bunken-helper")
PDFS = os.path.join(HOME, "pdfs")
ORIGINS = {"https://skmax3.github.io", "http://localhost:8765", "http://127.0.0.1:8765"}
ORIGINS |= {o.strip() for o in os.environ.get("BUNKEN_ORIGINS", "").split(",") if o.strip()}
MAX_PDF = 60 * 1024 * 1024
RUNNING = threading.Semaphore(2)  # 同時に動かす claude は 2 つまで
# PDF を読む以外は禁止する
DENY = "Bash,Edit,Write,MultiEdit,NotebookEdit,WebFetch,WebSearch,Task,Agent,Glob,Grep"


def load_token():
    os.makedirs(PDFS, exist_ok=True)
    path = os.path.join(HOME, "token")
    if os.path.exists(path):
        with open(path, encoding="utf-8") as f:
            t = f.read().strip()
            if t:
                return t
    t = secrets.token_hex(4)  # 8 文字。この PC の中だけで使う合言葉
    with open(path, "w", encoding="utf-8") as f:
        f.write(t)
    try:
        os.chmod(path, 0o600)
    except OSError:
        pass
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


def build_prompt(req):
    """PDF の場所とページの指示を前に付ける"""
    h = req.get("hash")
    prompt = str(req.get("prompt", ""))
    if not h:
        return prompt
    name = h + ".pdf"
    pages = str(req.get("pages") or "").strip()
    if req.get("session"):
        return prompt  # 会話の続き（PDF は読んだあと）
    if pages:
        head = (f"論文の PDF は作業フォルダの「{name}」です。まず Read ツールで、このファイルの {pages} ページだけを読んでください"
                f"（pages: \"{pages}\" を指定）。")
    else:
        head = (f"論文の PDF は作業フォルダの「{name}」です。まず Read ツールでこのファイルを読んでください。"
                "10 ページを超える場合は pages を指定して 20 ページずつ、最後まで読んでください。")
    return head + "読み終えたら、ほかのファイルは読まずに、次の依頼に答えてください。\n\n" + prompt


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
        if CLAUDE:
            try:
                ver = subprocess.run([CLAUDE, "--version"], capture_output=True, text=True, timeout=20, env=child_env()).stdout.strip()
            except Exception as e:  # noqa: BLE001
                ver = f"（確認できません: {e}）"
        self.reply(200, {"app": "bunken-helper", "version": VERSION, "claude": CLAUDE or "", "claudeVersion": ver})

    # ---- POST /pdf, /ask ----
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
        if route == "/ask":
            try:
                req = json.loads(data.decode("utf-8"))
            except ValueError:
                return self.reply(400, {"error": "JSON が読めません"})
            return self.ask(req)
        self.reply(404, {"error": "not found"})

    def ask(self, req):
        if not CLAUDE:
            return self.reply(500, {"error": "claude コマンドが見つかりません。Claude Code を入れて、ターミナルで一度 claude を起動してログインしてください"})
        h = req.get("hash")
        if h and (not re.fullmatch(r"[0-9a-f]{24}", str(h)) or not os.path.exists(pdf_path(h))):
            return self.reply(409, {"need": "pdf"})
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
        cmd.append(build_prompt(dict(req, session=sess)))

        self.send_response(200)
        self.cors()
        self.send_header("Content-Type", "application/x-ndjson; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.end_headers()

        def emit(obj):
            self.wfile.write((json.dumps(obj, ensure_ascii=False) + "\n").encode("utf-8"))
            self.wfile.flush()

        with RUNNING:
            try:
                proc = subprocess.Popen(cmd, cwd=PDFS, env=child_env(), stdin=subprocess.DEVNULL,
                                        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8")
            except OSError as e:
                return emit({"type": "error", "error": f"claude を起動できません: {e}"})
            err_lines = []
            threading.Thread(target=lambda: err_lines.extend(proc.stderr), daemon=True).start()
            done = False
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
                        done = True
                        emit({"type": "done", "text": o.get("result") or "", "session": o.get("session_id", ""),
                              "error": bool(o.get("is_error")), "subtype": o.get("subtype", "")})
                proc.wait(timeout=30)
                if not done:
                    tail = "".join(err_lines)[-600:].strip()
                    hint = ""
                    if re.search(r"log ?in|auth|credential", tail, re.I):
                        hint = "（ターミナルで claude を一度起動してログインしてください）"
                    emit({"type": "error", "error": f"Claude Code が答えずに終わりました{hint}: {tail or proc.returncode}"})
            except (BrokenPipeError, ConnectionResetError):
                pass  # ページ側が閉じられた
            finally:
                if proc.poll() is None:
                    proc.kill()


def main():
    try:
        srv = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
    except OSError as e:
        print(f"❌ ポート {PORT} を使えません（もう起動している？）: {e}")
        sys.exit(1)
    print("──────────────────────────────────────────")
    print(" 文献管理 × Claude Code 中継  を起動しました")
    print("──────────────────────────────────────────")
    print(f" 合言葉: {TOKEN}")
    print("   文献管理の「⚙︎ Claude」→「Claude Code（このPC）」に入れてください。")
    if CLAUDE:
        print(f" claude コマンド: {CLAUDE}")
    else:
        print(" ⚠️ claude コマンドが見つかりません。Claude Code を入れて、ターミナルで claude を一度起動してログインしてください。")
    print(" 使っている間は、このウィンドウを開いたままにしてください（閉じると止まります）。")
    if sys.platform == "darwin":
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
