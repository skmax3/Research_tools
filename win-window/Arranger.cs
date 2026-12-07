// まとめて並べる：配置プリセット・AI と並べる・配置パネル（Mac 版 WindowMover.swift の後半に対応）
namespace MadoWariWin;

/// 並べる 1 つ分。Window がなければ App を起動して、そのウィンドウを使う
public sealed record ArrangeItem(long? Window, string App, string AppName, Zone Zone, bool Maximize = false);

public sealed class Arranger
{
    readonly Config config;
    readonly WindowMover mover;
    bool busy;

    public event Action<string, Monitor>? Message;
    public event Action<string>? Warning;

    public Arranger(Config config, WindowMover mover)
    {
        this.config = config;
        this.mover = mover;
    }

    /// 画面の指定 → 実際の画面
    public static Monitor? Screen(ScreenTarget target)
    {
        var all = Monitor.All();
        if (all.Count == 0) return null;
        if (target == ScreenTarget.Largest) return all.MaxBy(m => m.Area.Width * m.Area.Height);
        var p = Cursor.Position;
        var point = new Box(p.X, p.Y, 1, 1);
        return all[Geometry.BestScreenIndex(point, all.Select(m => m.Area).ToList())];
    }

    public async Task ApplyPreset(int index)
    {
        if (Screen(ScreenTarget.Mouse) is not { } here) return;
        if (index < 0 || index >= config.Presets.Count)
        {
            Message?.Invoke($"配置プリセット {index + 1} はまだありません", here);
            return;
        }
        var preset = config.Presets[index];
        if (Screen(preset.Screen) is not { } monitor) return;
        var plan = Planner.ForPreset(preset, Windows.List());
        var missing = plan.Missing.Count == 0 ? "" : $"\n別のワークスペースにあります：{string.Join("・", plan.Missing)}";
        if (plan.Items.Count == 0)
        {
            Message?.Invoke("並べるウィンドウがありません" + missing, monitor);
            return;
        }
        var items = plan.Items
            .Select(i => new ArrangeItem(i.Window, i.Slot.App, i.Slot.AppName, i.Slot.Zone, i.Slot.FullScreen))
            .ToList();
        await Arrange(items, monitor, preset.Name + missing, null);
    }

    /// 作業中のウィンドウの横に AI のウィンドウを並べる。AI が起動していなければ起動する
    public async Task PairWithAi(IntPtr work)
    {
        var windows = Windows.List();
        var zones = AiPairing.Zones(config.AiOnLeft, config.AiFraction);
        var isWork = Windows.Movable(work)
            && !windows.Any(w => w.Id == work.ToInt64() && w.Is(config.AiApp));
        // 作業中のウィンドウがある画面に並べる。なければ（AI が手前など）、一番大きい画面に AI だけ
        var monitor = Screen(ScreenTarget.Largest);
        if (isWork && Windows.VisibleFrame(work) is { } f)
        {
            var all = Monitor.All();
            monitor = all[Geometry.BestScreenIndex(f, all.Select(m => m.Area).ToList())];
        }
        if (monitor is null) return;
        var ai = Planner.Pick(config.AiApp, windows, new HashSet<long>());
        if (ai is null && windows.Any(w => w.Hidden && w.Is(config.AiApp)))
        {
            Message?.Invoke($"{config.AiName} は別のワークスペースにあります", monitor);
            return;
        }
        var items = new List<ArrangeItem> { new(ai?.Id, config.AiApp, config.AiName, zones.Ai) };
        if (isWork) items.Insert(0, new(work.ToInt64(), "", "", zones.Work));
        // 並べたあと、操作は作業中のウィンドウに戻す
        await Arrange(items, monitor, "AI と並べました", isWork ? work : null);
    }

    /// まとめて並べる。後ろの行から 1 つずつ手前に重ねるので、最後に 1 行目がいちばん手前になる
    public async Task Arrange(IReadOnlyList<ArrangeItem> items, Monitor monitor, string name, IntPtr? focus)
    {
        if (busy || items.Count == 0) return;
        busy = true;
        try
        {
            mover.ForgetLast();
            var used = items.Where(i => i.Window is not null).Select(i => i.Window!.Value).ToHashSet();
            var placed = new List<(IntPtr Window, Zone Zone)>();
            var maximize = new List<IntPtr>();
            var failed = new List<string>();
            IntPtr first = IntPtr.Zero;
            var learned = false;
            for (var i = items.Count - 1; i >= 0; i--)
            {
                var item = items[i];
                var id = item.Window ?? await Open(item, used);
                if (id is null) { failed.Add(item.AppName); continue; }
                used.Add(id.Value);
                var w = new IntPtr(id.Value);
                if (Windows.VisibleFrame(w) is not { } current) continue;
                if (!mover.Move(w, current, mover.FrameFor(item.Zone, monitor))) continue;
                Windows.Raise(w);
                learned |= AppLauncher.Learn(config, w);
                if (item.Maximize) maximize.Add(w);
                else placed.Add((w, item.Zone));
                first = w;
            }
            if (learned) config.Save();
            await Refit(placed, monitor);
            foreach (var w in maximize) Win32.ShowWindow(w, Win32.SW_MAXIMIZE);
            var front = focus ?? first;
            if (front != IntPtr.Zero) Win32.SetForegroundWindow(front);
            if (failed.Count > 0) Warning?.Invoke($"{string.Join("・", failed)} を開けませんでした。起動してから、もう一度試してください。");
            if (first != IntPtr.Zero) Message?.Invoke(name, monitor);
        }
        finally { busy = false; }
    }

