namespace ClipShelfWin;

/// 画面の下から出てくる履歴パネル（Mac 版と同じ見た目・操作）
public sealed class PanelForm : Form
{
    static int PanelHeight => Theme.S(372);

    readonly HistoryStore history;
    readonly Agent agent;
    readonly SnippetStore snippets;
    readonly TextBox search = new();
    readonly ChipBar chips = new();
    readonly CardStrip strip;
    readonly Label hint = new();
    readonly Panel spacerA = new() { Dock = DockStyle.Top, Height = 6 };
    readonly Panel spacerB = new() { Dock = DockStyle.Top, Height = 6 };

    IntPtr target = IntPtr.Zero;
    string kindFilter = "all";
    string? sourceFilter;
    bool busy;
    bool confirmDelete;

    public PanelForm(HistoryStore history, SnippetStore snippets, Agent agent)
    {
        this.history = history;
        this.agent = agent;
        this.snippets = snippets;
        strip = new CardStrip(history);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        Padding = new Padding(16, 12, 16, 8);

        search.PlaceholderText = "検索（コピーした文字を探す）";
        search.Font = Theme.Body;
        search.BorderStyle = BorderStyle.FixedSingle;
        search.Dock = DockStyle.Top;
        search.TextChanged += (_, _) => { strip.ResetPosition(); ApplyFilter(); };

        chips.Dock = DockStyle.Top;
        chips.ChipClicked += OnChip;

        hint.Dock = DockStyle.Bottom;
        hint.Height = 26;
        hint.Font = Theme.Small;
        hint.TextAlign = ContentAlignment.MiddleLeft;

        strip.Dock = DockStyle.Fill;
        strip.Activated += item => _ = PasteAsync(new List<HistoryItem> { item }, false);
        strip.SelectionChanged += UpdateHint;
        strip.ContextRequested += ShowContext;

        // 追加する順番に注意（Dock は後から足したものが外側）
        Controls.Add(strip);
        Controls.Add(hint);
        Controls.Add(spacerA);
        Controls.Add(chips);
        Controls.Add(spacerB);
        Controls.Add(search);

        history.Changed += () => { if (Visible) ApplyFilter(); };
        snippets.Changed += () => { if (Visible) ApplyFilter(); };
        Deactivate += (_, _) => { if (!busy && Visible) Hide(); };
    }

    protected override bool ShowWithoutActivation => false;

