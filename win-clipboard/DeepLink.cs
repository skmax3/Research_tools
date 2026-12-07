namespace ClipShelfWin;

/// clipshelf:// の呼び出し（Logi Options+ など、ほかのアプリ・ボタンから使う。Mac 版と同じ書き方）
/// open[?kind=text|link|image|video|snippet] / paste[?n=1〜9&kind=…] / send / pause[?state=on|off] / update
public sealed record DeepLink(string Action, string? Kind, int N, string? State)
{
    static readonly string[] Actions = { "open", "paste", "send", "pause", "update" };
    static readonly string[] Kinds = { "text", "link", "image", "video", "snippet" };

    /// 貼る・送る・止める・更新は、メニューで許可したときだけ動かす（open はパネルを開くだけなので、いつでも）
    public bool NeedsPermission => Action != "open";

    public static DeepLink? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim().Trim('"');
        if (!text.StartsWith("clipshelf:", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = text["clipshelf:".Length..].TrimStart('/');
        var q = rest.IndexOf('?');
        var action = (q >= 0 ? rest[..q] : rest).Trim('/').ToLowerInvariant();
        if (!Actions.Contains(action)) return null;
        string? kind = null, state = null;
        var n = 1;
        if (q >= 0)
        {
            foreach (var pair in rest[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                var key = (eq >= 0 ? pair[..eq] : pair).ToLowerInvariant();
                var value = eq >= 0 ? Uri.UnescapeDataString(pair[(eq + 1)..]).ToLowerInvariant() : "";
                if (key == "kind" && Kinds.Contains(value)) kind = value;
                else if (key == "n" && int.TryParse(value, out var v) && v is >= 1 and <= 9) n = v;
                else if (key == "state" && (value == "on" || value == "off")) state = value;
            }
        }
        return new DeepLink(action, kind, n, state);
    }
}