    /// アプリを起動して、まだ使っていないウィンドウが出るのを待つ（最大 15 秒）
    async Task<long?> Open(ArrangeItem item, HashSet<long> used)
    {
        var now = Planner.Pick(item.App, Windows.List(), used);
        if (now is not null) return now.Id;
        if (!AppLauncher.Launch(config, item.App, item.AppName)) return null;
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(500);
            if (Planner.Pick(item.App, Windows.List(), used) is { } w)
            {
                await Task.Delay(700);  // 起動直後は、アプリが自分で位置を決め直すことがあるので少し待つ
                return w.Id;
            }
        }
        return null;
    }

    /// 並べたあと実際の大きさを読んで、指定より大きく残ったもの（アプリの最小サイズ）があれば並び直す（最大 3 回）
    async Task Refit(List<(IntPtr Window, Zone Zone)> placed, Monitor monitor)
    {
        if (placed.Count == 0) return;
        var original = placed.Select(p => p.Zone).ToList();
        IReadOnlyList<Zone> current = original;
        var minW = new double[placed.Count];
        var minH = new double[placed.Count];
        for (var round = 0; round <= 3; round++)
        {
            await Task.Delay(250);
            var target = current.Select(z => mover.FrameFor(z, monitor)).ToList();
            var actual = placed.Select((p, i) => Windows.VisibleFrame(p.Window) ?? target[i]).ToList();
            if (round == 3 || !Planner.Grow(current, target, actual, monitor.Area, minW, minH)) break;
            current = Fit.Refit(original, minW, minH);
            for (var i = 0; i < placed.Count; i++)
                Windows.SetVisibleFrame(placed[i].Window, mover.FrameFor(current[i], monitor));
        }
        foreach (var p in placed) WindowMover.KeepInside(p.Window, monitor.Area);
    }

    /// 画面に見えている配置を読み取る（「今の配置をプリセットに保存」）。ほかの窓に半分以上隠れたものは入れない
    public List<Slot> Capture(Monitor monitor)
    {
        var all = Monitor.All();
        var areas = all.Select(m => m.Area).ToList();
        var target = areas.IndexOf(monitor.Area);
        var front = new List<Box>();
        var found = new List<(Box Frame, Slot Slot)>();
        var learned = false;
        foreach (var w in Windows.List().Where(w => !w.Minimized && !w.Hidden))
        {
            var hwnd = new IntPtr(w.Id);
            if (Windows.VisibleFrame(hwnd) is not { } f || Geometry.BestScreenIndex(f, areas) != target) continue;
            if (Planner.MostlyVisible(f, front))
            {
                learned |= AppLauncher.Learn(config, hwnd);
                found.Add((f, new Slot
                {
                    App = w.App, AppName = DisplayName(w.App), Zone = Geometry.ZoneFor(f, monitor.Area),
                    FullScreen = Win32.IsZoomed(hwnd),
                }));
            }
            front.Add(f);
        }
        if (learned) config.Save();
        return found.OrderBy(x => x.Frame.X).ThenBy(x => x.Frame.Y).Select(x => x.Slot).ToList();
    }

    /// 画面に出すアプリの名前
    public static string DisplayName(string exe) => exe.ToLowerInvariant() switch
    {
        "claude.exe" => "Claude",
        "chrome.exe" => "Google Chrome",
        "winword.exe" => "Word",
        "excel.exe" => "Excel",
        "powerpnt.exe" => "PowerPoint",
        "explorer.exe" => "エクスプローラー",
        "msedge.exe" => "Microsoft Edge",
        "steamwebhelper.exe" => "Steam",
        "taskmgr.exe" => "タスク マネージャー",
        "githubdesktop.exe" => "GitHub Desktop",
        _ => Path.GetFileNameWithoutExtension(exe),
    };
}
