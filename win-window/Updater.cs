using System.Diagnostics;
using System.IO.Compression;

namespace MadoWariWin;

/// 最新版への更新。リリースの zip を取ってきて、いまの exe を入れ替えて、自動で起動し直す
public static class Updater
{
    const string ZipUrl = "https://github.com/skmax3/Research_tools/releases/download/madowari-win-latest/MadoWariWin.zip";

    /// 成功したら true（このあと、アプリは終了して入れ替わる）
    public static async Task<bool> RunAsync(Action<string, string> notify)
    {
        var self = Environment.ProcessPath;
        if (self is null || !self.EndsWith("MadoWariWin.exe", StringComparison.OrdinalIgnoreCase))
        {
            notify("更新できません", "この exe の場所が分かりません。最新版のページから取ってください。");
            return false;
        }
        var work = Path.Combine(Path.GetTempPath(), "MadoWariWin-update");
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            notify("更新しています", "最新版をダウンロード中です（約 60MB）。終わると、自動で開き直します。");
            var zip = Path.Combine(work, "new.zip");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
            using (var res = await http.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                res.EnsureSuccessStatusCode();
                await using var file = File.Create(zip);
                await res.Content.CopyToAsync(file);
            }
            ZipFile.ExtractToDirectory(zip, work);
            var fresh = Path.Combine(work, "MadoWariWin.exe");
            if (!File.Exists(fresh) || new FileInfo(fresh).Length < 1_000_000) throw new IOException("ダウンロードしたものが正しくありません");

            // このアプリが終わるのを待ってから、入れ替えて、開き直す
            var script = Path.Combine(work, "update.cmd");
            File.WriteAllText(script,
                "@echo off\r\nchcp 65001 >nul\r\n" +  // 日本語のフォルダ名でも動くように
                $"set \"SRC={fresh}\"\r\nset \"DST={self}\"\r\n" +
                "for /l %%i in (1,1,40) do (\r\n" +
                "  copy /y \"%SRC%\" \"%DST%\" >nul 2>&1 && goto done\r\n" +
                "  ping -n 2 127.0.0.1 >nul\r\n" +
                ")\r\nexit /b 1\r\n:done\r\n" +
                "start \"\" \"%DST%\"\r\n",
                new System.Text.UTF8Encoding(false));
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false });
            return true;
        }
        catch (Exception e)
        {
            Log.Write("更新に失敗: " + e.Message);
            notify("更新できませんでした", "ネットワークを確認して、もう一度試してください。（" + e.Message + "）");
            return false;
        }
    }
}
