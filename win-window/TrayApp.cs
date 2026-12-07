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
    readonly Arranger arranger;
    readonly ToolStripMenuItem presetItem = new("配置プリセット");
    readonly ToolStripMenuItem panelItem = new("配置パネルを開く…");
    readonly ToolStripMenuItem aiItem = new("AI と並べる");
    PanelForm? panel;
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
        arranger = new Arranger(config, mover);
        arranger.Message += (name, m) => { if (config.ShowToast) toast.ShowAt(name, m); };
        arranger.Warning += text => Balloon("窓割り", text);
        panelItem.Click += (_, _) => TogglePanel();
        aiItem.Click += (_, _) => Run(Shortcut.Named("ai")!, tracker.Last);

        startupItem.CheckOnClick = true;
        startupItem.Checked = StartupEnabled();
        startupItem.CheckedChanged += (_, _) => SetStartup(startupItem.Checked);

        menu.Items.AddRange(new ToolStripItem[]
        {
            panelItem, aiItem, presetItem, moveItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("設定…", null, (_, _) => ShowSettings()),
            startupItem,
            new ToolStripMenuItem("最新版にアップデート（自動で入れ替えて開き直す）", null, (_, _) => _ = UpdateAsync()),
            new ToolStripMenuItem("最新版のページを開く", null, (_, _) => OpenUrl(ReleasePage)),
            new ToolStripMenuItem("終了", null, (_, _) => ExitThread()),
        });
        FillMenus();
        menu.Opening += (_, _) => FillMenus();

        tray.Icon = LoadIcon();
        tray.Text = "窓割り";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowSettings();
        tray.Visible = true;

        hotKeys.Pressed += s => Run(s, Win32.GetForegroundWindow());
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

    /// ショートカット・メニュー・madowari:// の操作の振り分け
    async void Run(Shortcut s, IntPtr window)
    {
        try
        {
            switch (s.Kind)
            {
                case ActionKind.Panel: TogglePanel(); break;
                case ActionKind.Ai: await arranger.PairWithAi(Windows.Movable(window) ? window : tracker.Last); break;
                case ActionKind.Preset: await arranger.ApplyPreset(s.Step); break;
                default: mover.Run(s, window); break;
            }
        }
        catch (Exception e) { Log.Write("操作でエラー: " + e); }
    }

    void TogglePanel()
    {
        if (panel is { IsDisposed: false }) { panel.Close(); return; }
        panel = new PanelForm(config, arranger) { Icon = tray.Icon };
        panel.Show();
    }

    void FillMenus()
    {
        string Key(string id) => config.ComboFor(Shortcut.Named(id)!)?.Label ?? "";
        panelItem.ShortcutKeyDisplayString = Key("panel");
        aiItem.Text = $"AI と並べる（{config.AiName}）";
        aiItem.ShortcutKeyDisplayString = Key("ai");

        presetItem.DropDownItems.Clear();
        for (var i = 0; i < config.Presets.Count; i++)
        {
            var index = i;
            presetItem.DropDownItems.Add(new ToolStripMenuItem(config.Presets[i].Name, null,
                async (_, _) => await arranger.ApplyPreset(index))
            {
                ShortcutKeyDisplayString = i < 9 ? Key("preset" + (i + 1)) : "",
            });
        }
        presetItem.DropDownItems.Add(new ToolStripSeparator());
        presetItem.DropDownItems.Add(new ToolStripMenuItem("今の配置をプリセットに保存（マウスのある画面）", null, (_, _) => SaveCurrent()));
        FillMoveMenu();
    }

    void SaveCurrent()
    {
        if (Arranger.Screen(ScreenTarget.Mouse) is not { } monitor) return;
        var slots = arranger.Capture(monitor);
        if (slots.Count == 0)
        {
            Balloon("保存できませんでした", "保存したい画面にマウスを置き、ウィンドウを並べてから、もう一度試してください。");
            return;
        }
        var n = config.Presets.Count + 1;
        var largest = Arranger.Screen(ScreenTarget.Largest);
        config.Presets.Add(new Preset
        {
            Name = $"保存した配置 {n}", Slots = slots,
            Screen = largest?.Area == monitor.Area ? ScreenTarget.Largest : ScreenTarget.Mouse,
        });
        config.Save();
        var key = n <= 9 ? config.ComboFor(Shortcut.PresetKeys[n - 1])?.Label : null;
        tray.ShowBalloonTip(5000, $"今の配置を保存しました（{slots.Count} 個のウィンドウ）",
            (key is null ? "" : key + " で呼び出せます。") + "名前は「設定…」で変えられます。", ToolTipIcon.Info);
    }

    /// メニューから動かすときの対象は、直前に前面だったウィンドウ（キーは設定を反映して表示する）
    void FillMoveMenu()
    {
        moveItem.DropDownItems.Clear();
        foreach (var s in Shortcut.WindowKeys.Where(s => s.Ready))
        {
            var shortcut = s;
            moveItem.DropDownItems.Add(new ToolStripMenuItem(s.Title, null, (_, _) => Run(shortcut, tracker.Last))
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
        if (s.Kind is ActionKind.Panel or ActionKind.Preset) { Run(s, IntPtr.Zero); return; }
        // 対象は、いま前面のウィンドウ。ボタンのアプリ（Macro Deck など）が前面なら、直前のウィンドウ
        var window = Win32.GetForegroundWindow();
        if (!Windows.Movable(window))
        {
            window = tracker.Last;
            if (Windows.Movable(window)) Win32.SetForegroundWindow(window);
        }
        Run(s, window);
    }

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
        panel?.Dispose();
        base.ExitThreadCore();
    }
}
