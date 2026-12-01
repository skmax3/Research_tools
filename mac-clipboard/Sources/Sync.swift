import AppKit
import CryptoKit
import UniformTypeIdentifiers

/// iPhone との同期。中継サーバー（clip-relay）に、端末側で暗号化したデータを置いて受け渡す。
/// 暗号の取り決めは SyncCrypto.swift（iPhone 用 Web アプリ clip-send/ と共通）。
final class SyncManager: ObservableObject {
    static let defaultRelay = "https://fwr-clip.fwrtools.workers.dev"
    static let pairPage = "https://skmax3.github.io/Research_tools/clip-send/"
    /// 中継サーバーの上限（8MB）に余裕を持たせた、送れる大きさ
    static let maxBytes = 7_500_000

    @Published private(set) var paired = false
    /// 中継サーバーと通信できているか
    @Published private(set) var connected = false
    /// 高速モード用の鍵を登録できなかった（別の鍵が先に登録されている）。ペアリングのやり直しが必要
    @Published private(set) var quickProblem = false
    /// 最後に iPhone から受け取った時刻と、サーバーに届いてから受け取るまでの時間（ペアリング画面に表示）
    @Published private(set) var lastReceived = ""

    /// iPhone から新しく届いたとき（件数）
    var onReceived: ((Int, String) -> Void)?
    /// iPhone へ送ったとき（成功か、表示するメッセージ）
    var onSent: ((Bool, String) -> Void)?
    /// 動画を軽くしている間の知らせ（メニューバーに出す）
    var onStatus: ((String) -> Void)?

    private let store: ClipStore
    private let paster: Paster
    private var secret: String?
    private var keys: SyncCrypto.Keys?
    /// 高速モード用の秘密鍵。公開鍵だけをサーバーに登録し、秘密鍵はこの Mac の外に出さない
    private var quickKey: P256.KeyAgreement.PrivateKey?
    private var relay = SyncManager.defaultRelay
    private var polling = false
    private var ws: URLSessionWebSocketTask?
    private var reconnectDelay = 2.0
    private var timers: [Timer] = []
    private var started = false
    /// 最後に受け取ったものを送ってきた端末の名前（メニューバーの表示用）
    private var lastSender = "他の端末"

    init(store: ClipStore, paster: Paster) {
        self.store = store
        self.paster = paster
        loadConfig()
    }

    // MARK: - 設定の保存（~/Library/Application Support/ClipShelf/sync.json。本人だけが読める権限）

    private var configURL: URL { store.dir.appendingPathComponent("sync.json") }

