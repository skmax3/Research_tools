// 場所と枠の計算（Mac 版 mac-window/Sources/Geometry.swift と同じ値・同じ結果になるようにする）。
// 画面にも Win32 にも触らないので、win-window.Tests で確かめられる。
// 座標はすべて「左上原点・下向きが +y」。アプリ本体では物理ピクセル。
namespace MadoWariWin;

/// 四角（左上の位置と大きさ）
public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;

    /// 重なっている面積（重なりがなければ 0）
    public double OverlapArea(Box o)
    {
        var w = Math.Min(MaxX, o.MaxX) - Math.Max(X, o.X);
        var h = Math.Min(MaxY, o.MaxY) - Math.Max(Y, o.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }
}

/// 画面の中の「場所」。画面（タスクバーを除いた範囲）を 1×1 とした割合で表す。
/// 左上が (0, 0)、右下が (1, 1)。例: 左 1/3 = Zone(0, 0, 1/3, 1)
public sealed record Zone(double X, double Y, double W, double H)
{
    /// ほぼ同じ場所か（保存した値の丸め誤差を許す）
    public bool IsClose(Zone o, double tol = 0.01) =>
        Math.Abs(X - o.X) < tol && Math.Abs(Y - o.Y) < tol && Math.Abs(W - o.W) < tol && Math.Abs(H - o.H) < tol;
}

/// 名前の付いた場所（ショートカット・プリセットで使う）
public enum NamedZone
{
    LeftHalf, RightHalf, TopHalf, BottomHalf,
    LeftThird, CenterThird, RightThird, LeftTwoThirds, RightTwoThirds,
    LeftQuarter, CenterHalf, RightQuarter,
    LeftThirdTop, LeftThirdBottom, CenterThirdTop, CenterThirdBottom, RightThirdTop, RightThirdBottom,
    TopLeft, TopRight, BottomLeft, BottomRight,
    Maximize, Center,
}

public static class NamedZones
{
    public static readonly NamedZone[] All = Enum.GetValues<NamedZone>();

    public static string Title(this NamedZone z) => z switch
    {
        NamedZone.LeftHalf => "左半分",
        NamedZone.RightHalf => "右半分",
        NamedZone.TopHalf => "上半分",
        NamedZone.BottomHalf => "下半分",
        NamedZone.LeftThird => "左 1/3",
        NamedZone.CenterThird => "中央 1/3",
        NamedZone.RightThird => "右 1/3",
        NamedZone.LeftTwoThirds => "左 2/3",
        NamedZone.RightTwoThirds => "右 2/3",
        NamedZone.LeftQuarter => "左 1/4",
        NamedZone.CenterHalf => "中央 1/2",
        NamedZone.RightQuarter => "右 1/4",
        NamedZone.LeftThirdTop => "左 1/3 の上",
        NamedZone.LeftThirdBottom => "左 1/3 の下",
        NamedZone.CenterThirdTop => "中央 1/3 の上",
        NamedZone.CenterThirdBottom => "中央 1/3 の下",
        NamedZone.RightThirdTop => "右 1/3 の上",
        NamedZone.RightThirdBottom => "右 1/3 の下",
        NamedZone.TopLeft => "左上 1/4",
        NamedZone.TopRight => "右上 1/4",
        NamedZone.BottomLeft => "左下 1/4",
        NamedZone.BottomRight => "右下 1/4",
        NamedZone.Maximize => "全体（最大化）",
        _ => "中央に大きく",
    };

