import Combine
import Foundation

/// スニペット（よく使う定型文）の1件
struct Snippet: Codable, Identifiable, Equatable {
    var id = UUID()
    var title: String
    var text: String
}

/// スニペットの保存（~/Library/Application Support/ClipShelf/snippets.json）。Mac の中だけに保存し、外部には送らない。
/// 画面を持たない（GitHub Actions で単体テストする）
final class SnippetStore: ObservableObject {
    @Published private(set) var items: [Snippet] = []
    private let url: URL

    init(url: URL) { self.url = url }

    /// 名前の順（番号を頭に付けると、好きな順に並べられる）
    var sorted: [Snippet] {
        items.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }
    }

    func load() {
        guard let data = try? Data(contentsOf: url) else { return }
        if let list = try? JSONDecoder().decode([Snippet].self, from: data) {
            items = list
        } else {
            // 壊れていたら、次の保存で上書きして消してしまわないように、別の名前で残す
            try? data.write(to: url.appendingPathExtension("broken"))
        }
    }

    private func save() {
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        encoder.outputFormatting = .prettyPrinted
        if let data = try? encoder.encode(items) {
            try? data.write(to: url, options: .atomic)
        }
    }

    /// 名前が空なら、本文の最初の行を使う
    static func defaultTitle(_ text: String) -> String {
        let line = text.split(separator: "\n")
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .first { !$0.isEmpty } ?? ""
        return line.count > 20 ? String(line.prefix(20)) + "…" : line
    }

    private static func name(_ title: String, _ text: String) -> String {
        let t = title.trimmingCharacters(in: .whitespacesAndNewlines)
        return t.isEmpty ? defaultTitle(text) : t
    }

    @discardableResult
    func add(title: String, text: String) -> Snippet {
        let s = Snippet(title: Self.name(title, text), text: text)
        items.append(s)
        save()
        return s
    }

    func update(_ id: UUID, title: String, text: String) {
        guard let i = items.firstIndex(where: { $0.id == id }) else { return }
        items[i].title = Self.name(title, text)
        items[i].text = text
        save()
    }

    func delete(_ ids: Set<UUID>) {
        let before = items.count
        items.removeAll { ids.contains($0.id) }
        if items.count != before { save() }
    }
}
