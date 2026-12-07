// 「このウィンドウは動かしてよいか」の判定。画面には触らない（テストあり）
namespace MadoWariWin;

public sealed record WindowInfo(
    string ClassName, string Title, string ProcessName,
    bool Visible, bool Minimized, bool Cloaked, bool ToolWindow, bool Overlay = false);

public static class WindowRule
{
    /// デスクトップ・タスクバーなど、Windows 自体の窓
    static readonly string[] ShellClasses =
        { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    public static bool Movable(WindowInfo w)
    {
        // Overlay は、操作の対象にならない重ね表示（音声入力アプリの小さな印など）
        if (!w.Visible || w.Minimized || w.Cloaked || w.ToolWindow || w.Overlay) return false;
        if (string.IsNullOrWhiteSpace(w.Title)) return false;
        if (ShellClasses.Contains(w.ClassName)) return false;
        // 常に表示しておくダッシュボード（Rainmeter・Macro Deck）は動かさない
        if (w.ClassName == "RainmeterMeterWindow") return false;
        var p = w.ProcessName.Replace(" ", "");
        if (p.Equals("Rainmeter", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.StartsWith("MacroDeck", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
