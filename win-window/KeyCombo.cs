// キーの組み合わせ（表示・保存）。画面には触らない
namespace MadoWariWin;

/// ショートカットのキーの組み合わせ。
/// Vk は Windows の仮想キー番号、Mods は RegisterHotKey の修飾キー（下の定数の組み合わせ）
public sealed record KeyCombo(int Vk, int Mods, string Key)
{
    public const int Alt = 0x1, Ctrl = 0x2, Shift = 0x4, Win = 0x8;
    public const int CtrlAlt = Ctrl | Alt;
    public const int AltShift = Alt | Shift;

    public static KeyCombo Of(int vk, int mods, string? key = null) => new(vk, mods, key ?? SpecialName(vk) ?? ((char)vk).ToString());

    /// 表示（例 Ctrl+Alt+←）
    public string Label
    {
        get
        {
            var s = "";
            if ((Mods & Ctrl) != 0) s += "Ctrl+";
            if ((Mods & Alt) != 0) s += "Alt+";
            if ((Mods & Shift) != 0) s += "Shift+";
            if ((Mods & Win) != 0) s += "Win+";
            return s + Key;
        }
    }

    /// Ctrl・Alt・Win のどれかを含むか（Shift だけ・修飾なしは、普段の入力とぶつかるので使わない）
    public bool HasModifier => (Mods & (Ctrl | Alt | Win)) != 0;

    /// ファンクションキー（修飾キーなしでも登録してよいキー）か
    public bool IsFunctionKey => Vk >= 0x70 && Vk <= 0x87;

    /// 文字ではないキーの名前（文字・数字のキーは null）
    public static string? SpecialName(int vk) => vk switch
    {
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x0D => "Enter",
        0x08 => "BackSpace",
        0x2E => "Delete",
        0x2D => "Insert",
        0x20 => "Space",
        0x09 => "Tab",
        0x1B => "Esc",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        _ => null,
    };
}