    public static Zone Zone(this NamedZone z)
    {
        const double t = 1.0 / 3.0;
        return z switch
        {
            NamedZone.LeftHalf => new(0, 0, 0.5, 1),
            NamedZone.RightHalf => new(0.5, 0, 0.5, 1),
            NamedZone.TopHalf => new(0, 0, 1, 0.5),
            NamedZone.BottomHalf => new(0, 0.5, 1, 0.5),
            NamedZone.LeftThird => new(0, 0, t, 1),
            NamedZone.CenterThird => new(t, 0, t, 1),
            NamedZone.RightThird => new(2 * t, 0, t, 1),
            NamedZone.LeftTwoThirds => new(0, 0, 2 * t, 1),
            NamedZone.RightTwoThirds => new(t, 0, 2 * t, 1),
            NamedZone.LeftQuarter => new(0, 0, 0.25, 1),
            NamedZone.CenterHalf => new(0.25, 0, 0.5, 1),
            NamedZone.RightQuarter => new(0.75, 0, 0.25, 1),
            NamedZone.LeftThirdTop => new(0, 0, t, 0.5),
            NamedZone.LeftThirdBottom => new(0, 0.5, t, 0.5),
            NamedZone.CenterThirdTop => new(t, 0, t, 0.5),
            NamedZone.CenterThirdBottom => new(t, 0.5, t, 0.5),
            NamedZone.RightThirdTop => new(2 * t, 0, t, 0.5),
            NamedZone.RightThirdBottom => new(2 * t, 0.5, t, 0.5),
            NamedZone.TopLeft => new(0, 0, 0.5, 0.5),
            NamedZone.TopRight => new(0.5, 0, 0.5, 0.5),
            NamedZone.BottomLeft => new(0, 0.5, 0.5, 0.5),
            NamedZone.BottomRight => new(0.5, 0.5, 0.5, 0.5),
            NamedZone.Maximize => new(0, 0, 1, 1),
            _ => new(0.2, 0.1, 0.6, 0.8),
        };
    }

    /// その場所に名前があれば返す
    public static NamedZone? Named(Zone z)
    {
        foreach (var n in All)
            if (n.Zone().IsClose(z)) return n;
        return null;
    }
}

public static class Geometry
{
    static double Round(double v) => Math.Round(v, MidpointRounding.AwayFromZero);

    /// 場所 z に置くときのウィンドウの枠。ウィンドウどうしの間は gap、画面の端との間は edge（省略すると gap）
    public static Box Frame(Zone z, Box area, double gap, double? edge = null)
    {
        var e = edge ?? gap;
        const double eps = 0.002;
        var x0 = area.X + z.X * area.Width;
        var x1 = area.X + (z.X + z.W) * area.Width;
        var y0 = area.Y + z.Y * area.Height;
        var y1 = area.Y + (z.Y + z.H) * area.Height;
        var l = z.X <= eps ? e : gap / 2;
        var r = z.X + z.W >= 1 - eps ? e : gap / 2;
        var t = z.Y <= eps ? e : gap / 2;
        var b = z.Y + z.H >= 1 - eps ? e : gap / 2;
        // 端を別々に丸めて、隣のウィンドウとの間がずれないようにする
        double left = Round(x0 + l), right = Round(x1 - r);
        double top = Round(y0 + t), bottom = Round(y1 - b);
        return new Box(left, top, Math.Max(40, right - left), Math.Max(40, bottom - top));
    }

    /// ウィンドウの枠 → 画面の中の割合（今の配置を保存するとき・別の画面へ移すとき）。
    /// 画面の端から snap 以内なら、端にぴったり付いているとみなす
    public static Zone ZoneFor(Box f, Box area, double snap = 0.02)
    {
        static double Clamp(double v) => Math.Min(Math.Max(v, 0), 1);
        var x0 = Clamp((f.X - area.X) / area.Width);
        var x1 = Clamp((f.MaxX - area.X) / area.Width);
        var y0 = Clamp((f.Y - area.Y) / area.Height);
        var y1 = Clamp((f.MaxY - area.Y) / area.Height);
        if (x0 < snap) x0 = 0;
        if (y0 < snap) y0 = 0;
        if (x1 > 1 - snap) x1 = 1;
        if (y1 > 1 - snap) y1 = 1;
        // よく使う区切り（1/4, 1/3, 1/2, 2/3, 3/4）の近く（約 1 マス分のすき間）なら、そこに合わせる
        double[] marks = { 0.25, 1.0 / 3.0, 0.5, 2.0 / 3.0, 0.75 };
        double ToMark(double v)
        {
            foreach (var m in marks)
                if (Math.Abs(v - m) < 0.008) return m;
            return Round(v * 1000) / 1000;
        }
        x0 = ToMark(x0); x1 = ToMark(x1); y0 = ToMark(y0); y1 = ToMark(y1);
        return new Zone(x0, y0, Math.Max(0.05, x1 - x0), Math.Max(0.05, y1 - y0));
    }

