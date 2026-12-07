// ほかのアプリのウィンドウと、画面を読む・動かす
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MadoWariWin;

/// 画面 1 枚。Area はタスクバーを除いた範囲（物理ピクセル）、Scale は拡大率（1.5 = 150%）
public sealed record Monitor(Box Area, double Scale)
{
    /// つながっている画面（左から順）
    public static List<Monitor> All() => Screen.AllScreens
        .Select(s =>
        {
            var a = s.WorkingArea;
            var center = new Point(s.Bounds.X + s.Bounds.Width / 2, s.Bounds.Y + s.Bounds.Height / 2);
            var scale = 1.0;
            if (Win32.GetDpiForMonitor(Win32.MonitorFromPoint(center, 2), 0, out var dpi, out _) == 0) scale = dpi / 96.0;
            return new Monitor(new Box(a.X, a.Y, a.Width, a.Height), scale);
        })
        .OrderBy(m => m.Area.X).ThenBy(m => m.Area.Y)
        .ToList();
}

public static class Windows
{
    /// 動かしてよいウィンドウか
    public static bool Movable(IntPtr hwnd) => Info(hwnd) is { } i && WindowRule.Movable(i);

    /// ウィンドウの様子を読む（自分の窓は null）
    static WindowInfo? Info(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return null;
        Win32.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return null;
        var cls = new StringBuilder(256);
        Win32.GetClassName(hwnd, cls, cls.Capacity);
        var title = new StringBuilder(512);
        Win32.GetWindowText(hwnd, title, title.Capacity);
        var cloaked = Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0;
        var ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
        var tool = (ex & Win32.WS_EX_TOOLWINDOW) != 0;
        var overlay = (ex & Win32.WS_EX_NOACTIVATE) != 0 && (ex & Win32.WS_EX_APPWINDOW) == 0;
        return new WindowInfo(cls.ToString(), title.ToString(), ProcessName(pid),
            Win32.IsWindowVisible(hwnd), Win32.IsIconic(hwnd), cloaked, tool, overlay);
    }

    /// 開いているウィンドウ（手前から順）。最小化中と、別のワークスペースのものも、印を付けて入れる
    public static List<OpenWindow> List()
    {
        var list = new List<OpenWindow>();
        Win32.EnumWindows((hwnd, _) =>
        {
            if (Info(hwnd) is { } i && WindowRule.Movable(i with { Minimized = false, Cloaked = false }))
                list.Add(new OpenWindow(hwnd.ToInt64(), i.ProcessName + ".exe", i.Title, i.Minimized, i.Cloaked));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// ウィンドウを手前に重ねる（操作の対象は変えない）
    public static void Raise(IntPtr hwnd)
    {
        if ((Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64() & Win32.WS_EX_TOPMOST) != 0) return;
        const uint flags = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE;
        Win32.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, flags);  // いったん最前面にして
        Win32.SetWindowPos(hwnd, new IntPtr(-2), 0, 0, 0, 0, flags);  // すぐ普通に戻す
    }

    static string ProcessName(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception) { return ""; }
    }

    /// 見た目の枠（影を除く）。読めなければ null
    public static Box? VisibleFrame(IntPtr hwnd)
    {
        if (Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, out Win32.RECT r, Marshal.SizeOf<Win32.RECT>()) == 0)
            return r.ToBox();
        return Win32.GetWindowRect(hwnd, out r) ? r.ToBox() : null;
    }

    public enum MoveResult { Ok, Denied, Failed }

    /// 見た目の枠が target になるように動かす。最大化中なら、いったん元に戻してから
    public static MoveResult SetVisibleFrame(IntPtr hwnd, Box target)
    {
        if (Win32.IsHungAppWindow(hwnd)) return MoveResult.Failed;  // 応答のないアプリを待たない
        if (Win32.IsZoomed(hwnd) || Win32.IsIconic(hwnd)) Win32.ShowWindow(hwnd, Win32.SW_RESTORE);
        // 2 回目は、拡大率の違う画面へ移ったときの影の幅・大きさのずれを直す
        for (var pass = 0; pass < 2; pass++)
        {
            if (!Win32.GetWindowRect(hwnd, out var outer) || VisibleFrame(hwnd) is not { } seen) return MoveResult.Failed;
            if (pass > 0 && Geometry.ApproxEqual(seen, target, 0)) break;
            var left = seen.X - outer.Left;
            var top = seen.Y - outer.Top;
            var right = outer.Right - seen.MaxX;
            var bottom = outer.Bottom - seen.MaxY;
            if (!Win32.SetWindowPos(hwnd, IntPtr.Zero,
                    (int)(target.X - left), (int)(target.Y - top),
                    (int)(target.Width + left + right), (int)(target.Height + top + bottom),
                    Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE))
                return Marshal.GetLastWin32Error() == Win32.ERROR_ACCESS_DENIED ? MoveResult.Denied : MoveResult.Failed;
        }
        return MoveResult.Ok;
    }
}

/// 直前に前面だった、動かせるウィンドウを覚える（madowari:// やメニューから呼んだときの対象）
public sealed class ForegroundTracker : IDisposable
{
    readonly Win32.WinEventProc proc;  // 回収されないように持っておく
    readonly IntPtr hook;
    public IntPtr Last { get; private set; }

    public ForegroundTracker()
    {
        proc = (_, _, hwnd, _, _, _, _) => Remember(hwnd);
        hook = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, proc, 0, 0, Win32.WINEVENT_OUTOFCONTEXT);
        Remember(Win32.GetForegroundWindow());
    }

    void Remember(IntPtr hwnd)
    {
        if (Windows.Movable(hwnd)) Last = hwnd;
    }

    public void Dispose() => Win32.UnhookWinEvent(hook);
}
