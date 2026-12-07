// 計算部分の確認。数値は Mac 版 mac-window/Tests/main.swift と同じ（同じ入力で同じ結果になること）
// 実行: dotnet run --project win-window.Tests -c Release
using System.Text.Json;
using MadoWariWin;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var failed = 0;
void Check(string name, bool ok, object? detail = null)
{
    if (ok) { Console.WriteLine("PASS " + name); return; }
    failed++;
    Console.WriteLine($"FAIL {name} {detail}");
}
Zone Z(NamedZone n) => n.Zone();
Box Frame(NamedZone n, Box a, double gap, double? edge = null) => Geometry.Frame(n.Zone(), a, gap, edge);
bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;

// 27 インチ 4K を「2560×1440 相当」で使い、上に 25 のバーがある場合の使える範囲
var area = new Box(0, 25, 2560, 1415);

// 左半分: 端は 8、真ん中は 4（隣と合わせて 8）
var lh = Frame(NamedZone.LeftHalf, area, 8);
Check("左半分", lh == new Box(8, 33, 1268, 1399), lh);

// 3 列のすき間がどこでも 8 になる
var l3 = Frame(NamedZone.LeftThird, area, 8);
var c3 = Frame(NamedZone.CenterThird, area, 8);
var r3 = Frame(NamedZone.RightThird, area, 8);
Check("3列 左端", l3.X == 8, l3);
Check("3列 すき間1", c3.X - l3.MaxX == 8, c3);
Check("3列 すき間2", r3.X - c3.MaxX == 8, r3);
Check("3列 右端", area.MaxX - r3.MaxX == 8, r3);

// 6 分割の上下のすき間
var rt = Frame(NamedZone.RightThirdTop, area, 8);
var rb = Frame(NamedZone.RightThirdBottom, area, 8);
Check("上下のすき間", rb.Y - rt.MaxY == 8, rb);
Check("下端", area.MaxY - rb.MaxY == 8, rb);

// すき間 0 なら画面いっぱい
Check("最大化 gap0", Frame(NamedZone.Maximize, area, 0) == area);

// 枠 → 割合 → 枠 で元に戻る（今の配置の保存・別の画面への移動）
foreach (var z in NamedZones.All)
{
    var back = Geometry.ZoneFor(Frame(z, area, 8), area);
    Check($"往復 {z}", back.IsClose(Z(z)), back);
    Check($"名前 {z}", NamedZones.Named(back) == z || z == NamedZone.Center, NamedZones.Named(back));
}

// 別の画面へ移すと同じ割合で入る
var small = new Box(-1512, 500, 1512, 920);
var moved = Geometry.Frame(Geometry.ZoneFor(l3, area), small, 8);
Check("別の画面へ", moved == Frame(NamedZone.LeftThird, small, 8), moved);

// 同じキーを続けて押すと 1/2 → 2/3 → 1/3 → 1/2 …
var cycle = new[] { NamedZone.LeftHalf, NamedZone.LeftTwoThirds, NamedZone.LeftThird }.Select(n => Frame(n, area, 8)).ToArray();
Check("切り替え 最初", Geometry.NextIndex(new Box(300, 300, 500, 500), cycle) == 0);
Check("切り替え 1/2→2/3", Geometry.NextIndex(cycle[0], cycle) == 1);
Check("切り替え 1/3→1/2", Geometry.NextIndex(cycle[2], cycle) == 0);
var almost = new Box(cycle[1].X + 3, cycle[1].Y + 2, cycle[1].Width - 6, cycle[1].Height - 4);
Check("切り替え 少しずれ", Geometry.NextIndex(almost, cycle) == 2);

// どの画面にあるか
var screens = new[] { small, area };
Check("画面 重なり", Geometry.BestScreenIndex(new Box(100, 100, 400, 400), screens) == 1);
Check("画面 またぐ", Geometry.BestScreenIndex(new Box(-1000, 600, 1100, 300), screens) == 0);
Check("画面 外", Geometry.BestScreenIndex(new Box(5000, 100, 10, 10), screens) == 1);

// マス目のドラッグ（12×6）
var g = Geometry.GridZone(7, 5, 4, 3, 12, 6);
Check("マス目", g.IsClose(new Zone(4.0 / 12, 0.5, 4.0 / 12, 0.5)), g);
Check("マス目 全部", Geometry.GridZone(0, 0, 11, 5, 12, 6).IsClose(Z(NamedZone.Maximize)));
var cell = Geometry.Cell(999, -5, 480, 270, 12, 6);
Check("マス 範囲外", cell.C == 11 && cell.R == 0);

