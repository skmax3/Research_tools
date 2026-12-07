// タスクトレイ（画面右下の通知領域）に住むアプリ
using Microsoft.Win32;

namespace MadoWariWin;

public sealed class TrayApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppKey = "MadoWariWin";
    const string ReleasePage = "https://github.com/skmax3/Research_tools/releases/tag/madowari-win-latest";

    readonly Config config = Config.Load();
    readonly WindowMover mover;
    readonly ForegroundTracker tracker = new();
    readonly HotKeys hotKeys = new();
    readonly Toast toast = new();
    readonly NotifyIcon tray = new();
    readonly ContextMenuStrip menu = new();
    readonly ToolStripMenuItem moveItem = new("手前のウィンドウを動かす");
    readonly ToolStripMenuItem startupItem = new("Windows の起動時に自動で開始");
    SettingsForm? settings;

    public TrayApp(string? startArg = null)
    {
        mover = new WindowMover(config);
        mover.Moved += (name, m) => { if (config.ShowToast) toast.ShowAt(name, m); };
        mover.Refused += reason => Balloon("動かせませんでした", reason);

        startupItem.CheckOnClick = true;
        startupItem.Checked = StartupEnabled();
        startupItem.CheckedChanged += (_, _) => SetStartup(startupItem.Checked);

        menu.Items.AddRange(new ToolStripItem[]
        {
            moveItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("設定…", null, (_, _) => ShowSettings()),
            startupItem,
            new ToolStripMenuItem("最新版にアップデート（自動で入れ替えて開き直す）", null, (_, _) => _ = UpdateAsync()),
            new ToolStripMenuItem("最新版のページを開く", null, (_, _) => OpenUrl(ReleasePage)),
            new ToolStripMenuItem("終了", null, (_, _) => ExitThread()),
        });
        FillMoveMenu();
        menu.Opening += (_, _) => FillMoveMenu();

        tray.Icon = LoadIcon();
        tray.Text = "窓割り";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowSettings();
        tray.Visible = true;

        hotKeys.Pressed += s => mover.Run(s, Win32.GetForegroundWindow());
        RegisterKeys();
        RegisterUrlScheme();
        Program.Listen(HandleLink);
        if (startArg is not null) HandleLink(startArg);
    }

    void Balloon(string title, string text) => tray.ShowBalloonTip(5000, title, text, ToolTipIcon.Warning);

    void RegisterKeys()
    {
        var failed = hotKeys.Apply(config);
        if (failed.Count == 0) return;
        var names = string.Join("、", failed.Select(f => f.Combo.Label));
        Log.Write("登録できなかったキー: " + names);
        Balloon("登録できないキーがあります", names + " は、ほかのアプリが使っています。トレイの「設定…」で変えられます。");
    }

    /// メニューから動かすときの対象は、直前に前面だったウィンドウ（キーは設定を反映して表示する）
    void FillMoveMenu()
    {
        moveItem.DropDownItems.Clear();
        foreach (var s in Shortcut.WindowKeys.Where(s => s.Ready))
        {
            var shortcut = s;
            moveItem.DropDownItems.Add(new ToolStripMenuItem(s.Title, null, (_, _) => mover.Run(shortcut, tracker.Last))
            {
                ShortcutKeyDisplayString = config.ComboFor(s)?.Label ?? "",
            });
        }
    }

    // ---- madowari:// （Logi Options+・Macro Deck などから呼ぶ） ----

    void HandleLink(string line)
    {
        if (line.Length == 0) { ShowSettings(); return; }  // exe をもう一度開いたら、設定を出す
        Log.Write("呼び出し: " + line);
        var id = MadoWariUrl.ShortcutId(line);
        var s = id is null ? null : Shortcut.Named(id);
        if (s is null) { Log.Write("知らない呼び出し: " + line); return; }
        if (!s.Ready) { Balloon("まだ使えません", $"「{s.Title}」は、次の版で作ります。"); return; }
        // 対象は、いま前面のウィンドウ。ボタンのアプリ（Macro Deck など）が前面なら、直前のウィンドウ
        var window = Win32.GetForegroundWindow();
        if (!Windows.Movable(window))
        {
            window = tracker.Last;
            if (Windows.Movable(window)) Win32Foreground(window);
        }
        mover.Run(s, window);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
    static extern bool Win32Foreground(IntPtr hwnd);

    /// madowari:// を、この exe に結びつける（現在のユーザーだけ。exe の場所が変わっても、起動のたびに直す）
    static void RegisterUrlScheme()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + MadoWariUrl.Scheme);
            key.SetValue("", "URL:MadoWari");
            key.SetValue("URL Protocol", "");
            using var cmd = key.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        catch (Exception e) { Log.Write("madowari:// を登録できませんでした: " + e.Message); }
    }

    // ---- 設定・更新・自動開始 ----

    void ShowSettings()
    {
        if (settings is { IsDisposed: false }) { settings.Activate(); return; }
        settings = new SettingsForm(config) { Icon = tray.Icon };
        settings.CapturingStarted += hotKeys.Clear;
        settings.KeysChanged += RegisterKeys;
        settings.Show();
        settings.Activate();
    }

    async Task UpdateAsync()
    {
        if (await Updater.RunAsync((t, m) => tray.ShowBalloonTip(5000, t, m, ToolTipIcon.Info))) ExitThread();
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

    static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write("ページを開けませんでした: " + e.Message); }
    }

    static bool StartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppKey) is string;
    }

    static void SetStartup(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key is null) return;
            if (on) key.SetValue(AppKey, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(AppKey, false);
        }
        catch (Exception e) { Log.Write("起動時の設定を変えられませんでした: " + e.Message); }
    }

    protected override void ExitThreadCore()
    {
        tray.Visible = false;
        tray.Dispose();
        hotKeys.Dispose();
        tracker.Dispose();
        toast.Dispose();
        settings?.Dispose();
        base.ExitThreadCore();
    }
}
