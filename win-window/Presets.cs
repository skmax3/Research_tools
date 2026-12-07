// 配置プリセットの形と初期値（Mac 版 Presets.swift に対応）。画面には触らない。
// Mac のバンドル ID の代わりに、Windows では exe の名前でアプリを見分ける。
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MadoWariWin;

/// プリセットをどの画面に並べるか
public enum ScreenTarget
{
    Largest,  // 一番大きい画面（4K モニター）
    Mouse,    // マウスのある画面
}

/// プリセットの 1 行：「このアプリのウィンドウを、この場所へ」
public sealed record Slot
{
    /// exe の名前（例 claude.exe）
    public string App { get; init; } = "";
    string? appName;
    /// 表示する名前（保存されていなければ exe の名前）
    public string AppName { get => appName ?? App; init => appName = value; }
    public Zone Zone { get; init; } = new(0, 0, 1, 1);
    /// 起動していなければ起動する
    public bool Launch { get; init; }
    /// 並べたあと最大化する
    public bool FullScreen { get; init; }

    public Slot() { }

    public Slot(KnownApp app, NamedZone zone, bool launch = false)
    {
        App = app.Exe;
        AppName = app.Name;
        Zone = zone.Zone();
        Launch = launch;
    }
}

/// 配置プリセット
public sealed record Preset
{
    public string Name { get; init; } = "プリセット";
    public List<Slot> Slots { get; init; } = new();
    public ScreenTarget Screen { get; init; } = ScreenTarget.Largest;
    /// プリセットにないアプリを片づける（集中したいとき）
    public bool HideOthers { get; init; }

    /// 初めて起動したときのプリセット
    public static List<Preset> Defaults() => new()
    {
        new() { Name = "AI ＋ 論文・レポート執筆 ＋ PDF", Slots = new() {
            new(KnownApp.Claude, NamedZone.LeftThird, launch: true),
            new(KnownApp.Word, NamedZone.CenterThird),
            new(KnownApp.Acrobat, NamedZone.RightThird) } },
        new() { Name = "AI ＋ コード（Python・MATLAB など）", Slots = new() {
            new(KnownApp.Claude, NamedZone.LeftThird, launch: true),
            new(KnownApp.VsCode, NamedZone.RightTwoThirds) } },
        new() { Name = "AI ＋ 調べもの（6 分割）", Slots = new() {
            new(KnownApp.Claude, NamedZone.LeftThird, launch: true),
            new(KnownApp.Chrome, NamedZone.CenterThird),
            new(KnownApp.Acrobat, NamedZone.RightThirdTop),
            new(KnownApp.Explorer, NamedZone.RightThirdBottom) } },
        new() { Name = "資料を読みながら AI に聞く", Slots = new() {
            new(KnownApp.Acrobat, NamedZone.LeftTwoThirds),
            new(KnownApp.Claude, NamedZone.RightThird, launch: true) } },
    };

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };
}

/// よく使うアプリ
public sealed record KnownApp(string Exe, string Name)
{
    public static readonly KnownApp Claude = new("claude.exe", "Claude");
    public static readonly KnownApp Chrome = new("chrome.exe", "Google Chrome");
    public static readonly KnownApp Word = new("WINWORD.EXE", "Word");
    public static readonly KnownApp Acrobat = new("Acrobat.exe", "Acrobat");
    public static readonly KnownApp Explorer = new("explorer.exe", "エクスプローラー");
    public static readonly KnownApp VsCode = new("Code.exe", "Visual Studio Code");
}

/// 「AI と並べる」で使う場所の計算
public static class AiPairing
{
    public static (Zone Ai, Zone Work) Zones(bool aiOnLeft, double fraction)
    {
        var f = Math.Clamp(fraction, 0.15, 0.85);
        return aiOnLeft
            ? (new Zone(0, 0, f, 1), new Zone(f, 0, 1 - f, 1))
            : (new Zone(1 - f, 0, f, 1), new Zone(0, 0, 1 - f, 1));
    }
}