// 列の中で上下に分ける
var vh = Geometry.VerticalHalf(Z(NamedZone.RightThird), true);
Check("列の上半分", vh.IsClose(Z(NamedZone.RightThirdTop)), vh);
Check("もう一度で横幅いっぱい", Geometry.VerticalHalf(vh, true).IsClose(Z(NamedZone.TopHalf)));
Check("列の下半分", Geometry.VerticalHalf(Z(NamedZone.LeftThirdTop), false).IsClose(Z(NamedZone.LeftThirdBottom)));

// AI と並べる
var p = AiPairing.Zones(true, 1.0 / 3.0);
Check("AI 左", p.Ai.IsClose(Z(NamedZone.LeftThird)) && p.Work.IsClose(Z(NamedZone.RightTwoThirds)));
var q = AiPairing.Zones(false, 0.25);
Check("AI 右", q.Ai.IsClose(Z(NamedZone.RightQuarter)) && q.Work.IsClose(new Zone(0, 0, 0.75, 1)));

// プリセットの保存と読み込み
var defaults = Preset.Defaults();
var json = JsonSerializer.Serialize(defaults, Preset.Json);
var decoded = JsonSerializer.Deserialize<List<Preset>>(json, Preset.Json)!;
Check("プリセット 往復", JsonSerializer.Serialize(decoded, Preset.Json) == json && decoded.Count == defaults.Count
    && decoded[0].Slots.SequenceEqual(defaults[0].Slots));
Check("プリセット 範囲", defaults.All(d => d.Slots.All(s =>
    s.Zone.X >= 0 && s.Zone.Y >= 0 && s.Zone.X + s.Zone.W <= 1.0001 && s.Zone.Y + s.Zone.H <= 1.0001)));
var old = """[{"name":"古い","slots":[{"app":"chrome.exe","zone":{"x":0,"y":0,"w":0.5,"h":1}}]}]""";
var od = JsonSerializer.Deserialize<List<Preset>>(old, Preset.Json)![0];
Check("古いデータ", od.Slots[0].AppName == "chrome.exe" && od.Screen == ScreenTarget.Largest
    && !od.Slots[0].Launch && !od.Slots[0].FullScreen && !od.HideOthers && od.Slots[0].Zone.W == 0.5);
var fs = JsonSerializer.Deserialize<Slot>(JsonSerializer.Serialize(
    new Slot { App = "chrome.exe", Zone = Z(NamedZone.Maximize), FullScreen = true }, Preset.Json), Preset.Json)!;
Check("最大化の指定 保存", fs.FullScreen);

// キーの表示
Check("キー表示 矢印", KeyCombo.Of(0x25, KeyCombo.CtrlAlt).Label == "Ctrl+Alt+←");
Check("キー表示 文字", KeyCombo.Of('D', KeyCombo.CtrlAlt | KeyCombo.Win | KeyCombo.Shift).Label == "Ctrl+Alt+Shift+Win+D");
Check("キー表示 Enter", KeyCombo.Of(0x0D, KeyCombo.CtrlAlt).Label == "Ctrl+Alt+Enter");
Check("F キー", KeyCombo.Of(0x74, 0).Label == "F5" && KeyCombo.Of(0x74, 0).IsFunctionKey);
Check("修飾キーの判定", !KeyCombo.Of('A', KeyCombo.Shift).HasModifier && KeyCombo.Of('A', KeyCombo.Alt).HasModifier);
var kc = KeyCombo.Of('W', KeyCombo.CtrlAlt);
Check("キー 保存と読み込み", JsonSerializer.Deserialize<KeyCombo>(JsonSerializer.Serialize(kc)) == kc);

// ショートカットの初期のキー
var used = Shortcut.All.Where(s => s.Default is not null).Select(s => s.Default!.Label).ToList();
Check("初期のキー 重複なし", used.Distinct().Count() == used.Count, string.Join(" ", used));
string? Label(string id) => Shortcut.Named(id)?.Default?.Label;
Check("左手の配置", Label("left") == "Ctrl+Alt+Q" && Label("two-right") == "Ctrl+Alt+T" && Label("undo") == "Ctrl+Alt+Z");
Check("Windows 用の変更", Label("display-right") == "Ctrl+Alt+B" && Label("swap") == "Alt+Shift+S"
    && Label("preset1") == "Alt+Shift+1" && Label("preset9") == "Alt+Shift+9" && Label("display-left") is null);
