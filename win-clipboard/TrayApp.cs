using Microsoft.Win32;

namespace ClipShelfWin;

/// タスクトレイ（画面右下の通知領域）に住むアプリ。画面は、トレイのメニューとペアリングの窓だけ
public sealed class TrayApp : ApplicationContext
{
    const int HotKeySend = 1;
    const int HotKeyPanel = 2;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ReleasePage = "https://github.com/skmax3/Research_tools/releases/tag/clipshelf-win-latest";

    readonly Config config = Config.Load();
    readonly HistoryStore history = new();
    readonly SnippetStore snippets = new(Path.Combine(Config.Dir, "snippets.json"));
    readonly Agent agent;
    readonly PanelForm panel;
    readonly MessageWindow window = new();
    readonly NotifyIcon tray = new();
    readonly ContextMenuStrip menu = new();
    readonly ToolStripMenuItem stateItem = new("状態") { Enabled = false };
    readonly ToolStripMenuItem recentItem = new("届いたもの");
    readonly ToolStripMenuItem autoSendItem = new("コピーするたびに、ほかの端末へ自動で送る");
    readonly ToolStripMenuItem autoCopyItem = new("届いたら、すぐクリップボードに入れる");
    readonly ToolStripMenuItem pauseItem = new("記録を一時停止する");
    readonly ToolStripMenuItem startupItem = new("Windows の起動時に自動で開始");
    readonly ToolStripMenuItem urlItem = new("clipshelf:// からの貼り付け・送信を許可（Logi Options+ など）");

    public TrayApp(string? startArg = null)
    {
        Theme.Refresh();
        history.Load();
        try { snippets.Load(); }
        catch (Exception e) { Log.Write("スニペットを読めませんでした: " + e.Message); }
        agent = new Agent(config, history, SynchronizationContext.Current ?? new SynchronizationContext());
        panel = new PanelForm(history, snippets, agent);
        agent.Notify += (title, text) => tray.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);
        agent.StateChanged += UpdateText;

        var open = new ToolStripMenuItem("履歴を開く（Alt+Shift+X）", null, (_, _) => panel.Toggle());
        var send = new ToolStripMenuItem("今のコピーを、ほかの端末へ送る（Ctrl+Alt+S）", null, (_, _) => agent.SendClipboardNow());
        var snippet = new ToolStripMenuItem("スニペットを開く", null, (_, _) => panel.Toggle("snippet"));
        var pair = new ToolStripMenuItem("ペアリング…", null, (_, _) => ShowPairForm());
        var update = new ToolStripMenuItem("最新版にアップデート（自動で入れ替えて開き直す）", null, (_, _) => _ = UpdateAsync());
        var updatePage = new ToolStripMenuItem("最新版のページを開く", null, (_, _) => OpenUrl(ReleasePage));
        var quit = new ToolStripMenuItem("終了", null, (_, _) => ExitThread());

        autoSendItem.CheckOnClick = true;
        autoSendItem.Checked = config.AutoSend;
        autoSendItem.CheckedChanged += (_, _) => { config.AutoSend = autoSendItem.Checked; config.Save(); };
        autoCopyItem.CheckOnClick = true;
        autoCopyItem.Checked = config.AutoCopy;
        autoCopyItem.CheckedChanged += (_, _) => { config.AutoCopy = autoCopyItem.Checked; config.Save(); };
        pauseItem.CheckOnClick = true;
        pauseItem.Checked = config.Paused;
        pauseItem.CheckedChanged += (_, _) => { config.Paused = pauseItem.Checked; config.Save(); };
        startupItem.CheckOnClick = true;
        startupItem.Checked = StartupEnabled();
        startupItem.CheckedChanged += (_, _) => SetStartup(startupItem.Checked);

        urlItem.CheckOnClick = true;
        urlItem.Checked = config.AllowUrlActions;
        urlItem.CheckedChanged += (_, _) => { config.AllowUrlActions = urlItem.Checked; config.Save(); };

        menu.Items.AddRange(new ToolStripItem[]
        {
            stateItem, new ToolStripSeparator(), open, snippet, send, recentItem, new ToolStripSeparator(),
            autoSendItem, autoCopyItem, pauseItem, startupItem, urlItem, new ToolStripSeparator(), pair, update, updatePage, quit,
        });
        menu.Opening += (_, _) => RefreshMenu();

        tray.Icon = LoadIcon();
        tray.Text = "クリップ棚";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => panel.Toggle();
        tray.Visible = true;

        window.ClipboardChanged += agent.OnClipboardChanged;
        window.HotKeyPressed += id =>
        {
            if (id == HotKeySend) agent.SendClipboardNow();
            else if (id == HotKeyPanel) panel.Toggle();
        };
        if (!window.RegisterHotKey(HotKeySend, MessageWindow.Control | MessageWindow.Alt, Keys.S))
            tray.ShowBalloonTip(5000, "Ctrl+Alt+S を登録できませんでした", "ほかのアプリが使っているようです。トレイのメニューからも送れます。", ToolTipIcon.Warning);