    /// 2 つの枠がほぼ同じか（アプリによっては指定どおりの大きさにならないので、少しの差は許す）
    public static bool ApproxEqual(Box a, Box b, double tol = 12) =>
        Math.Abs(a.X - b.X) <= tol && Math.Abs(a.Y - b.Y) <= tol
        && Math.Abs(a.Width - b.Width) <= tol && Math.Abs(a.Height - b.Height) <= tol;

    /// 同じキーを続けて押したときに切り替える：今の枠が候補 i と同じなら i+1、どれとも違えば 0
    public static int NextIndex(Box current, IReadOnlyList<Box> candidates, double tol = 12)
    {
        for (var i = 0; i < candidates.Count; i++)
            if (ApproxEqual(candidates[i], current, tol)) return (i + 1) % candidates.Count;
        return 0;
    }

    /// ウィンドウがいちばん多く重なっている画面の番号（重なりがなければ中心がいちばん近い画面）
    public static int BestScreenIndex(Box f, IReadOnlyList<Box> screens)
    {
        if (screens.Count == 0) return 0;
        var best = 0;
        var bestArea = -1.0;
        for (var i = 0; i < screens.Count; i++)
        {
            var a = screens[i].OverlapArea(f);
            if (a > bestArea) { best = i; bestArea = a; }
        }
        if (bestArea > 0) return best;
        double Dist(Box s) => Math.Sqrt(Math.Pow(s.MidX - f.MidX, 2) + Math.Pow(s.MidY - f.MidY, 2));
        var near = 0;
        for (var i = 1; i < screens.Count; i++)
            if (Dist(screens[i]) < Dist(screens[near])) near = i;
        return near;
    }

    /// 今の場所 z の「列」の中で上半分・下半分にする。すでにそうなっていれば横幅いっぱいの上半分・下半分
    public static Zone VerticalHalf(Zone z, bool top)
    {
        var y = top ? 0.0 : 0.5;
        var inColumn = new Zone(z.X, y, z.W, 0.5);
        return z.IsClose(inColumn) ? new Zone(0, y, 1, 0.5) : inColumn;
    }

    /// マス目（cols × rows）の (c0, r0) から (c1, r1) までをドラッグしたときの場所
    public static Zone GridZone(int c0, int r0, int c1, int r1, int cols, int rows)
    {
        int a = Math.Max(0, Math.Min(c0, c1)), b = Math.Min(cols - 1, Math.Max(c0, c1));
        int p = Math.Max(0, Math.Min(r0, r1)), q = Math.Min(rows - 1, Math.Max(r0, r1));
        return new Zone((double)a / cols, (double)p / rows, (double)(b - a + 1) / cols, (double)(q - p + 1) / rows);
    }

    /// 図の上の点（0〜width, 0〜height）がどのマスか
    public static (int C, int R) Cell(double x, double y, double width, double height, int cols, int rows)
    {
        var c = (int)(x / Math.Max(width, 1) * cols);
        var r = (int)(y / Math.Max(height, 1) * rows);
        return (Math.Clamp(c, 0, cols - 1), Math.Clamp(r, 0, rows - 1));
    }

    /// ウィンドウが最小サイズのせいで画面からはみ出したら、内側へずらした位置にする（大きさは変えない）
    public static Box KeepInside(Box f, Box area)
    {
        var x = Math.Max(area.X, Math.Min(f.X, area.MaxX - f.Width));
        var y = Math.Max(area.Y, Math.Min(f.Y, area.MaxY - f.Height));
        return f with { X = x, Y = y };
    }
}

