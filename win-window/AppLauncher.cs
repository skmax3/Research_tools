// アプリを起動する。起動のしかたは、一度見たウィンドウから覚えるか、スタートメニューの一覧から名前で探す
using System.Diagnostics;
using System.Text;

namespace MadoWariWin;

public static class AppLauncher
{
    const string AppsFolder = @"shell:AppsFolder\";

    /// 開いているウィンドウから、起動のしかたを覚える（変わったら true）
    public static bool Learn(Config config, IntPtr window)
    {
        try
        {
            Win32.GetWindowThreadProcessId(window, out var pid);
            using var p = Process.GetProcessById((int)pid);
            var exe = (p.ProcessName + ".exe").ToLowerInvariant();
            var id = new StringBuilder(512);
            uint len = 512;
            // ストアから入れたアプリ（Claude など）は、アプリの ID で起動する
            var how = Win32.GetApplicationUserModelId(p.Handle, ref len, id) == 0 ? AppsFolder + id : p.MainModule?.FileName;
            if (how is null || (config.Launchers.TryGetValue(exe, out var old) && old == how)) return false;
            config.Launchers[exe] = how;
            return true;
        }
        catch (Exception) { return false; }  // 管理者のアプリなど、読めないものは覚えない
    }

    /// 起動する。見つからなければ false
    public static bool Launch(Config config, string exe, string name)
    {
        if (config.Launchers.TryGetValue(exe.ToLowerInvariant(), out var how)
            && (how.StartsWith(AppsFolder, StringComparison.Ordinal) || File.Exists(how)) && Start(how)) return true;
        if (FindInStartMenu(name) is { } found && Start(AppsFolder + found)) return true;
        return Start(exe);  // chrome.exe などは、名前だけでも起動できる
    }

    static bool Start(string how)
    {
        try
        {
            if (how.StartsWith(AppsFolder, StringComparison.Ordinal))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{how}\"") { UseShellExecute = false });
            else
                Process.Start(new ProcessStartInfo(how) { UseShellExecute = true });
            return true;
        }
        catch (Exception e)
        {
            Log.Write($"起動できませんでした: {how}（{e.Message}）");
            return false;
        }
    }

    /// スタートメニューの一覧から、名前が同じアプリの ID を探す
    static string? FindInStartMenu(string name)
    {
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
                if (string.Equals((string)item.Name, name, StringComparison.OrdinalIgnoreCase)) return (string)item.Path;
        }
        catch (Exception e) { Log.Write("アプリの一覧を読めませんでした: " + e.Message); }
        return null;
    }
}