// 先に使っているアプリ（Komorebi・クリップ棚）や Windows と重ならない
string[] taken =
{
    "Ctrl+Alt+←", "Ctrl+Alt+→", "Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+3",
    "Ctrl+Alt+Shift+1", "Ctrl+Alt+Shift+2", "Ctrl+Alt+Shift+3", "Ctrl+Alt+Shift+T", "Ctrl+Alt+P",
    "Ctrl+Alt+S", "Alt+Shift+X", "Ctrl+Alt+Tab", "Ctrl+Alt+Delete",
};
Check("ほかと重ならない", !used.Intersect(taken).Any(), string.Join(" ", used.Intersect(taken)));

// 画面の端の余白を 0、ウィンドウ間を 6 にしたとき
var e0 = Frame(NamedZone.LeftThird, area, 6, 0);
Check("端の余白 0 左上", e0.X == 0 && e0.Y == area.Y, e0);
Check("端の余白 0 下", e0.MaxY == area.MaxY, e0);
var e1 = Frame(NamedZone.CenterThird, area, 6, 0);
Check("端 0 でも間は 6", e1.X - e0.MaxX == 6, e1);
Check("端の余白 0 右", Frame(NamedZone.RightThird, area, 6, 0).MaxX == area.MaxX);
Check("全体 端 0", Frame(NamedZone.Maximize, area, 6, 0) == area);
Check("端 0 の往復", Geometry.ZoneFor(e1, area).IsClose(Z(NamedZone.CenterThird)));

// はみ出したら内側へ
Check("内側へずらす", Geometry.KeepInside(new Box(2000, 25, 800, 1415), area) == new Box(1760, 25, 800, 1415));
Check("内側 そのまま", Geometry.KeepInside(lh, area) == lh);

// 配置案のひな形
foreach (var t in LayoutTemplate.BuiltIn)
{
    Check($"配置案 範囲 {t.Id}", t.Zones.All(z => z.X >= 0 && z.Y >= 0 && z.X + z.W <= 1.0001 && z.Y + z.H <= 1.0001));
    Check($"配置案 重なりなし {t.Id}", !t.HasOverlap);
}
Check("配置案 ID", LayoutTemplate.BuiltIn.Select(t => t.Id).Distinct().Count() == LayoutTemplate.BuiltIn.Length);
Check("配置案 最大化", LayoutTemplate.BuiltIn.First(t => t.Id == "full").IsFullScreen(0)
    && !LayoutTemplate.BuiltIn.First(t => t.Id == "thirds").IsFullScreen(0));
Check("重なりの判定", new LayoutTemplate("x", "x", new[] { Z(NamedZone.LeftHalf), Z(NamedZone.LeftThird) }).HasOverlap);

