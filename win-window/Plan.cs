// まとめて並べるときの決めごと（どのウィンドウをどの枠に入れるか・並び直し）。画面には触らない（テストあり）
namespace MadoWariWin;

/// 開いているウィンドウ 1 つ。Id はウィンドウの番号、App は exe の名前、Hidden は別のワークスペースなどで見えないもの
public sealed record OpenWindow(long Id, string App, string Title, bool Minimized = false, bool Hidden = false)
{
    public bool Is(string app) => string.Equals(App, app, StringComparison.OrdinalIgnoreCase);
}

/// 枠に入っているもの。Window があればそのウィンドウ、なければ App を起動して並べる。両方なければ空
public sealed record SlotFill(long? Window = null, string? App = null, string? AppName = null)
{
    public static readonly SlotFill Empty = new();
    public bool IsEmpty => Window is null && App is null;
}

/// プリセットの割り当て結果。Missing は、別のワークスペースにあるので並べられないアプリ
public sealed record PresetPlan(List<(Slot Slot, long? Window)> Items, List<string> Missing);

public static class Planner
{
    /// プリセットの行ごとに、そのアプリのウィンドウを手前から順に割り当てる（見えているもの → 最小化の順）。
    /// ウィンドウがなく「なければ起動」なら、Window なしで入れる
    public static PresetPlan ForPreset(Preset preset, IReadOnlyList<OpenWindow> windows)
    {
        var used = new HashSet<long>();
        var items = new List<(Slot, long?)>();
        var missing = new List<string>();
        foreach (var slot in preset.Slots)
        {
            var w = Pick(slot.App, windows, used);
            if (w is not null) { used.Add(w.Id); items.Add((slot, w.Id)); }
            else if (windows.Any(x => x.Hidden && x.Is(slot.App))) missing.Add(slot.AppName);
            else if (slot.Launch) items.Add((slot, null));
        }
        return new PresetPlan(items, missing);
    }

    /// まだ使っていない、そのアプリのウィンドウ（見えているもの → 最小化の順）
    public static OpenWindow? Pick(string app, IReadOnlyList<OpenWindow> windows, ISet<long> used)
    {
        var mine = windows.Where(w => !w.Hidden && w.Is(app) && !used.Contains(w.Id)).ToList();
        return mine.FirstOrDefault(w => !w.Minimized) ?? mine.FirstOrDefault();
    }

    /// 配置パネルで配置案を選んだとき：いま枠に入れているものを順に引き継ぎ、残りを手前のウィンドウで埋める
    public static SlotFill[] FillTemplate(int count, IReadOnlyList<SlotFill> carry, IReadOnlyList<OpenWindow> windows)
    {
        var queue = carry.Where(f => !f.IsEmpty).ToList();
        var used = queue.Where(f => f.Window is not null).Select(f => f.Window!.Value).ToHashSet();
        queue.AddRange(windows.Where(w => !w.Minimized && !w.Hidden && !used.Contains(w.Id)).Select(w => new SlotFill(w.Id)));
        return Enumerable.Range(0, count).Select(i => i < queue.Count ? queue[i] : SlotFill.Empty).ToArray();
    }

    /// 配置パネルでプリセットを選んだとき：そのアプリのウィンドウ。なければ「起動して並べる」
    public static SlotFill[] FillPreset(Preset preset, IReadOnlyList<OpenWindow> windows)
    {
        var used = new HashSet<long>();
        return preset.Slots.Select(slot =>
        {
            var w = Pick(slot.App, windows, used);
            if (w is not null) { used.Add(w.Id); return new SlotFill(w.Id); }
            return slot.Launch ? new SlotFill(null, slot.App, slot.AppName) : SlotFill.Empty;
        }).ToArray();
    }

    /// 枠にウィンドウを入れる。ほかの枠に入っていたら、入れ替える
    public static void Assign(SlotFill[] fills, long window, int slot)
    {
        if (slot < 0 || slot >= fills.Length) return;
        var old = Array.FindIndex(fills, f => f.Window == window);
        if (old >= 0 && old != slot) fills[old] = fills[slot];
        fills[slot] = new SlotFill(window);
    }

    /// 並べたあとの実際の大きさから、足りない分（割合）を覚える。大きく残ったものがあれば true。
    /// current: いま置いた場所、target: そのとき指定した枠、actual: 実際の枠
    public static bool Grow(IReadOnlyList<Zone> current, IReadOnlyList<Box> target, IReadOnlyList<Box> actual,
        Box area, double[] minW, double[] minH)
    {
        var grew = false;
        for (var i = 0; i < current.Count; i++)
        {
            if (actual[i].Width > target[i].Width + 2)
            {
                var need = current[i].W + (actual[i].Width - target[i].Width) / area.Width;
                if (need > minW[i] + 1e-4) { minW[i] = need; grew = true; }
            }
            if (actual[i].Height > target[i].Height + 2)
            {
                var need = current[i].H + (actual[i].Height - target[i].Height) / area.Height;
                if (need > minH[i] + 1e-4) { minH[i] = need; grew = true; }
            }
        }
        return grew;
    }

    /// 手前のウィンドウに半分以上隠れていないか（今の配置を保存するとき、下に隠れた窓は入れない）
    public static bool MostlyVisible(Box f, IReadOnlyList<Box> inFront)
    {
        const int n = 12;
        var seen = 0;
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                var x = f.X + f.Width * (i + 0.5) / n;
                var y = f.Y + f.Height * (j + 0.5) / n;
                if (!inFront.Any(b => x >= b.X && x < b.MaxX && y >= b.Y && y < b.MaxY)) seen++;
            }
        return seen * 2 > n * n;
    }
}
