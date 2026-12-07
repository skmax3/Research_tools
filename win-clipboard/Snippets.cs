using System.Text.Json;

namespace ClipShelfWin;

/// スニペット（よく使う定型文）の1件
public sealed class Snippet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
}

/// スニペットの保存（%APPDATA%\ClipShelfWin\snippets.json）。この PC の中だけに保存し、外部には送らない。
/// 画面を持たない（テストあり）
public sealed class SnippetStore
{
    readonly string path;
    readonly List<Snippet> items = new();

    public SnippetStore(string path) => this.path = path;

    public event Action? Changed;

    /// 名前の順（番号を頭に付けると、好きな順に並べられる）
    public IReadOnlyList<Snippet> Items => items.OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    public void Load()
    {
        items.Clear();
        if (!File.Exists(path)) return;
        try
        {
            items.AddRange(JsonSerializer.Deserialize<List<Snippet>>(File.ReadAllText(path)) ?? new List<Snippet>());
        }
        catch (JsonException)
        {
            // 壊れていたら、次の保存で上書きして消してしまわないように、別の名前で残す
            File.Copy(path, path + ".broken", true);
        }
    }

    void Save()
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // 途中で止まっても壊れないように、別のファイルに書いてから入れ替える
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, true);
        Changed?.Invoke();
    }

    /// 名前が空なら、本文の最初の行を使う
    public static string DefaultTitle(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 20 ? line[..20] + "…" : line;
    }

    public Snippet Add(string title, string text)
    {
        var s = new Snippet { Title = title.Trim().Length > 0 ? title.Trim() : DefaultTitle(text), Text = text };
        items.Add(s);
        Save();
        return s;
    }

    public void Update(Guid id, string title, string text)
    {
        var s = items.FirstOrDefault(i => i.Id == id);
        if (s is null) return;
        s.Title = title.Trim().Length > 0 ? title.Trim() : DefaultTitle(text);
        s.Text = text;
        Save();
    }

    public void Delete(IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        if (items.RemoveAll(i => set.Contains(i.Id)) > 0) Save();
    }
}