// アプリの最小幅に合わせて並び直す
{
    const double t = 1.0 / 3;
    Zone[] three = { new(0, 0, t, 1), new(t, 0, t, 1), new(2 * t, 0, t, 1) };
    double[] none = { 0, 0, 0 };
    var f = Fit.Refit(three, new[] { 0, 0.45, 0 }, none);
    Check("最小幅 真ん中", Near(f[1].W, 0.45), f[1]);
    Check("最小幅 左右を細く", Near(f[0].W, 0.275) && Near(f[2].W, 0.275), f[0]);
    Check("最小幅 すき間なく並ぶ", Near(f[0].X, 0) && Near(f[1].X, f[0].W) && Near(f[2].X + f[2].W, 1), f[2]);
    var h = Fit.Refit(three, new[] { 0.3, 0.45, 0 }, none);
    Check("最小幅 2 つ", h[0].W >= 0.3 - 1e-6 && Near(h[1].W, 0.45) && Near(h[2].X + h[2].W, 1)
        && Near(h[1].X, h[0].W) && Near(h[2].X, h[1].X + h[1].W), h[0]);
    Check("最小幅 変えない", Fit.Refit(three, none, none).SequenceEqual(three));
    Zone[] six = { new(0, 0, t, 1), new(t, 0, t, 0.5), new(2 * t, 0, t, 0.5), new(t, 0.5, t, 0.5), new(2 * t, 0.5, t, 0.5) };
    var s6 = Fit.Refit(six, new[] { 0, 0, 0.4, 0, 0 }, new double[5]);
    Check("最小幅 6分割", Near(s6[2].W, 0.4) && Near(s6[4].W, 0.4) && Near(s6[2].X + s6[2].W, 1)
        && s6[1].X + s6[1].W <= s6[2].X + 1e-6, s6[2]);
    var n = Fit.Refit(three, new[] { 0.5, 0.5, 0.5 }, none);
    Check("最小幅 収まらない", Near(n[2].X + n[2].W, 1), n[2]);

    // 配置パネルの警告・おすすめ
    Check("警告 収まる", Fit.Check(three, none, none).SequenceEqual(new[] { SlotFit.Ok, SlotFit.Ok, SlotFit.Ok }));
    Check("警告 隣を細く", Fit.Check(three, new[] { 0, 0.45, 0 }, none)
        .SequenceEqual(new[] { SlotFit.Ok, SlotFit.Adjusted, SlotFit.Ok }));
    Check("警告 重なる", Fit.Check(three, new[] { 0.5, 0.5, 0.5 }, none).Contains(SlotFit.Overlap));
    var fr = Fit.Fraction(820, t, 500, 1512);
    Check("最小幅の割合", Math.Abs(fr - (t + 320.0 / 1512)) < 1e-9, fr);
    Check("最小幅の割合 入る", Fit.Fraction(400, t, 500, 1512) == 0);
    var ch = new (string, double)[] { ("1/4", 378), ("1/3", 504), ("1/2", 756), ("2/3", 1008), ("全体", 1512) };
    Check("おすすめ 1/2", Fit.Recommend(600, ch) == "1/2");
    Check("おすすめ 1/4", Fit.Recommend(300, ch) == "1/4");
    Check("おすすめ なし", Fit.Recommend(2000, ch) is null);
}

// ほかのアプリを片づけるか
{
    var two = new[] { new Box(0, 0, 2560, 1440), new Box(524, 1440, 1512, 982) };
    var on4K = new Box(100, 100, 800, 600);
    var onSub = new Box(600, 1500, 800, 600);
    Check("隠す 4K だけ", HideRule.ShouldHide(new[] { on4K }, two, 0, 0, 0));
    Check("隠さない 別の画面にもある", !HideRule.ShouldHide(new[] { on4K, onSub }, two, 0, 0, 0));
    Check("隠さない 見えない所にもある", !HideRule.ShouldHide(new[] { on4K }, two, 0, 1, 0));
    Check("隠す しまってあるだけ", HideRule.ShouldHide(new[] { on4K }, two, 0, 1, 1));
    Check("隠さない 見えていない", !HideRule.ShouldHide(Array.Empty<Box>(), two, 0, 0, 0));
}

// この画面を整理
Check("整理 隠す", TidyRule.ToHide(new[] { "A", "B", "X", "C", "D", "E" }, new HashSet<string> { "A", "B", "X", "D", "E" }, 3)
    .SequenceEqual(new[] { "D", "E" }));
Check("整理 少ない", TidyRule.ToHide(new[] { "A", "B" }, new HashSet<string> { "A", "B" }, 3).Count == 0);
Check("整理 最低 1 個は残す", TidyRule.ToHide(new[] { "A", "B" }, new HashSet<string> { "A", "B" }, 0).SequenceEqual(new[] { "B" }));

// 隣のウィンドウ（3 列 ＋ 右の列を上下）
{
    var l = new Box(0, 0, 800, 1400);
    var c = new Box(800, 0, 800, 1400);
    var top = new Box(1600, 0, 800, 700);
    var bottom = new Box(1600, 700, 800, 700);
    var all = new[] { l, c, top, bottom };
    Check("隣 右", Neighbor.Find(l, all, Direction.Right) == 1);
    Check("隣 左", Neighbor.Find(c, all, Direction.Left) == 0);
    Check("隣 右上を優先せず近いほう", Neighbor.Find(c, all, Direction.Right) is not null);
    Check("隣 下", Neighbor.Find(top, all, Direction.Down) == 3);
    Check("隣 上", Neighbor.Find(bottom, all, Direction.Up) == 2);
    Check("隣 なし", Neighbor.Find(l, all, Direction.Left) is null);
    Check("隣 同じ場所は除く", Neighbor.Find(l, new[] { l }, Direction.Right) is null);
}

