import AppKit

/// スニペットを作る・直す窓
enum SnippetEditor {
    /// 保存を押したら (名前, 本文)。キャンセル・本文が空なら nil
    static func run(heading: String, title: String, text: String) -> (title: String, text: String)? {
        // メニューバーだけのアプリは「編集」メニューがないと ⌘C・⌘V が効かないので、この窓の間だけ用意する
        // （出したままにすると、パネルの ⌘A などが効かなくなる）
        let oldMenu = NSApp.mainMenu
        NSApp.mainMenu = editMenu()
        defer { NSApp.mainMenu = oldMenu }

        let alert = NSAlert()
        alert.messageText = heading
        alert.informativeText = "名前が空なら、本文の最初の行を使います。保存は ⌘Return。"
        alert.addButton(withTitle: "保存")
        alert.addButton(withTitle: "キャンセル")
        alert.buttons[0].keyEquivalent = "\r"
        alert.buttons[0].keyEquivalentModifierMask = .command  // Return は本文の改行に使う
        alert.buttons[1].keyEquivalent = "\u{1b}"

        let box = NSView(frame: NSRect(x: 0, y: 0, width: 420, height: 220))
        let name = NSTextField(frame: NSRect(x: 0, y: 194, width: 420, height: 24))
        name.placeholderString = "名前"
        name.stringValue = title
        let scroll = NSTextView.scrollableTextView()
        scroll.frame = NSRect(x: 0, y: 0, width: 420, height: 184)
        scroll.borderType = .bezelBorder
        let body = scroll.documentView as! NSTextView
        body.isRichText = false
        body.allowsUndo = true
        body.font = .systemFont(ofSize: 13)
        body.isAutomaticQuoteSubstitutionEnabled = false  // " や - を勝手に変えない
        body.isAutomaticDashSubstitutionEnabled = false
        body.string = text
        box.addSubview(name)
        box.addSubview(scroll)
        name.nextKeyView = body
        alert.accessoryView = box

        NSApp.activate(ignoringOtherApps: true)
        alert.window.initialFirstResponder = text.isEmpty ? body : name
        guard alert.runModal() == .alertFirstButtonReturn else { return nil }
        let result = body.string
        if result.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return nil }
        return (name.stringValue, result)
    }

    private static func editMenu() -> NSMenu {
        let edit = NSMenu(title: "編集")
        edit.addItem(withTitle: "取り消す", action: Selector(("undo:")), keyEquivalent: "z")
        edit.addItem(withTitle: "カット", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: "コピー", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "ペースト", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "すべてを選択", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        let main = NSMenu()
        let item = NSMenuItem()
        item.submenu = edit
        main.addItem(item)
        return main
    }
}
