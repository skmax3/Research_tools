// 配置パネルで選ぶ「配置案」のひな形（Mac 版 Layouts.swift と同じ。段階 2 で使う）
namespace MadoWariWin;

public sealed record LayoutTemplate(string Id, string Name, Zone[] Zones, bool[]? FullScreen = null)
{
    public bool IsFullScreen(int i) => FullScreen is not null && i < FullScreen.Length && FullScreen[i];

    static Zone Z(NamedZone n) => n.Zone();

    public static readonly LayoutTemplate[] BuiltIn =
    {
        new("max", "1 つを大きく", new[] { Z(NamedZone.Maximize) }),
        new("full", "最大化", new[] { Z(NamedZone.Maximize) }, new[] { true }),
        new("halves", "左右に半分ずつ", new[] { Z(NamedZone.LeftHalf), Z(NamedZone.RightHalf) }),
        new("third-two", "1/3 ＋ 2/3", new[] { Z(NamedZone.LeftThird), Z(NamedZone.RightTwoThirds) }),
        new("two-third", "2/3 ＋ 1/3", new[] { Z(NamedZone.LeftTwoThirds), Z(NamedZone.RightThird) }),
        new("thirds", "3 列", new[] { Z(NamedZone.LeftThird), Z(NamedZone.CenterThird), Z(NamedZone.RightThird) }),
        new("quarter-half", "1/4 ＋ 1/2 ＋ 1/4", new[] { Z(NamedZone.LeftQuarter), Z(NamedZone.CenterHalf), Z(NamedZone.RightQuarter) }),
        new("third-stack", "1/3 ＋ 2/3 を上下", new[] { Z(NamedZone.LeftThird),
            new Zone(1.0 / 3, 0, 2.0 / 3, 0.5), new Zone(1.0 / 3, 0.5, 2.0 / 3, 0.5) }),
        new("thirds-right-stack", "3 列（右を上下）", new[] { Z(NamedZone.LeftThird), Z(NamedZone.CenterThird),
            Z(NamedZone.RightThirdTop), Z(NamedZone.RightThirdBottom) }),
        new("six", "6 分割（3 列 × 上下）", new[] { Z(NamedZone.LeftThirdTop), Z(NamedZone.CenterThirdTop), Z(NamedZone.RightThirdTop),
            Z(NamedZone.LeftThirdBottom), Z(NamedZone.CenterThirdBottom), Z(NamedZone.RightThirdBottom) }),
        new("four", "4 分割", new[] { Z(NamedZone.TopLeft), Z(NamedZone.TopRight), Z(NamedZone.BottomLeft), Z(NamedZone.BottomRight) }),
        new("rows", "上下に半分ずつ", new[] { Z(NamedZone.TopHalf), Z(NamedZone.BottomHalf) }),
    };

    /// 重なっている枠があるか（テスト用）
    public bool HasOverlap
    {
        get
        {
            for (var i = 0; i < Zones.Length; i++)
                for (var j = i + 1; j < Zones.Length; j++)
                {
                    Zone a = Zones[i], b = Zones[j];
                    var w = Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X);
                    var h = Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y);
                    if (w > 0.001 && h > 0.001) return true;
                }
            return false;
        }
    }
}