// URL スキーム madowari://run/<ショートカットの id>
{
    string? Parsed(string s) => MadoWariUrl.ShortcutId(s);
    Check("URL 基本", Parsed("madowari://run/left") == "left");
    Check("URL ハイフン", Parsed("madowari://run/third-left") == "third-left");
    Check("URL プリセット", Parsed("madowari://run/preset1") == "preset1");
    Check("URL パネル", Parsed("madowari://run/panel") == "panel");
    Check("URL 末尾の /", Parsed("madowari://run/left/") == "left");
    Check("URL 大文字小文字", Parsed("MADOWARI://RUN/Left") == "left");
    Check("URL クエリ・# は無視", Parsed("madowari://run/left?x=1#y") == "left");
    Check("URL 引用符つき", Parsed("\"madowari://run/left\"") == "left");
    Check("URL 別のスキーム", Parsed("https://run/left") is null);
    Check("URL 別のホスト", Parsed("madowari://open/left") is null);
    Check("URL id なし", Parsed("madowari://run") is null && Parsed("madowari://run/") is null);
    Check("URL 階層が多い", Parsed("madowari://run/left/right") is null);
    Check("URL 長すぎる id", Parsed("madowari://run/" + new string('a', 65)) is null);

    var ids = Shortcut.All.Select(s => s.Id).ToList();
    Check("id 重複なし", ids.Distinct().Count() == ids.Count);
    Check("id は小文字・数字・ハイフンだけ", ids.All(id => id.All(ch => char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch) || ch == '-')));
    Check("全ショートカットが URL から引ける", ids.All(id => Shortcut.Named(Parsed("madowari://run/" + id)!)?.Id == id));
    // Mac 版と同じ id（境目でカーソルを止める barrier は、Windows では作らない）
    string[] macIds =
    {
        "left", "right", "up", "down", "third-left", "third-center", "third-right", "two-left", "two-right", "center",
        "top-left", "top-right", "bottom-left", "bottom-right", "maximize", "display-left", "display-right", "undo", "swap",
        "focus-left", "focus-right", "focus-up", "focus-down", "panel", "ai", "tidy",
        "preset1", "preset2", "preset3", "preset4", "preset5", "preset6", "preset7", "preset8", "preset9",
    };
    Check("Mac 版と同じ id", ids.OrderBy(x => x).SequenceEqual(macIds.OrderBy(x => x)));
    Check("未知の id", Shortcut.Named("no-such-id") is null);
}

// 動かすウィンドウ・動かさないウィンドウ
{
    var normal = new WindowInfo("Chrome_WidgetWin_1", "資料 - Google Chrome", "chrome", true, false, false, false);
    Check("動かす 普通の窓", WindowRule.Movable(normal));
    Check("動かさない 最小化", !WindowRule.Movable(normal with { Minimized = true }));
    Check("動かさない クローク", !WindowRule.Movable(normal with { Cloaked = true }));
    Check("動かさない 見えない", !WindowRule.Movable(normal with { Visible = false }));
    Check("動かさない ツール窓", !WindowRule.Movable(normal with { ToolWindow = true }));
    Check("動かさない 重ね表示", !WindowRule.Movable(normal with { Overlay = true }));
    Check("動かさない 題名なし", !WindowRule.Movable(normal with { Title = "" }));
    Check("動かさない デスクトップ", !WindowRule.Movable(normal with { ClassName = "Progman" }));
    Check("動かさない Rainmeter", !WindowRule.Movable(normal with { ClassName = "RainmeterMeterWindow" })
        && !WindowRule.Movable(normal with { ProcessName = "Rainmeter" }));
    Check("動かさない Macro Deck", !WindowRule.Movable(normal with { ProcessName = "MacroDeck", Title = "Macro Deck" }));
    Check("動かす 題名に Macro Deck があるだけ", WindowRule.Movable(normal with { Title = "Macro Deck - Google Chrome" }));
}