// ---- アプリの最小サイズに合わせて並びを直す ----

/// 配置案の枠 1 つに、入れたアプリが収まるか
public enum SlotFit
{
    Ok,        // そのまま入る
    Adjusted,  // 枠より大きくしかできないが、隣を細くすれば重ならない
    Overlap,   // どうしても重なる（最小の合計が画面より大きい）
}

/// アプリによっては「これ以上狭くできない」最小の幅があり、1/3 より広いまま残って隣に重なる。
/// そのときは、狭くできるほかの列を細くして、全体を画面に収める。
public static class Fit
{
    /// 1 方向（横なら x と幅）の並び直し。
    /// starts / sizes: 各ウィンドウの場所（割合）。mins: 必要な大きさ（割合。分からない・足りているものは 0）
    public static (double[] Starts, double[] Sizes) RefitLine(double[] starts, double[] sizes, double[] mins)
    {
        const double eps = 1e-6;
        // 境目（列の区切り）の一覧
        var edges = new List<double>();
        for (var i = 0; i < starts.Length; i++)
            foreach (var v in new[] { starts[i], starts[i] + sizes[i] })
                if (!edges.Any(e => Math.Abs(e - v) < 1e-4)) edges.Add(v);
        edges.Sort();
        if (edges.Count < 2) return (starts, sizes);
        int Index(double v) => Math.Max(0, edges.FindIndex(e => Math.Abs(e - v) < 1e-4));
        var spans = starts.Select((s, i) => (From: Index(s), To: Index(s + sizes[i]))).ToArray();
        var cols = Enumerable.Range(1, edges.Count - 1).Select(i => edges[i] - edges[i - 1]).ToArray();
        const double floor = 0.05;  // 列をこれ以上は細くしない（割合）

        double Sum((int From, int To) s)
        {
            var total = 0.0;
            for (var k = s.From; k < s.To; k++) total += cols[k];
            return total;
        }

        var changed = false;
        for (var round = 0; round < 20; round++)
        {
            // いちばん足りないウィンドウ
            var worst = -1;
            var need = eps;
            for (var j = 0; j < spans.Length; j++)
            {
                var d = mins[j] - Sum(spans[j]);
                if (d > need) { worst = j; need = d; }
            }
            if (worst < 0) break;
            var mine = spans[worst];
            bool Mine(int k) => k >= mine.From && k < mine.To;
            // ほかの列が細くなれる量（その列を含むウィンドウの余裕と、列の最小）
            var slack = new double[cols.Length];
            for (var k = 0; k < cols.Length; k++)
            {
                if (Mine(k)) continue;
                var s = cols[k] - floor;
                for (var j = 0; j < spans.Length; j++)
                    if (k >= spans[j].From && k < spans[j].To && mins[j] > 0) s = Math.Min(s, Sum(spans[j]) - mins[j]);
                slack[k] = Math.Max(s, 0);
            }
            var all = slack.Sum();
            if (all <= eps) break;
            var take = Math.Min(need, all);
            for (var k = 0; k < cols.Length; k++) cols[k] -= slack[k] / all * take;
            var myWidth = Sum(mine);
            for (var k = mine.From; k < mine.To; k++)
                cols[k] += myWidth > eps ? take * cols[k] / myWidth : take / (mine.To - mine.From);
            changed = true;
            if (take < need - eps) break;
        }
        if (!changed) return (starts, sizes);
        var next = new List<double> { edges[0] };
        foreach (var c in cols) next.Add(next[^1] + c);
        return (spans.Select(s => next[s.From]).ToArray(), spans.Select(s => next[s.To] - next[s.From]).ToArray());
    }

