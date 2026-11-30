import Foundation

/// 動画の小分け送受信（中継サーバーは 1 件 8MB までなので、動画は約 6MB ずつに分けて、1 つずつ暗号化して送る）。
/// 受け取った側は、届いた分をファイルに置いていき、全部そろったら 1 つにつなぐ（途中でアプリを閉じても続きから）。
/// Foundation だけで書いてあり、GitHub Actions で単体テストする。
enum VideoParts {
    /// 1 つ分の大きさ（中継サーバーの上限 8MB に、暗号化の分の余裕を持たせる）
    static let partSize = 6 * 1024 * 1024
    /// 送れる動画の大きさ（これを超える動画は送らない）
    static let maxBytes = 64 * 1024 * 1024
    /// 何個までに分けた動画を受け取るか（64MB ÷ 6MB で 11 個。余裕を見て）
    static let maxParts = 16

    /// 全部で何個に分けるか（空は 1 個）
    static func partCount(size: Int) -> Int { max(1, (size + partSize - 1) / partSize) }

    /// 動画の ID は 16 桁の 16 進数（フォルダ名に使うので、これ以外は受け取らない）
    static func isValidId(_ id: String) -> Bool {
        id.count == 16 && id.allSatisfy { "0123456789abcdef".contains($0) }
    }

    /// 届いた名前を、保存してよいファイル名にする（フォルダの区切りなどを除く。空なら「動画.mp4」）
    static func safeName(_ name: String) -> String {
        var s = name.components(separatedBy: CharacterSet(charactersIn: "/\\:*?\"<>|\0")).joined(separator: "_")
        s = s.trimmingCharacters(in: .whitespacesAndNewlines)
        while s.hasPrefix(".") { s.removeFirst() }
        if s.isEmpty { s = "動画.mp4" }
        if s.count > 120 {
            let ext = (s as NSString).pathExtension
            s = String(s.prefix(100)) + (ext.isEmpty || ext.count > 8 ? "" : "." + ext)
        }
        return s
    }

    /// 届いた 1 つ分を、root/<id>/<番号>.part に置く。全部そろったら true。
    /// 番号・個数・ID が正しくないもの、すでにそろっている番号は無視する（false）
    static func store(root: URL, id: String, index: Int, count: Int, data: Data) -> Bool {
        guard isValidId(id), (1...maxParts).contains(count), (0..<count).contains(index) else { return false }
        let dir = root.appendingPathComponent(id, isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        // 個数を覚えておく（途中で食い違うものは無視する）
        let countFile = dir.appendingPathComponent("count")
        if let saved = try? String(contentsOf: countFile, encoding: .utf8), Int(saved) != count { return false }
        try? String(count).write(to: countFile, atomically: true, encoding: .utf8)
        let file = dir.appendingPathComponent("\(index).part")
        if !FileManager.default.fileExists(atPath: file.path) {
            guard (try? data.write(to: file, options: .atomic)) != nil else { return false }
        }
        return (0..<count).allSatisfy { FileManager.default.fileExists(atPath: dir.appendingPathComponent("\($0).part").path) }
    }

    /// そろった分を番号順につないで dest に書き、置いてあった分を消す。成功したら true
    static func assemble(root: URL, id: String, count: Int, to dest: URL) -> Bool {
        let dir = root.appendingPathComponent(id, isDirectory: true)
        let fm = FileManager.default
        try? fm.createDirectory(at: dest.deletingLastPathComponent(), withIntermediateDirectories: true)
        fm.createFile(atPath: dest.path, contents: nil)
        guard let out = try? FileHandle(forWritingTo: dest) else { return false }
        defer { try? out.close() }
        for i in 0..<count {
            guard let part = try? Data(contentsOf: dir.appendingPathComponent("\(i).part")) else {
                try? fm.removeItem(at: dest)
                return false
            }
            out.write(part)
        }
        try? fm.removeItem(at: dir)
        return true
    }

    /// 途中のまま 24 時間以上たったもの（相手が送るのをやめたなど）を消す
    static func removeStale(root: URL, olderThan seconds: TimeInterval = 24 * 3600) {
        let fm = FileManager.default
        guard let dirs = try? fm.contentsOfDirectory(at: root, includingPropertiesForKeys: [.contentModificationDateKey]) else { return }
        for d in dirs {
            let modified = (try? d.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate ?? Date()
            if Date().timeIntervalSince(modified) > seconds { try? fm.removeItem(at: d) }
        }
    }
}
