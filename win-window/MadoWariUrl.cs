// URL スキーム madowari://run/<ショートカットの id> の解析（Mac 版 MadoWariURL.swift と同じ）
namespace MadoWariWin;

public static class MadoWariUrl
{
    public const string Scheme = "madowari";
    public const string RunHost = "run";

    /// URL から id を取り出す。形が違えば null（スキーム・ホストの大文字小文字、末尾の / 、?クエリ は許す）
    public static string? ShortcutId(string? text)
    {
        if (!Uri.TryCreate(text?.Trim().Trim('"'), UriKind.Absolute, out var url)) return null;
        if (url.Scheme != Scheme || !string.Equals(url.Host, RunHost, StringComparison.OrdinalIgnoreCase)) return null;
        var parts = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 1) return null;
        var id = parts[0].ToLowerInvariant();
        return id.Length > 64 ? null : id;
    }
}