    /// 場所の一覧と、ウィンドウに必要な幅・高さ（割合。0 は「足りている」）から、直した場所を返す
    public static Zone[] Refit(IReadOnlyList<Zone> zones, double[] minW, double[] minH)
    {
        var x = RefitLine(zones.Select(z => z.X).ToArray(), zones.Select(z => z.W).ToArray(), minW);
        var y = RefitLine(zones.Select(z => z.Y).ToArray(), zones.Select(z => z.H).ToArray(), minH);
        return zones.Select((_, i) => new Zone(x.Starts[i], y.Starts[i], x.Sizes[i], y.Sizes[i])).ToArray();
    }

    /// 最小サイズを、場所の割合に直す。枠に入るなら 0
    public static double Fraction(double minPt, double zoneSize, double frameSize, double areaSize) =>
        minPt > frameSize + 1 && areaSize > 0 ? zoneSize + (minPt - frameSize) / areaSize : 0;

    /// 枠ごとに、収まるか・隣を細くすれば収まるか・重なるかを調べる
    public static SlotFit[] Check(IReadOnlyList<Zone> zones, double[] minW, double[] minH)
    {
        const double e = 1e-4;
        var fitted = Refit(zones, minW, minH);
        return zones.Select((z, i) =>
            fitted[i].W < minW[i] - e || fitted[i].H < minH[i] - e ? SlotFit.Overlap
            : z.W < minW[i] - e || z.H < minH[i] - e ? SlotFit.Adjusted
            : SlotFit.Ok).ToArray();
    }

    /// 最小の幅から、おすすめの幅を選ぶ。choices は狭い順の（名前, その幅）。どれにも入らなければ null
    public static string? Recommend(double minWidth, IEnumerable<(string Name, double Width)> choices) =>
        choices.Where(c => c.Width + 1 >= minWidth).Select(c => c.Name).FirstOrDefault();
}

// ---- 整理・隣のウィンドウ（段階 3 で使う） ----

/// ほかのアプリを片づけてよいか。ほかの画面にもウィンドウがあるアプリは、そちらで使っているかもしれないので片づけない
public static class HideRule
{
    public static bool ShouldHide(IReadOnlyList<Box> onScreen, IReadOnlyList<Box> screens, int target, int offScreen, int minimized)
    {
        if (onScreen.Count == 0 || screens.Count == 0) return false;
        if (offScreen > minimized) return false;
        return onScreen.All(f => Geometry.BestScreenIndex(f, screens) == target);
    }
}

/// 「この画面を整理」：手前から keep 個を残し、残りのうち片づけられるものを返す
public static class TidyRule
{
    public static List<T> ToHide<T>(IReadOnlyList<T> order, ISet<T> hideable, int keep) =>
        order.Skip(Math.Max(keep, 1)).Where(hideable.Contains).ToList();
}

public enum Direction { Left, Right, Up, Down }

public static class Neighbor
{
    /// from の枠から見て、dir の方向でいちばん近い枠の番号。
    /// 向きの距離（中心どうし）を優先し、横なら縦、縦なら横に重なっていないものは後回しにする
    public static int? Find(Box f, IReadOnlyList<Box> candidates, Direction dir)
    {
        int? best = null;
        var bestScore = 0.0;
        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            double dx = c.MidX - f.MidX, dy = c.MidY - f.MidY;
            var vertical = Math.Min(f.MaxY, c.MaxY) - Math.Max(f.Y, c.Y);
            var horizontal = Math.Min(f.MaxX, c.MaxX) - Math.Max(f.X, c.X);
            var (along, across, overlap) = dir switch
            {
                Direction.Left => (-dx, Math.Abs(dy), vertical),
                Direction.Right => (dx, Math.Abs(dy), vertical),
                Direction.Up => (-dy, Math.Abs(dx), horizontal),
                _ => (dy, Math.Abs(dx), horizontal),
            };
            if (along <= 10) continue;  // その向きにないもの（同じ場所に重なっているものも）は除く
            var score = along + across * 0.5 + (overlap > 0 ? 0 : 100_000);
            if (best is null || score < bestScore) { best = i; bestScore = score; }
        }
        return best;
    }
}