// まとめて並べるときの割り当て
{
    OpenWindow[] open =
    {
        new(1, "chrome.exe", "A"), new(2, "claude.exe", "Claude", Minimized: true), new(3, "chrome.exe", "B"),
        new(4, "WINWORD.EXE", "報告書", Hidden: true), new(5, "explorer.exe", "資料", Minimized: true),
    };
    var preset = new Preset { Slots = new()
    {
        new(KnownApp.Claude, NamedZone.LeftThird, launch: true),
        new(KnownApp.Chrome, NamedZone.CenterThird),
        new(KnownApp.Chrome, NamedZone.RightThird),
        new(KnownApp.Word, NamedZone.RightThirdTop, launch: true),
        new(KnownApp.Chrome, NamedZone.RightThirdBottom),
    } };
    var plan = Planner.ForPreset(preset, open);
    Check("割り当て 最小化の窓も使う", plan.Items[0].Window == 2);
    Check("割り当て 同じアプリは手前から", plan.Items[1].Window == 1 && plan.Items[2].Window == 3);
    Check("割り当て 別のワークスペースは起動しない", plan.Missing.SequenceEqual(new[] { "Word" }));
    Check("割り当て 足りない分は飛ばす", plan.Items.Count == 3);
    var none = Planner.ForPreset(preset, Array.Empty<OpenWindow>());
    Check("割り当て なければ起動", none.Items.Count == 2 && none.Items.All(i => i.Window is null && i.Slot.Launch));
    Check("割り当て 見えている窓を優先", Planner.Pick("chrome.exe",
        new OpenWindow[] { new(7, "chrome.exe", "x", Minimized: true), new(8, "CHROME.EXE", "y") }, new HashSet<long>())?.Id == 8);

    var fills = Planner.FillTemplate(3, Array.Empty<SlotFill>(), open);
    Check("パネル 手前から入れる（最小化・見えない窓は除く）", fills[0].Window == 1 && fills[1].Window == 3 && fills[2].IsEmpty);
    var carried = Planner.FillTemplate(2, new[] { SlotFill.Empty, new SlotFill(3) }, open);
    Check("パネル 引き継ぐ", carried[0].Window == 3 && carried[1].Window == 1);
    Planner.Assign(carried, 1, 0);
    Check("パネル 入れ替え", carried[0].Window == 1 && carried[1].Window == 3);
    Planner.Assign(carried, 5, 9);
    Check("パネル 範囲外は何もしない", carried[0].Window == 1 && carried[1].Window == 3);
    var pf = Planner.FillPreset(preset, Array.Empty<OpenWindow>());
    Check("パネル プリセットは起動して並べる", pf[0].App == "claude.exe" && pf[0].Window is null && pf[1].IsEmpty);

    // 並び直し：3 列の真ん中が狭くできない
    var three = new[] { NamedZone.LeftThird.Zone(), NamedZone.CenterThird.Zone(), NamedZone.RightThird.Zone() };
    var wide = new Box(0, 0, 1500, 1000);
    var target = three.Select(z => Geometry.Frame(z, wide, 0)).ToList();
    var actual = new List<Box> { target[0], target[1] with { Width = 700 }, target[2] };
    var minW = new double[3];
    var minH = new double[3];
    Check("並び直し 大きく残ったら true", Planner.Grow(three, target, actual, wide, minW, minH));
    var fitted = Fit.Refit(three, minW, minH).Select(z => Geometry.Frame(z, wide, 0)).ToList();
    Check("並び直し 重ならない", fitted[1].Width >= 699 && fitted[0].MaxX <= fitted[1].X + 1 && fitted[1].MaxX <= fitted[2].X + 1
        && Math.Abs(fitted[2].MaxX - 1500) <= 1, fitted[1]);
    Check("並び直し 足りていれば false", !Planner.Grow(three, target, target, wide, new double[3], new double[3]));

    // 今の配置の保存：下に隠れた窓は入れない
    var f = new Box(0, 0, 1000, 800);
    Check("見える 何もかぶっていない", Planner.MostlyVisible(f, Array.Empty<Box>()));
    Check("見える 少しかぶる", Planner.MostlyVisible(f, new[] { new Box(0, 0, 300, 800) }));
    Check("隠れた 全部かぶる", !Planner.MostlyVisible(f, new[] { new Box(0, 0, 1000, 800) }));
    Check("隠れた 2 つで大半", !Planner.MostlyVisible(f, new[] { new Box(0, 0, 400, 800), new Box(600, 0, 400, 800) }));
}

Console.WriteLine(failed == 0 ? "\nすべて成功" : $"\n{failed} 件失敗");
return failed == 0 ? 0 : 1;
