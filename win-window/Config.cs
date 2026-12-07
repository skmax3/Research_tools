// 設定とログ
using System.Text.Json;

namespace MadoWariWin;

/// 設定。%APPDATA%\MadoWariWin\config.json に保存する。外部には送らない
public sealed class Config
{
    /// ウィンドウどうしのすき間（拡大率 100% のときのピクセル）
    public int Gap { get; set; } = 6;
    /// 画面の端の余白
    public int EdgeGap { get; set; }
    /// 動かしたときに、場所の名前を一瞬出す
    public bool ShowToast { get; set; } = true;
    /// 自分で変えたキー（id → キー。null は「使わない」）
    public Dictionary<string, KeyCombo?> Keys { get; set; } = new();

    /// いま使うキー
    public KeyCombo? ComboFor(Shortcut s) => Keys.TryGetValue(s.Id, out var k) ? k : s.Default;

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MadoWariWin");

    static string FilePath => Path.Combine(Dir, "config.json");

    public static Config Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Config();
            return JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath)) ?? new Config();
        }
        catch (Exception e)
        {
            Log.Write("設定を読めませんでした（初期の設定で動きます）: " + e.Message);
            return new Config();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) { Log.Write("設定を保存できませんでした: " + e.Message); }
    }
}

/// 動いている様子を残す（うまくいかないときに見る）。%APPDATA%\MadoWariWin\log.txt
public static class Log
{
    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(Config.Dir);
            var path = Path.Combine(Config.Dir, "log.txt");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception) { /* ログが書けなくても、動作には影響させない */ }
    }
}
