// ショートカットの一覧。登録（TrayApp）・メニュー・設定画面・madowari:// で同じものを使う。
// id は Mac 版 Shortcuts.swift と同じで、madowari://run/<id> の公開名でもあるので、あとで変えない。
namespace MadoWariWin;

public enum ActionKind
{
    Snap,     // 場所へ（続けて押すと Zones の順に切り替わる）
    Half,     // 今の列の上半分・下半分
    Display,  // 隣の画面へ（Step: -1 左、+1 右）
    Undo,
    Panel,    // 配置パネル（段階 2）
    Ai,       // AI と並べる（段階 2）
    Preset,   // 配置プリセット（段階 2。Step が番号、0 始まり）
    Tidy,     // この画面を整理（段階 3）
    Focus,    // 隣のウィンドウへ移る（段階 3）
    Swap,     // 入れ替え（段階 3）
}

public sealed record Shortcut(string Id, string Title, ActionKind Kind, KeyCombo? Default)
{
    public NamedZone[] Zones { get; init; } = Array.Empty<NamedZone>();
    public int Step { get; init; }
    public bool Top { get; init; }
    public Direction Direction { get; init; }

    /// いまの版で使えるか。まだ作っていない操作のキーは登録しない（ほかのアプリの邪魔をしないように）
    public bool Ready => Kind is ActionKind.Snap or ActionKind.Half or ActionKind.Display or ActionKind.Undo;

    static KeyCombo Key(int vk, int mods = KeyCombo.CtrlAlt) => KeyCombo.Of(vk, mods);

    static Shortcut Snap(string id, char key, string title, params NamedZone[] zones) =>
        new(id, title, ActionKind.Snap, Key(key)) { Zones = zones };

    static Shortcut Focus(string id, char key, string title, Direction dir) =>
        new(id, title, ActionKind.Focus, Key(key, KeyCombo.CtrlAlt | KeyCombo.Shift)) { Direction = dir };

    public static readonly Shortcut[] WindowKeys =
    {
        Snap("left", 'Q', "左半分 → 左 2/3 → 左 1/3（押すたびに切り替え）",
            NamedZone.LeftHalf, NamedZone.LeftTwoThirds, NamedZone.LeftThird),
        Snap("right", 'R', "右半分 → 右 2/3 → 右 1/3（押すたびに切り替え）",
            NamedZone.RightHalf, NamedZone.RightTwoThirds, NamedZone.RightThird),
        new("up", "今の列の上半分 → 横幅いっぱいの上半分", ActionKind.Half, Key(0x26)) { Top = true },
        new("down", "今の列の下半分 → 横幅いっぱいの下半分", ActionKind.Half, Key(0x28)),
        Snap("third-left", 'D', "左 1/3 → 左 1/3 の上 → 下",
            NamedZone.LeftThird, NamedZone.LeftThirdTop, NamedZone.LeftThirdBottom),
        Snap("third-center", 'F', "中央 1/3 → 中央 1/3 の上 → 下",
            NamedZone.CenterThird, NamedZone.CenterThirdTop, NamedZone.CenterThirdBottom),
        Snap("third-right", 'G', "右 1/3 → 右 1/3 の上 → 下",
            NamedZone.RightThird, NamedZone.RightThirdTop, NamedZone.RightThirdBottom),
        Snap("two-left", 'E', "左 2/3", NamedZone.LeftTwoThirds),
        Snap("two-right", 'T', "右 2/3", NamedZone.RightTwoThirds),
        Snap("center", 'C', "中央 1/2 → 中央に大きく", NamedZone.CenterHalf, NamedZone.Center),
        Snap("top-left", 'U', "左上 1/4", NamedZone.TopLeft),
        Snap("top-right", 'I', "右上 1/4", NamedZone.TopRight),
        Snap("bottom-left", 'J', "左下 1/4", NamedZone.BottomLeft),
        Snap("bottom-right", 'K', "右下 1/4", NamedZone.BottomRight),
        Snap("maximize", 'X', "全体（最大化）", NamedZone.Maximize),
        // 左の画面へは、初期のキーなし（Ctrl+Alt+←→ は Komorebi が使うため。設定で割り当てられる）
        new("display-left", "左の画面へ移す（同じ割合で）", ActionKind.Display, null) { Step = -1 },
        // Mac の ⌃⌥⇥ は、Windows が Ctrl+Alt+Tab を使うので Ctrl+Alt+B にする
        new("display-right", "隣の画面へ移す（同じ割合で。順番に回る）", ActionKind.Display, Key('B')) { Step = 1 },
        new("undo", "元に戻す", ActionKind.Undo, Key('Z')),
        // Ctrl+Alt+S はクリップ棚が使うので Alt+Shift+S
        new("swap", "隣のウィンドウと場所を入れ替える", ActionKind.Swap, Key('S', KeyCombo.AltShift)),
        Focus("focus-left", 'A', "左のウィンドウへ移る", Direction.Left),
        Focus("focus-right", 'D', "右のウィンドウへ移る", Direction.Right),
        Focus("focus-up", 'W', "上のウィンドウへ移る", Direction.Up),
        Focus("focus-down", 'S', "下のウィンドウへ移る", Direction.Down),
    };

    public static readonly Shortcut[] ToolKeys =
    {
        new("panel", "配置パネルを開く", ActionKind.Panel, Key('W')),
        new("ai", "AI と並べる", ActionKind.Ai, Key('A')),
        new("tidy", "この画面を整理", ActionKind.Tidy, Key('V')),
    };

    /// 配置プリセット 1〜9。Ctrl+Alt+数字は Komorebi が使うので Alt+Shift+数字
    public static readonly Shortcut[] PresetKeys = Enumerable.Range(1, 9)
        .Select(n => new Shortcut("preset" + n, "配置プリセット " + n, ActionKind.Preset,
            KeyCombo.Of('0' + n, KeyCombo.AltShift)) { Step = n - 1 })
        .ToArray();

    public static readonly Shortcut[] All = WindowKeys.Concat(ToolKeys).Concat(PresetKeys).ToArray();

    public static Shortcut? Named(string id) => All.FirstOrDefault(s => s.Id == id);
}
