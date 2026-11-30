using System.Text;

namespace ClipShelfWin;

/// 動画の小分け送受信（中継サーバーは 1 件 8MB までなので、動画は約 6MB ずつに分けて、1 つずつ暗号化して送る）。
/// 受け取った側は、届いた分をファイルに置いていき、全部そろったら 1 つにつなぐ（途中でアプリが止まっても続きから）。
/// 画面を持たないので、win-clipboard.Tests で試す
public static class VideoParts
{
    /// 1 つ分の大きさ（中継サーバーの上限 8MB に、暗号化の分の余裕を持たせる）
    public const int PartSize = 6 * 1024 * 1024;
    /// 送れる動画の大きさ（これを超える動画は送らない）
    public const long MaxBytes = 64L * 1024 * 1024;
    /// 何個までに分けた動画を受け取るか（64MB ÷ 6MB で 11 個。余裕を見て）
    public const int MaxParts = 16;

    /// 全部で何個に分けるか（空は 1 個）
    public static int PartCount(long size) => (int)Math.Max(1, (size + PartSize - 1) / PartSize);

    /// 動画の ID は 16 桁の 16 進数（フォルダ名に使うので、これ以外は受け取らない）
    public static bool IsValidId(string? id) =>
        id is { Length: 16 } && id.All(c => "0123456789abcdef".Contains(c));

    /// 動画の ID を作る（16 桁の 16 進数）
    public static string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    /// 届いた名前を、保存してよいファイル名にする（フォルダの区切りなどを除く。空なら「動画.mp4」）
    public static string SafeName(string? name)
    {
        var bad = new HashSet<char>("/\\:*?\"<>|\0");
        var s = new string((name ?? "").Select(c => bad.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim();
        s = s.TrimStart('.');
        if (s.Length == 0) s = "動画.mp4";
        if (s.Length > 120)
        {
            var dot = s.LastIndexOf('.');
            var ext = dot > 0 && s.Length - dot <= 9 ? s[dot..] : "";
            s = s[..100] + ext;
        }
        return s;
    }

    /// 名前に動画の拡張子がなければ、形式から付ける
    public static string WithExtension(string name, string mime)
    {
        var lower = name.ToLowerInvariant();
        foreach (var e in new[] { ".mp4", ".mov", ".m4v", ".webm", ".3gp", ".mkv" })
            if (lower.EndsWith(e)) return name;
        return name + (mime == "video/quicktime" ? ".mov" : ".mp4");
    }

    /// ファイルの名前から、動画の形式（MIME）を決める。動画でなければ null
    public static string? MimeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" => "video/mp4",
        ".mov" => "video/quicktime",
        ".webm" => "video/webm",
        ".3gp" => "video/3gpp",
        ".mkv" => "video/x-matroska",
        _ => null,
    };

    /// 届いた 1 つ分を、root\&lt;id&gt;\&lt;番号&gt;.part に置く。全部そろったら true。
    /// 番号・個数・ID が正しくないもの、個数が食い違うもの、すでにある番号は無視する（false）
    public static bool Store(string root, string id, int index, int count, byte[] data)
    {
        if (!IsValidId(id) || count < 1 || count > MaxParts || index < 0 || index >= count) return false;
        var dir = Path.Combine(root, id);
        try
        {
            Directory.CreateDirectory(dir);
            var countFile = Path.Combine(dir, "count");
            if (File.Exists(countFile))
            {
                if (File.ReadAllText(countFile, Encoding.UTF8).Trim() != count.ToString()) return false;
            }
            else
            {
                File.WriteAllText(countFile, count.ToString(), Encoding.UTF8);
            }
            var part = Path.Combine(dir, index + ".part");
            if (!File.Exists(part))
            {
                var tmp = Path.Combine(dir, index + ".tmp");
                File.WriteAllBytes(tmp, data);
                File.Move(tmp, part);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        for (var i = 0; i < count; i++)
            if (!File.Exists(Path.Combine(dir, i + ".part"))) return false;
        return true;
    }

    /// そろった分を番号順につないで dest に書き、置いてあった分を消す。成功したら true
    public static bool Assemble(string root, string id, int count, string dest)
    {
        var dir = Path.Combine(root, id);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using (var output = File.Create(dest))
            {
                for (var i = 0; i < count; i++)
                {
                    var part = Path.Combine(dir, i + ".part");
                    if (!File.Exists(part))
                    {
                        output.Close();
                        File.Delete(dest);
                        return false;
                    }
                    using var input = File.OpenRead(part);
                    input.CopyTo(output);
                }
            }
            Directory.Delete(dir, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(dest); } catch (Exception) { /* 消せなくてもよい */ }
            return false;
        }
    }

    /// 途中のまま olderThan 以上たったもの（相手が送るのをやめたなど）を消す（普通は 24 時間）
    public static void RemoveStale(string root, TimeSpan olderThan)
    {
        if (!Directory.Exists(root)) return;
        foreach (var d in Directory.GetDirectories(root))
        {
            try
            {
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) > olderThan) Directory.Delete(d, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 使用中などは、次の機会に */ }
        }
    }
}