    private func loadConfig() {
        guard let data = try? Data(contentsOf: configURL),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: String],
              let s = obj["secret"], let k = try? SyncCrypto.derive(secret: s) else { return }
        secret = s
        keys = k
        relay = UserDefaults.standard.string(forKey: "relayURL") ?? obj["relay"] ?? Self.defaultRelay
        if let q = obj["quick"], let raw = Data(base64Encoded: q),
           let key = try? P256.KeyAgreement.PrivateKey(rawRepresentation: raw) {
            quickKey = key
        } else {
            quickKey = P256.KeyAgreement.PrivateKey()  // 高速モードの追加前にペアリングした場合は、ここで作る
            saveConfig()
        }
        paired = true
    }

    private func saveConfig() {
        guard let secret else {
            try? FileManager.default.removeItem(at: configURL)
            return
        }
        var obj = ["secret": secret, "relay": relay]
        if let quickKey { obj["quick"] = quickKey.rawRepresentation.base64EncodedString() }
        guard let data = try? JSONSerialization.data(withJSONObject: obj) else { return }
        try? data.write(to: configURL, options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: configURL.path)
    }

    private var lastSeq: Int {
        get { UserDefaults.standard.integer(forKey: "syncLastSeq") }
        set { UserDefaults.standard.set(newValue, forKey: "syncLastSeq") }
    }

    // MARK: - ペアリング

    /// QR に入れるアドレス。秘密は # より後ろに入れるので、GitHub などのサーバーには送られない
    /// 高速モードの鍵（q）も入れる。iPhone などが、ほかの端末をペアリングするときに、この鍵も渡せるように（どの端末でも共通の形）
    var pairingURL: String? {
        guard let secret else { return nil }
        let s = relay.addingPercentEncoding(withAllowedCharacters: .alphanumerics) ?? relay
        let q = quickKey.map { "&q=" + SyncCrypto.base64url($0.x963Representation) } ?? ""
        return "\(Self.pairPage)#k=\(secret)&s=\(s)\(q)"
    }

    /// Windows・Android アプリに貼り付けるコード。iPhone のペアリングコードに、高速モードの鍵（秘密鍵）が付く。
    /// 同じ鍵を持つ端末は、iPhone のショートカットから高速モードで送られたものも開ける。自分の端末にだけ貼り付ける
    var deviceCode: String? {
        pairingURL?.components(separatedBy: "#").last
    }

    /// 高速モードの送信先。iPhone の「ショートカット」に貼り付ける。部屋ID を含むので、人に見せない
    var quickURL: String? {
        keys.map { "\(relay)/r/\($0.room)/quick" }
    }

    /// 秘密がなければ作る（ペアリング画面を開いたとき）
    func ensurePairing() {
        guard secret == nil else { return }
        let s = SyncCrypto.newSecret()
        guard let k = try? SyncCrypto.derive(secret: s) else { return }
        secret = s
        keys = k
        quickKey = P256.KeyAgreement.PrivateKey()
        lastSeq = 0
        saveConfig()
        paired = true
        start()
    }

    /// ほかの端末（iPhone・Android・Windows）が送ったペアリング用リンク・コードで参加する。読めなければ false。
    /// 高速モードの鍵（q）が付いていれば、それを使う（同じグループの端末が、同じ鍵で開ける）
    @discardableResult
    func join(code: String) -> Bool {
        guard let parsed = Self.parsePairing(code), let k = try? SyncCrypto.derive(secret: parsed.secret) else { return false }
        stop()
        secret = parsed.secret
        keys = k
        relay = parsed.relay
        UserDefaults.standard.removeObject(forKey: "relayURL")
        if let q = parsed.quick, let raw = SyncCrypto.fromBase64(q),
           let key = try? P256.KeyAgreement.PrivateKey(x963Representation: raw) {
            quickKey = key
        } else {
            quickKey = P256.KeyAgreement.PrivateKey()
        }
        quickProblem = false
        lastSeq = 0
        saveConfig()
        paired = true
        start()
        return true
    }

    /// ペアリング用リンク（…#k=…&s=…&q=…）・コード（k=…）・秘密だけ、のどれでも読む
    static func parsePairing(_ text: String) -> (secret: String, relay: String, quick: String?)? {
        var t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if let h = t.firstIndex(of: "#") { t = String(t[t.index(after: h)...]) }
        while t.hasPrefix("?") || t.hasPrefix("#") { t.removeFirst() }
        var query: [String: String] = [:]
        for part in t.split(separator: "&") {
            let kv = part.split(separator: "=", maxSplits: 1).map(String.init)
            if kv.count == 2 { query[kv[0]] = kv[1].removingPercentEncoding ?? kv[1] }
        }
        let isSecret: (String) -> Bool = { s in
            s.count == 43 && s.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == "_") }
        }
        guard let secret = query["k"] ?? (isSecret(t) ? t : nil), isSecret(secret) else { return nil }
        var relay = (query["s"] ?? defaultRelay).trimmingCharacters(in: .whitespacesAndNewlines)
        if !relay.hasPrefix("http://") && !relay.hasPrefix("https://") { relay = "https://" + relay }
        while relay.hasSuffix("/") { relay.removeLast() }
        let q = query["q"].flatMap { SyncCrypto.fromBase64($0)?.count == 97 ? $0 : nil }
        return (secret, relay, q)
    }

    /// ペアリングを解除する。サーバー上の中身も消す。次にペアリング画面を開くと新しい鍵ができる
    func unpair() {
        if let keys { request("/r/\(keys.room)/items", method: "DELETE") { _ in } }
        stop()
        secret = nil
        keys = nil
        quickKey = nil
        quickProblem = false
        lastSeq = 0
        saveConfig()
        paired = false
        connected = false
    }

    // MARK: - 開始・停止

    func start() {
        guard keys != nil, !started else { return }
        started = true
        VideoParts.removeStale(root: store.partsDir)  // 途中のまま 24 時間たった動画を片付ける
        registerQuickKey()
        connect()
        poll()
        // WebSocket が切れていても届くように、30秒ごとにも確認する
        timers.append(Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in self?.poll() })
        timers.append(Timer.scheduledTimer(withTimeInterval: 25, repeats: true) { [weak self] _ in
            self?.ws?.send(.string("ping")) { _ in }
        })
        NSWorkspace.shared.notificationCenter.addObserver(
            self, selector: #selector(didWake), name: NSWorkspace.didWakeNotification, object: nil)
    }

    /// 高速モード用の公開鍵をサーバーに登録する（1回だけ登録でき、別の鍵での上書きはできない）
    private func registerQuickKey() {
        guard let keys, let quickKey else { return }
        request("/r/\(keys.room)/pub", method: "PUT", body: quickKey.publicKey.x963Representation) { [weak self] result in
            guard let self, case .success(let r) = result else { return }
            switch r.status {
            case 200, 201: self.quickProblem = false
            case 409: self.quickProblem = true
            default: break
            }
        }
    }

    private func stop() {
        started = false
        timers.forEach { $0.invalidate() }
        timers = []
        ws?.cancel(with: .goingAway, reason: nil)
        ws = nil
        NSWorkspace.shared.notificationCenter.removeObserver(self)
    }

    @objc private func didWake() {
        // スリープから戻ったら、つなぎ直して確認する（ネットワークが戻るまで少し待つ）
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { [weak self] in
            self?.connect()
            self?.poll()
        }
    }

    // MARK: - 通信

    private struct Response {
        let data: Data
        let status: Int
    }

    private func request(_ path: String, method: String = "GET", body: Data? = nil,
                         completion: @escaping (Result<Response, Error>) -> Void) {
        guard let url = URL(string: relay + path) else {
            completion(.failure(URLError(.badURL)))
            return
        }
        var req = URLRequest(url: url, timeoutInterval: 30)
        req.httpMethod = method
        req.setValue("mac", forHTTPHeaderField: "x-device")
        if let body {
            req.httpBody = body
            req.setValue("application/octet-stream", forHTTPHeaderField: "content-type")
        }
        URLSession.shared.dataTask(with: req) { data, resp, error in
            DispatchQueue.main.async {
                if let error {
                    completion(.failure(error))
                } else {
                    completion(.success(Response(data: data ?? Data(), status: (resp as? HTTPURLResponse)?.statusCode ?? 0)))
                }
            }
        }.resume()
    }

    /// 中継サーバーに届くか確認する（ペアリング画面用）
    func checkRelay() {
        request("/") { [weak self] result in
            if case .success(let r) = result, r.status == 200 { self?.connected = true } else { self?.connected = false }
        }
    }

    private func connect() {
        ws?.cancel(with: .goingAway, reason: nil)
        ws = nil
        guard let keys else { return }
        let base = relay.replacingOccurrences(of: "https://", with: "wss://").replacingOccurrences(of: "http://", with: "ws://")
        guard let url = URL(string: base + "/r/\(keys.room)/ws") else { return }
        let task = URLSession.shared.webSocketTask(with: url)
        ws = task
        task.resume()
        listen(task)
    }

    private func listen(_ task: URLSessionWebSocketTask) {
        task.receive { [weak self] result in
            DispatchQueue.main.async {
                guard let self, self.ws === task else { return }
                switch result {
                case .success(let message):
                    self.reconnectDelay = 2
                    if case .string(let s) = message, s != "pong" { self.poll() }  // 新着の知らせ
                    self.listen(task)
                case .failure:
                    self.ws = nil
                    let delay = self.reconnectDelay
                    self.reconnectDelay = min(60, delay * 2)
                    DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
                        guard let self, self.started, self.ws == nil else { return }
                        self.connect()
                    }
                }
            }
        }
    }

    // MARK: - 受信（iPhone → Mac）

    private struct Incoming {
        let seq: Int
        let device: String
        let inline: Data?
        /// サーバーが受け取った時刻（ミリ秒）
        let sent: Double
    }

    func poll() {
        guard let keys, !polling else { return }
        polling = true
        request("/r/\(keys.room)/items?after=\(lastSeq)") { [weak self] result in
            guard let self else { return }
            guard case .success(let r) = result, r.status == 200,
                  let obj = try? JSONSerialization.jsonObject(with: r.data) as? [String: Any],
                  let list = obj["items"] as? [[String: Any]] else {
                self.polling = false
                self.connected = false
                return
            }
            let incoming: [Incoming] = list.compactMap { d in
                guard let seq = (d["seq"] as? NSNumber)?.intValue else { return nil }
                let inline = (d["data"] as? String).flatMap { SyncCrypto.fromBase64($0) }
                return Incoming(seq: seq, device: d["dev"] as? String ?? "", inline: inline,
                                sent: (d["t"] as? NSNumber)?.doubleValue ?? 0)
            }
            self.receive(incoming, index: 0, got: 0)
        }
    }

    private func receive(_ list: [Incoming], index: Int, got: Int) {
        guard let keys else { polling = false; return }
        guard index < list.count else {
            polling = false
            connected = true
            if got > 0 { received(got) }
            if list.count >= 50 { poll() }  // まだ続きがあるかもしれない
            return
        }
        let it = list[index]
        func next(_ added: Int) { receive(list, index: index + 1, got: got + added) }

        if it.device == "mac" {  // 自分が置いたもの
            advance(to: it.seq)
            next(0)
            return
        }
        let finish: (Data) -> Void = { [weak self] blob in
            guard let self else { return }
            self.advance(to: it.seq)
            if let opened = self.decrypt(blob), self.accept(opened, device: it.device) {
                self.noteReceived(it)
                next(1)
            } else {
                next(0)
            }
        }
        if let inline = it.inline {
            finish(inline)
        } else {
            request("/r/\(keys.room)/items/\(it.seq)") { [weak self] result in
                guard let self else { return }
                if case .success(let r) = result, r.status == 200 {
                    finish(r.data)
                } else if case .success(let r) = result, r.status == 404 {
                    self.advance(to: it.seq)  // 24時間たって消えた
                    next(0)
                } else {
                    self.polling = false  // 通信に失敗。あとでやり直す（ここまでで止める）
                    self.connected = false
                }
            }
        }
    }

    /// 「最後に受信」の表示を作る。サーバーに届いてから Mac が受け取るまでが短ければ、通知が速く届いている
    private func noteReceived(_ it: Incoming) {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm:ss"
        var text = "最後に受信: " + formatter.string(from: Date())
        let delay = Date().timeIntervalSince1970 - it.sent / 1000
        if it.sent > 0, delay >= 0, delay < 3600 {
            text += String(format: "（サーバーに届いてから %.1f 秒）", delay)
        }
        lastReceived = text
    }

    /// 先頭の1バイトで方式を見分ける（1: 端末で暗号化、2: 高速モード）
    private func decrypt(_ blob: Data) -> SyncCrypto.Opened? {
        guard let keys, let version = blob.first else { return nil }
        if version == 2 {
            guard let quickKey else { return nil }
            return try? SyncCrypto.openQuick(quickKey, blob)
        }
        return try? SyncCrypto.open(keys, blob)
    }

    private func advance(to seq: Int) {
        if seq > lastSeq { lastSeq = seq }
    }

    /// 復号できたものを履歴に入れる
    /// 送ってきた端末の名前（中継サーバーの x-device）を、表示用の名前とアイコン用の ID にする
    private static func deviceLabel(_ device: String) -> (name: String, id: String) {
        let d = device.lowercased()
        if d.hasPrefix("iphone") { return ("iPhone", "ios") }
        if d.hasPrefix("windows") { return ("Windows", "windows") }
        if d.hasPrefix("android") { return ("Android", "android") }
        return (device.isEmpty ? "他の端末" : device, device)
    }

    private func accept(_ opened: SyncCrypto.Opened, device: String) -> Bool {
        let body = opened.body
        let label = Self.deviceLabel(device)
        lastSender = label.name
        switch opened.meta["k"] as? String {
        case "text":
            guard let text = String(data: body, encoding: .utf8), !text.isEmpty else { return false }
            var item = ClipItem(kind: .text)
            item.text = text
            item.app = label.name
            item.appID = label.id
            item.hash = ClipStore.hash(body)
            store.add(item)
            return true
        case "image":
            guard let img = NSImage(data: body) else { return false }
            let isJPEG = body.starts(with: [0xFF, 0xD8])
            let isPNG = body.starts(with: [0x89, 0x50, 0x4E, 0x47])
            // JPEG・PNG はそのまま保存する（写真を PNG にすると大きくなりすぎる）。HEIC などは JPEG にする
            var data = body
            var ext = isJPEG ? "jpg" : "png"
            if !isJPEG && !isPNG {
                if let jpg = ImageUtil.jpegData(img, maxSide: 4096, quality: 0.9) {
                    data = jpg
                    ext = "jpg"
                } else if let png = ImageUtil.pngData(img) {
                    data = png
                }
            }
            var item = ClipItem(kind: .image)
            (item.width, item.height) = ImageUtil.pixelSize(img)
            item.text = opened.meta["name"] as? String ?? ""
            item.app = label.name
            item.appID = label.id
            item.hash = ClipStore.hash(body)
            store.add(item, image: data, imageExt: ext, thumb: ImageUtil.thumbnail(img, maxSide: 360))
            return true
        case "video":
            return acceptVideo(opened, label: label)
        default:
            return false
        }
    }

    /// 動画の小分けの 1 つを受け取る。全部そろったらつないで、履歴に入れる（そろうまでは false）
    private func acceptVideo(_ opened: SyncCrypto.Opened, label: (name: String, id: String)) -> Bool {
        guard VideoParts.store(root: store.partsDir, id: opened.partId, index: opened.index, count: opened.count, data: opened.body) else {
            return false
        }
        var item = ClipItem(kind: .files)
        var name = VideoParts.safeName(opened.meta["name"] as? String ?? "")
        // 拡張子がない（動画と分からない）名前には、形式から拡張子を付ける（Finder・チャットで動画として扱われるように）
        if UTType(filenameExtension: (name as NSString).pathExtension)?.conforms(to: .movie) != true {
            name += (opened.meta["mime"] as? String) == "video/quicktime" ? ".mov" : ".mp4"
        }
        let dest = store.videosDir.appendingPathComponent(item.id.uuidString, isDirectory: true).appendingPathComponent(name)
        guard VideoParts.assemble(root: store.partsDir, id: opened.partId, count: opened.count, to: dest) else { return false }
        item.paths = [dest.path]
        item.text = name
        item.app = label.name
        item.appID = label.id
        item.hash = "video:" + opened.partId
        store.add(item)
        let id = item.id
        Task { @MainActor [weak self] in
            let info = await VideoInfo.load(dest)
            self?.store.updateMedia(id, thumb: info.thumb, width: info.width, height: info.height, duration: info.duration)
        }
        return true
    }

    private func received(_ count: Int) {
        if Settings.syncAutoCopy, let newest = store.items.first {
            paster.copy(newest, plain: false)
        }
        onReceived?(count, lastSender)
    }

    // MARK: - 送信（Mac → iPhone）

    private struct Payload {
        let kind: String
        let name: String
        let mime: String
        let body: Data
        /// 動画のとき、送るファイル（本体は小分けにして読むので、body は空）
        var file: URL?
    }

    private struct SendError: Error {
        let message: String
    }

    /// 選んだ項目を順に、ほかの端末（iPhone・Windows・Android）へ送る（テキストと画像。ファイルは1枚の画像のときだけ）。
    /// quiet が true なら、送れたときは知らせない（自動で送るとき。失敗したときだけ知らせる）
    func send(_ items: [ClipItem], quiet: Bool = false) {
        guard keys != nil else {
            if !quiet { onSent?(false, "先にペアリングしてください") }
            return
        }
        sendNext(items, index: 0, sent: 0, firstError: nil, quiet: quiet)
    }

    private func sendNext(_ items: [ClipItem], index: Int, sent: Int, firstError: String?, quiet: Bool) {
        guard index < items.count else {
            if sent == 0 {
                onSent?(false, firstError ?? "送れませんでした")
            } else if !quiet {
                let note = firstError.map { "（一部は送れませんでした: \($0)）" } ?? ""
                onSent?(true, "\(sent)件を、ほかの端末に送りました\(note)")
            }
            return
        }
        let item = items[index]
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard let self else { return }
            let prepared = self.prepare(item)
            DispatchQueue.main.async {
                func fail(_ message: String) {
                    self.sendNext(items, index: index + 1, sent: sent, firstError: firstError ?? message, quiet: quiet)
                }
                switch prepared {
                case .failure(let e):
                    fail(e.message)
                case .success(let p) where p.kind == "video":
                    guard let file = p.file else { fail("動画を読み込めません"); return }
                    self.lightenVideo(file, name: p.name, mime: p.mime) { send, name, mime, cleanup in
                        self.sendVideo(send, name: name, mime: mime) { error in
                            cleanup()
                            if let error { fail(error) } else {
                                self.sendNext(items, index: index + 1, sent: sent + 1, firstError: firstError, quiet: quiet)
                            }
                        }
                    }
                case .success(let p):
                    guard let keys = self.keys,
                          let sealed = try? SyncCrypto.seal(keys, kind: p.kind, name: p.name, mime: p.mime, body: p.body) else {
                        fail("暗号化できませんでした")
                        return
                    }
                    self.request("/r/\(keys.room)/items", method: "POST", body: sealed) { result in
                        if case .success(let r) = result, r.status == 201 {
                            self.connected = true
                            self.sendNext(items, index: index + 1, sent: sent + 1, firstError: firstError, quiet: quiet)
                        } else {
                            fail("通信できませんでした")
                        }
                    }
                }
            }
        }
    }

    /// 送る前に、動画を軽くする（設定がオンのとき）。軽くできない・しないほうがよいときは、元のまま。
    /// 終わったら done(送るファイル, 名前, 形式, 後片付け) を、メインスレッドで呼ぶ
    private func lightenVideo(_ file: URL, name: String, mime: String,
                              done: @escaping (URL, String, String, @escaping () -> Void) -> Void) {
        guard Settings.syncCompressVideo else { done(file, name, mime, {}); return }
        let sizeText = { (url: URL) -> String in
            ByteCountFormatter.string(fromByteCount: Int64((try? FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber)?.intValue ?? 0), countStyle: .file)
        }
        onStatus?("動画を軽くしています…")
        Task { [weak self] in
            var lastShown = -1.0
            var reason = ""
            let output = await VideoCompressor.compress(file, onProgress: { p in
                guard p - lastShown >= 0.05 || p >= 1 else { return }
                lastShown = p
                DispatchQueue.main.async { self?.onStatus?("動画を軽くしています… \(Int(p * 100))%") }
            }, onSkip: { reason = $0 })
            await MainActor.run {
                guard let self else { return }
                if let output {
                    self.onStatus?("動画を軽くしました（\(sizeText(file)) → \(sizeText(output))）")
                    done(output, VideoPlan.outputName(name), "video/mp4") { try? FileManager.default.removeItem(at: output.deletingLastPathComponent()) }
                } else {
                    if !reason.isEmpty { self.onStatus?(reason) }
                    done(file, name, mime, {})
                }
            }
        }
    }

    /// 動画を約 6MB ずつに分けて、1 つずつ暗号化して送る。終わったら done（失敗したときは、表示するメッセージ）
    private func sendVideo(_ file: URL, name: String, mime: String, done: @escaping (String?) -> Void) {
        guard let keys else { done("先にペアリングしてください"); return }
        let size = ((try? FileManager.default.attributesOfItem(atPath: file.path)[.size] as? NSNumber)?.intValue) ?? 0
        let count = VideoParts.partCount(size: size)
        let id = (0..<8).map { _ in String(format: "%02x", UInt8.random(in: 0...255)) }.joined()
        func post(_ i: Int) {
            guard i < count else { done(nil); return }
            DispatchQueue.global(qos: .userInitiated).async {
                var sealed: Data?
                if let handle = try? FileHandle(forReadingFrom: file) {
                    defer { try? handle.close() }
                    try? handle.seek(toOffset: UInt64(i * VideoParts.partSize))
                    if let part = try? handle.read(upToCount: VideoParts.partSize) {
                        sealed = try? SyncCrypto.sealVideoPart(keys, name: name, mime: mime, id: id, index: i, count: count, size: size, body: part)
                    }
                }
                DispatchQueue.main.async {
                    guard let sealed else { done("動画を読み込めません"); return }
                    self.request("/r/\(keys.room)/items", method: "POST", body: sealed) { result in
                        if case .success(let r) = result, r.status == 201 {
                            self.connected = true
                            post(i + 1)
                        } else {
                            done("通信できませんでした")
                        }
                    }
                }
            }
        }
        post(0)
    }

    private func prepare(_ item: ClipItem) -> Result<Payload, SendError> {
        switch item.kind {
        case .text:
            let body = Data(item.text.utf8)
            guard body.count <= Self.maxBytes else { return .failure(SendError(message: "テキストが大きすぎます")) }
            return .success(Payload(kind: "text", name: "", mime: "text/plain", body: body))
        case .image:
            return imagePayload(at: store.imageURL(item.id), name: item.text.isEmpty ? "画像" : item.text)
        case .files:
            if item.paths.count == 1, item.category == .video {
                let url = URL(fileURLWithPath: item.paths[0])
                let size = (try? FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber)?.intValue
                guard let size else { return .failure(SendError(message: "動画を読み込めません")) }
                guard size <= VideoParts.maxBytes else {
                    return .failure(SendError(message: "動画が大きすぎます（\(VideoParts.maxBytes / 1024 / 1024)MB まで）"))
                }
                let mime = UTType(filenameExtension: url.pathExtension)?.preferredMIMEType ?? "video/mp4"
                return .success(Payload(kind: "video", name: url.lastPathComponent, mime: mime, body: Data(), file: url))
            }
            guard item.paths.count == 1, item.category == .image else {
                return .failure(SendError(message: "テキスト・画像・動画（1 本）以外は送れません"))
            }
            let url = URL(fileURLWithPath: item.paths[0])
            return imagePayload(at: url, name: url.lastPathComponent)
        }
    }

    private func imagePayload(at url: URL, name: String) -> Result<Payload, SendError> {
        guard let data = try? Data(contentsOf: url) else { return .failure(SendError(message: "画像を読み込めません")) }
        let base = (name as NSString).deletingPathExtension
        let isJPEG = data.starts(with: [0xFF, 0xD8])
        let isPNG = data.starts(with: [0x89, 0x50, 0x4E, 0x47])
        if data.count <= Self.maxBytes, isJPEG || isPNG {
            return .success(Payload(kind: "image", name: base + (isJPEG ? ".jpg" : ".png"),
                                    mime: isJPEG ? "image/jpeg" : "image/png", body: data))
        }
        // HEIC や大きすぎる画像は、JPEG にして、収まるまで小さくする
        guard let img = NSImage(data: data) else { return .failure(SendError(message: "画像を読み込めません")) }
        for side in [4096.0, 3072, 2048, 1536] {
            if let jpg = ImageUtil.jpegData(img, maxSide: CGFloat(side), quality: 0.85), jpg.count <= Self.maxBytes {
                return .success(Payload(kind: "image", name: base + ".jpg", mime: "image/jpeg", body: jpg))
            }
        }
        return .failure(SendError(message: "画像が大きすぎます"))
    }
}