        if (!window.RegisterHotKey(HotKeyPanel, MessageWindow.Alt | MessageWindow.Shift, Keys.X))
            tray.ShowBalloonTip(5000, "Alt+Shift+X を登録できませんでした", "ほかのアプリが使っているようです。トレイのメニューからも開けます。", ToolTipIcon.Warning);

        RegisterUrlScheme();
        Program.Listen(HandleLink);
        UpdateText();
        agent.Start();
        if (!config.Paired) ShowPairForm();  // 最初に起動したときは、ペアリングの窓を出す
        else if (startArg is not null) HandleLink(startArg);
    }

    // ---- clipshelf:// （Logi Options+ などから呼ぶ。Mac 版と同じ） ----

    void HandleLink(string line)
    {
        Log.Write("呼び出し: " + line);
        var link = DeepLink.Parse(line);
        if (link is null) { Log.Write("知らない呼び出し: " + line); return; }
        if (link.NeedsPermission && !config.AllowUrlActions)
        {
            tray.ShowBalloonTip(5000, "clipshelf:// の操作は未許可です", "トレイのメニューで「clipshelf:// からの貼り付け・送信を許可」をオンにしてください。", ToolTipIcon.Warning);
            return;
        }
        switch (link.Action)
        {
            case "open": panel.Toggle(link.Kind); break;
            case "paste":
                {
                    var list = link.Kind == "snippet"
                        ? snippets.Items.Select(s => new HistoryItem { Kind = "text", Text = s.Text }).ToList()
                        : history.Items.Where(i => link.Kind is null || i.Category == link.Kind).ToList();
                    if (link.N <= list.Count) _ = agent.PasteAsync(new List<HistoryItem> { list[link.N - 1] }, false, Win32.Foreground());
                    break;
                }
            case "send": agent.SendClipboardNow(); break;
            case "pause": pauseItem.Checked = link.State is null ? !pauseItem.Checked : link.State == "on"; break;
            case "update": _ = UpdateAsync(); break;
        }
    }

    async Task UpdateAsync()
    {
        if (await Updater.RunAsync((t, m) => tray.ShowBalloonTip(5000, t, m, ToolTipIcon.Info))) ExitThread();
    }

    /// clipshelf:// を、この exe に結びつける（現在のユーザーだけ。exe の場所が変わっても、起動のたびに直す）
    static void RegisterUrlScheme()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\clipshelf");
            key.SetValue("", "URL:ClipShelf");
            key.SetValue("URL Protocol", "");
            using var cmd = key.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        catch (Exception e) { Log.Write("clipshelf:// を登録できませんでした: " + e.Message); }
    }

    static Icon LoadIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (path is not null) return Icon.ExtractAssociatedIcon(path) ?? SystemIcons.Application;
        }
        catch (Exception) { /* アイコンが読めなくても動く */ }
        return SystemIcons.Application;
    }

    void UpdateText() => tray.Text = "クリップ棚: " + agent.StateText;

    /// メニューを開いたときに、最新の状態にする
    void RefreshMenu()
    {
        stateItem.Text = "状態: " + agent.StateText;
        recentItem.DropDownItems.Clear();
        if (agent.Recent.Count == 0)
        {
            recentItem.DropDownItems.Add(new ToolStripMenuItem("まだ届いていません") { Enabled = false });
            return;
        }
        foreach (var r in agent.Recent)
        {
            var item = r;
            recentItem.DropDownItems.Add(new ToolStripMenuItem($"{item.At:HH:mm}  {item.Device}・{item.Content.Summary}", null,
                (_, _) => agent.CopyRecent(item)));
        }
    }

    void ShowPairForm()
    {
        using var form = new PairForm(config.Paired, config.Paired ? PairInfo.Link(config.Secret, config.Relay, config.Quick) : "");
        if (form.ShowDialog() != DialogResult.OK) return;
        if (form.Unpair) agent.Unpair();
        else if (form.Result is not null) agent.Pair(form.Result);
        UpdateText();
    }

    static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write("ページを開けませんでした: " + e.Message); }
    }

    // ---- Windows の起動時に自動で開始（現在のユーザーの Run に登録する） ----

    static bool StartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("ClipShelfWin") is string;
    }

    static void SetStartup(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key is null) return;
            if (on) key.SetValue("ClipShelfWin", $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue("ClipShelfWin", false);
        }
        catch (Exception e)
        {
            Log.Write("起動時の設定を変えられませんでした: " + e.Message);
        }
    }

    protected override void ExitThreadCore()
    {
        tray.Visible = false;
        tray.Dispose();
        window.Dispose();
        panel.Dispose();
        agent.Dispose();
        base.ExitThreadCore();
    }
}
