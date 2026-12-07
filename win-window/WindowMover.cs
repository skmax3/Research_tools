// ショートカットの操作（Mac 版 WindowMover.swift に対応）
namespace MadoWariWin;

public sealed class WindowMover
{
    readonly Config config;

    /// 動かしたときに呼ぶ（場所の名前と、その画面の範囲・拡大率）
    public event Action<string, Monitor>? Moved;
    /// 動かせなかったときに呼ぶ（理由）
    public event Action<string>? Refused;

    /// 「元に戻す」ための記録（新しいものが後ろ）
    readonly List<(IntPtr Window, Box Frame, bool Maximized)> history = new();
    /// 続けて同じキーを押したときの切り替え用
    (IntPtr Window, string Id, int Index, DateTime Time)? lastSnap;

    public WindowMover(Config config) => this.config = config;

    public void Run(Shortcut s, IntPtr window)
    {
        if (!Windows.Movable(window)) { Beep(); return; }
        switch (s.Kind)
        {
            case ActionKind.Snap: Snap(s, window); break;
            case ActionKind.Half: Half(window, s.Top); break;
            case ActionKind.Display: ToDisplay(window, s.Step); break;
            case ActionKind.Undo: Undo(window); break;
        }
    }

    /// まとめて並べる前に呼ぶ（続けて押したときの切り替えを忘れる）
    public void ForgetLast() => lastSnap = null;

    static void Beep() => System.Media.SystemSounds.Beep.Play();

    /// 場所 z に置くときの枠（すき間は、画面の拡大率に合わせる）
    public Box FrameFor(Zone z, Monitor m) => Geometry.Frame(z, m.Area, config.Gap * m.Scale, config.EdgeGap * m.Scale);

    /// いまの枠と、いちばん多く重なっている画面
    static (Box Frame, List<Monitor> All, int Index)? Locate(IntPtr w)
    {
        var all = Monitor.All();
        if (all.Count == 0 || Windows.VisibleFrame(w) is not { } f) return null;
        return (f, all, Geometry.BestScreenIndex(f, all.Select(m => m.Area).ToList()));
    }

    /// 記録を残してから動かす
    public bool Move(IntPtr w, Box current, Box target)
    {
        var maximized = Win32.IsZoomed(w);
        var result = Windows.SetVisibleFrame(w, target);
        if (result != Windows.MoveResult.Ok)
        {
            Report(result);
            return false;
        }
        history.Add((w, current, maximized));
        if (history.Count > 100) history.RemoveAt(0);
        return true;
    }

    void Report(Windows.MoveResult result)
    {
        Beep();
        Refused?.Invoke(result == Windows.MoveResult.Denied
            ? "管理者として動いているアプリは、Windows の決まりで動かせません。"
            : "このウィンドウは動かせませんでした（応答していないのかもしれません）。");
    }

    void Snap(Shortcut s, IntPtr w)
    {
        if (Locate(w) is not { } at) { Beep(); return; }
        var m = at.All[at.Index];
        var frames = s.Zones.Select(z => FrameFor(z.Zone(), m)).ToList();
        // 最大化中のウィンドウは、最初の場所から始める
        var i = Win32.IsZoomed(w) ? 0 : Geometry.NextIndex(at.Frame, frames, 12 * m.Scale);
        // アプリの最小サイズなどで指定どおりにならなかったときも、続けて押せば次へ進むようにする
        if (i == 0 && lastSnap is { } last && last.Window == w && last.Id == s.Id
            && (DateTime.Now - last.Time).TotalSeconds < 3)
            i = (last.Index + 1) % frames.Count;
        if (!Move(w, at.Frame, frames[i])) return;
        KeepInside(w, m.Area);
        lastSnap = (w, s.Id, i, DateTime.Now);
        Moved?.Invoke(s.Zones[i].Title(), m);
    }

    /// アプリの最小サイズのせいで画面からはみ出したら、内側へずらす
    public static void KeepInside(IntPtr w, Box area)
    {
        if (Windows.VisibleFrame(w) is not { } f) return;
        var inside = Geometry.KeepInside(f, area);
        if (inside != f) Windows.SetVisibleFrame(w, inside);
    }

    void Half(IntPtr w, bool top)
    {
        if (Locate(w) is not { } at) { Beep(); return; }
        var m = at.All[at.Index];
        var z = Geometry.VerticalHalf(Geometry.ZoneFor(at.Frame, m.Area), top);
        if (!Move(w, at.Frame, FrameFor(z, m))) return;
        KeepInside(w, m.Area);
        lastSnap = null;
        Moved?.Invoke(NamedZones.Named(z)?.Title() ?? (top ? "上半分" : "下半分"), m);
    }

    /// 隣の画面へ、同じ割合のまま移す（最大化中なら、移った先でも最大化する）
    void ToDisplay(IntPtr w, int step)
    {
        if (Locate(w) is not { } at || at.All.Count < 2) { Beep(); return; }
        var from = at.All[at.Index];
        var to = at.All[(at.Index + step + at.All.Count) % at.All.Count];
        var maximized = Win32.IsZoomed(w);
        var z = maximized ? NamedZone.Maximize.Zone() : Geometry.ZoneFor(at.Frame, from.Area);
        if (!Move(w, at.Frame, FrameFor(z, to))) return;
        KeepInside(w, to.Area);
        if (maximized) Win32.ShowWindow(w, Win32.SW_MAXIMIZE);
        lastSnap = null;
        Moved?.Invoke(step < 0 ? "左の画面へ" : "隣の画面へ", to);
    }

    /// 手前のウィンドウを、最後に動かす前の位置に戻す
    void Undo(IntPtr w)
    {
        var i = history.FindLastIndex(h => h.Window == w);
        if (i < 0) { Beep(); return; }
        var h = history[i];
        // 最大化していたウィンドウは、最大化し直すだけにする（「元に戻す」ボタンで戻る大きさを変えないように）
        if (h.Maximized) Win32.ShowWindow(w, Win32.SW_MAXIMIZE);
        else
        {
            var result = Windows.SetVisibleFrame(w, h.Frame);
            if (result != Windows.MoveResult.Ok) { Report(result); return; }
        }
        history.RemoveAt(i);
        lastSnap = null;
        if (Locate(w) is { } at) Moved?.Invoke("元の位置に戻しました", at.All[at.Index]);
    }
}