    /// パネルを出す／しまう（ショートカットキー・トレイから）
    public void Toggle(string? kind = null)
    {
        if (Visible) { Hide(); return; }
        target = Win32.Foreground();
        Theme.Refresh();
        Theme.Scale = DeviceDpi / 96f;
        Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(8));
        hint.Height = Theme.S(26);
        chips.Height = Theme.S(28);
        spacerA.Height = spacerB.Height = Theme.S(6);
        BackColor = Theme.Bg;
        search.BackColor = Theme.Card;
        search.ForeColor = Theme.Text;
        hint.BackColor = Theme.Bg;
        hint.ForeColor = Theme.Muted;

        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        Bounds = new Rectangle(screen.X, screen.Bottom - PanelHeight, screen.Width, PanelHeight);
        search.Text = "";
        kindFilter = kind ?? "all";
        sourceFilter = null;
        confirmDelete = false;
        strip.ResetPosition();
        ApplyFilter();
        Show();
        Activate();
        Win32.Activate(Handle);
        search.Focus();
    }

    // ---- 絞り込み ----

    void OnChip(ChipBar.Chip chip)
    {
        if (chip.Tag is string tag)
        {
            if (tag == "new") { EditSnippet(null, ""); return; }
            if (tag.StartsWith("kind:")) kindFilter = tag[5..];
            else if (tag.StartsWith("src:")) sourceFilter = sourceFilter == tag[4..] ? null : tag[4..];
        }
        strip.ResetPosition();
        ApplyFilter();
        search.Focus();
    }

    void CycleKind()
    {
        var order = new[] { "all", "text", "link", "image", "video", "snippet" };
        kindFilter = order[(Array.IndexOf(order, kindFilter) + 1) % order.Length];
        strip.ResetPosition();
        ApplyFilter();
    }

    void ApplyFilter()
    {
        var q = search.Text.Trim();
        var inSnippets = kindFilter == "snippet";
        var list = inSnippets ? snippets.Items.Select(AsItem) : history.Items.AsEnumerable();
        if (kindFilter != "all") list = list.Where(i => i.Category == kindFilter);
        if (sourceFilter is not null && !inSnippets) list = list.Where(i => i.Source == sourceFilter);
        if (q.Length > 0 && inSnippets)
            list = list.Where(i => i.SnippetTitle!.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                   || i.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        else if (q.Length > 0) list = list.Where(i => i.Kind == "image" ? i.Source.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                                                    : i.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        // ピン留めを先頭に
        var ordered = list.OrderByDescending(i => i.Pinned).ToList();
        strip.EmptyText = inSnippets
            ? "スニペットはまだありません。「＋ 新規」か Ctrl+N で作れます。"
            : "まだ何もありません。コピーすると、ここにたまります。";
        strip.SetItems(ordered);

        var chipList = new List<ChipBar.Chip>
        {
            new("すべて", Theme.Accent, kindFilter == "all", "kind:all"),
            new("テキスト", Theme.CategoryColor("text"), kindFilter == "text", "kind:text"),
            new("リンク", Theme.CategoryColor("link"), kindFilter == "link", "kind:link"),
            new("画像", Theme.CategoryColor("image"), kindFilter == "image", "kind:image"),
            new("動画", Theme.CategoryColor("video"), kindFilter == "video", "kind:video"),
            new("スニペット", Theme.CategoryColor("snippet"), inSnippets, "kind:snippet"),
        };
        if (inSnippets) chipList.Add(new ChipBar.Chip("＋ 新規", Theme.CategoryColor("snippet"), false, "new"));
        var sources = history.Items.Where(i => i.Source.Length > 0).GroupBy(i => i.Source)
            .OrderByDescending(g => g.Count()).Take(6).Select(g => g.Key);
        foreach (var s in inSnippets ? Enumerable.Empty<string>() : sources)
            chipList.Add(new ChipBar.Chip(s, Color.FromArgb(120, 120, 128), sourceFilter == s, "src:" + s));
        chips.SetChips(chipList);
        UpdateHint();
    }

    void UpdateHint()
    {
        if (confirmDelete)
        {
            hint.Text = $"選んだ {Math.Max(1, strip.Picked.Count)} 件を削除します。もう一度 Delete で実行、Esc でやめる";
            return;
        }
        if (kindFilter == "snippet" && strip.Picked.Count == 0)
        {
            hint.Text = $"{strip.Items.Count} 件　Enter＝貼る　Ctrl+N＝新規　Ctrl+E＝編集　Delete＝削除　Space＝選ぶ（複数）　Esc＝閉じる";
            return;
        }
        hint.Text = strip.Picked.Count > 0
            ? $"{strip.Picked.Count} 件選択中。Enter＝順に貼る　Shift+Enter＝まとめて貼る　Ctrl+I＝ほかの端末へ送る　Delete＝削除"
            : $"{strip.Items.Count} 件　Enter＝貼る　Space＝選ぶ（複数）　Ctrl+1〜9＝番号で貼る　Ctrl+I＝ほかの端末へ送る　Ctrl+P＝ピン留め　Esc＝閉じる";
    }

    // ---- スニペット ----

    static HistoryItem AsItem(Snippet s) => new() { Id = s.Id, Kind = "text", Text = s.Text, SnippetTitle = s.Title };

    /// 新しく作る（existing が null）・直す。窓を閉じたら、スニペットの一覧に戻る
    void EditSnippet(Guid? existing, string initialText)
    {
        var current = existing is { } id ? snippets.Items.FirstOrDefault(s => s.Id == id) : null;
        var back = target;
        busy = true;
        Hide();
        try
        {
            using var form = new SnippetForm(current is null ? "新しいスニペット" : "スニペットを編集",
                current?.Title ?? "", current?.Text ?? initialText);
            if (form.ShowDialog() == DialogResult.OK)
            {
                if (current is null) snippets.Add(form.SnippetTitle, form.SnippetText);
                else snippets.Update(current.Id, form.SnippetTitle, form.SnippetText);
            }
        }
        catch (Exception e)
        {
            Log.Write("スニペットを保存できませんでした: " + e.Message);
            MessageBox.Show("スニペットを保存できませんでした。\n" + e.Message, "クリップ棚");
        }
        finally
        {
            busy = false;
        }
        Toggle("snippet");
        target = back;
    }

    // ---- 操作 ----

    List<HistoryItem> Targets()
    {
        if (strip.Picked.Count > 0)
            return strip.Picked.Select(id => strip.Items.FirstOrDefault(i => i.Id == id)).Where(i => i is not null).Select(i => i!).ToList();
        return strip.Current is { } cur ? new List<HistoryItem> { cur } : new List<HistoryItem>();
    }

    async Task PasteAsync(List<HistoryItem> items, bool together)
    {
        if (items.Count == 0) return;
        Hide();
        await agent.PasteAsync(items, together, target);
    }

    void ShowContext(HistoryItem item, Point at)
    {
        busy = true;
        try
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("貼り付け", null, (_, _) => _ = PasteAsync(Targets(), false));
            menu.Items.Add("クリップボードに入れるだけ", null, (_, _) => { foreach (var i in Targets().Take(1)) agent.CopyItem(i); Hide(); });
            menu.Items.Add("ほかの端末へ送る", null, (_, _) => { agent.SendItems(Targets()); });
            if (item.SnippetTitle is not null)
            {
                menu.Items.Add("編集…", null, (_, _) => EditSnippet(item.Id, ""));
                menu.Items.Add(new ToolStripSeparator());
                // 手で書いたものなので、右クリックからの削除も、確認してから
                menu.Items.Add("削除", null, (_, _) => { confirmDelete = true; UpdateHint(); });
            }
            else
            {
                if (item.Kind == "text") menu.Items.Add("スニペットに登録…", null, (_, _) => EditSnippet(null, item.Text));
                menu.Items.Add(item.Pinned ? "ピン留めを外す" : "ピン留め", null, (_, _) => { history.TogglePin(item.Id); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("削除", null, (_, _) => history.Delete(Targets().Select(i => i.Id)));
            }
            menu.Closed += (_, _) => { busy = false; };
            menu.Show(strip, at);
        }
        catch (Exception)
        {
            busy = false;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var searchEmpty = search.Text.Length == 0;
        var shift = (keyData & Keys.Shift) != 0;
        var ctrl = (keyData & Keys.Control) != 0;
        var key = keyData & Keys.KeyCode;

        if (key == Keys.Escape)
        {
            if (confirmDelete) { confirmDelete = false; UpdateHint(); }
            else if (strip.Picked.Count > 0) strip.ClearPicks();
            else Hide();
            return true;
        }
        if (confirmDelete && key != Keys.Delete)
        {
            confirmDelete = false;
            UpdateHint();
        }
        switch (key)
        {
            case Keys.Left when !ctrl: strip.MoveCursor(-1, shift); return true;
            case Keys.Right when !ctrl: strip.MoveCursor(1, shift); return true;
            case Keys.Return:
                _ = PasteAsync(Targets(), shift);
                return true;
            case Keys.Space when searchEmpty && !ctrl:
                if (strip.Current is { } c) strip.TogglePick(c);
                return true;
            case Keys.Tab:
                CycleKind();
                return true;
            case Keys.Delete when searchEmpty:
                {
                    var targets = Targets();
                    if (targets.Count == 0) return true;
                    var isSnippet = kindFilter == "snippet";
                    if ((isSnippet || strip.Picked.Count > 1) && !confirmDelete)
                    {
                        confirmDelete = true;
                        UpdateHint();
                        return true;
                    }
                    confirmDelete = false;
                    if (isSnippet) snippets.Delete(targets.Select(i => i.Id));
                    else history.Delete(targets.Select(i => i.Id));
                    return true;
                }
            case Keys.A when ctrl && searchEmpty:
                strip.SelectAll();
                return true;
            case Keys.N when ctrl:
                EditSnippet(null, "");
                return true;
            case Keys.E when ctrl:
                if (strip.Current is { SnippetTitle: not null } edit) EditSnippet(edit.Id, "");
                return true;
            case Keys.S when ctrl:
                if (strip.Current is { SnippetTitle: null, Kind: "text" } add) EditSnippet(null, add.Text);
                return true;
            case Keys.P when ctrl:
                if (strip.Current is { } p) history.TogglePin(p.Id);
                return true;
            case Keys.I when ctrl:
                agent.SendItems(Targets());
                return true;
            case >= Keys.D1 and <= Keys.D9 when ctrl:
                {
                    var index = key - Keys.D1;
                    if (index < strip.Items.Count) _ = PasteAsync(new List<HistoryItem> { strip.Items[index] }, false);
                    return true;
                }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
