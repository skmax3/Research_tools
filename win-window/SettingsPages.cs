// 設定の窓の「並べ方・AI」と「プリセット」のページ
namespace MadoWariWin;

/// 並べ方と、AI と並べる相手
public sealed class LayoutPage : TabPage
{
    public LayoutPage(Config config) : base("並べ方・AI")
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(8), AutoScroll = true };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Row(string label, Control control)
        {
            panel.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 8, 12, 3) });
            panel.Controls.Add(control);
        }

        NumericUpDown Number(int value, Action<int> set)
        {
            var n = new NumericUpDown { Minimum = 0, Maximum = 40, Value = Math.Clamp(value, 0, 40), Width = 60 };
            n.ValueChanged += (_, _) => { set((int)n.Value); config.Save(); };
            return n;
        }

        ComboBox Choose(string[] names, int index, Action<int> set)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            c.Items.AddRange(names);
            c.SelectedIndex = Math.Clamp(index, 0, names.Length - 1);
            c.SelectedIndexChanged += (_, _) => { set(c.SelectedIndex); config.Save(); };
            return c;
        }

        Row("ウィンドウの間のすき間", Number(config.Gap, v => config.Gap = v));
        Row("画面の端の余白", Number(config.EdgeGap, v => config.EdgeGap = v));

        var toast = new CheckBox { Text = "場所の名前を一瞬表示", Checked = config.ShowToast, AutoSize = true };
        toast.CheckedChanged += (_, _) => { config.ShowToast = toast.Checked; config.Save(); };
        Row("表示", toast);

        Row("配置パネルで最初に選ぶ画面", Choose(new[] { "マウスのある画面", "一番大きい画面" },
            config.PanelScreen == ScreenTarget.Mouse ? 0 : 1,
            i => config.PanelScreen = i == 0 ? ScreenTarget.Mouse : ScreenTarget.Largest));

        // AI の相手は、いま開いているアプリからも選べる
        var apps = Windows.List().Select(w => w.App)
            .Append(KnownApp.Claude.Exe).Append(config.AiApp)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Arranger.DisplayName).ToArray();
        Row("AI と並べる相手", Choose(apps.Select(Arranger.DisplayName).ToArray(),
            Array.FindIndex(apps, a => a.Equals(config.AiApp, StringComparison.OrdinalIgnoreCase)),
            i => { config.AiApp = apps[i]; config.AiName = Arranger.DisplayName(apps[i]); }));
        Row("AI を置く側", Choose(new[] { "左", "右" }, config.AiOnLeft ? 0 : 1, i => config.AiOnLeft = i == 0));

        double[] widths = { 0.25, 1.0 / 3.0, 0.5 };
        Row("AI の幅", Choose(new[] { "1/4", "1/3", "1/2" },
            Array.FindIndex(widths, w => Math.Abs(w - config.AiFraction) < 0.01),
            i => config.AiFraction = widths[i]));

        Controls.Add(panel);
    }
}

/// 配置プリセットの名前・順番・画面・起動の指定
public sealed class PresetPage : TabPage
{
    readonly Config config;
    readonly ListBox list = new() { Dock = DockStyle.Left, Width = 260, IntegralHeight = false };
    readonly ComboBox screen = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    readonly CheckedListBox slots = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    bool filling;

    public PresetPage(Config config) : base("プリセット")
    {
        this.config = config;
        screen.Items.AddRange(new object[] { "一番大きい画面に並べる", "マウスのある画面に並べる" });

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4) };
        buttons.Controls.Add(MakeButton("名前を変える", Rename));
        buttons.Controls.Add(MakeButton("上へ", () => Shift(-1)));
        buttons.Controls.Add(MakeButton("下へ", () => Shift(1)));
        buttons.Controls.Add(MakeButton("削除", Delete));
        buttons.Controls.Add(MakeButton("最初の状態に戻す", Reset));

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 0, 0) };
        right.Controls.Add(slots);
        right.Controls.Add(new Label { Text = "チェックを入れたアプリは、開いていなければ起動します", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 8, 0, 4) });
        right.Controls.Add(screen);

        Controls.Add(right);
        Controls.Add(list);
        Controls.Add(buttons);

        list.SelectedIndexChanged += (_, _) => ShowSelected();
        screen.SelectedIndexChanged += (_, _) =>
        {
            if (filling || Index < 0) return;
            config.Presets[Index] = config.Presets[Index] with { Screen = screen.SelectedIndex == 0 ? ScreenTarget.Largest : ScreenTarget.Mouse };
            config.Save();
        };
        slots.ItemCheck += (_, e) =>
        {
            if (filling || Index < 0) return;
            var p = config.Presets[Index];
            p.Slots[e.Index] = p.Slots[e.Index] with { Launch = e.NewValue == CheckState.Checked };
            config.Save();
        };
        Fill(0);
    }

    static Button MakeButton(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += (_, _) => click();
        return b;
    }

    int Index => list.SelectedIndex;

    /// 一覧を作り直す
    public void Fill(int select)
    {
        list.Items.Clear();
        for (var i = 0; i < config.Presets.Count; i++)
        {
            var key = i < 9 ? config.ComboFor(Shortcut.PresetKeys[i])?.Label : null;
            list.Items.Add($"{key ?? "（キーなし）"}　{config.Presets[i].Name}");
        }
        if (list.Items.Count > 0) list.SelectedIndex = Math.Clamp(select, 0, list.Items.Count - 1);
        else ShowSelected();
    }

    void ShowSelected()
    {
        filling = true;
        slots.Items.Clear();
        screen.SelectedIndex = -1;
        if (Index >= 0)
        {
            var p = config.Presets[Index];
            screen.SelectedIndex = p.Screen == ScreenTarget.Largest ? 0 : 1;
            foreach (var s in p.Slots)
                slots.Items.Add($"{s.AppName}　→　{NamedZones.Named(s.Zone)?.Title() ?? "指定の場所"}", s.Launch);
        }
        filling = false;
    }

    void Rename()
    {
        var i = Index;
        if (i < 0) return;
        var name = InputForm.Ask(this, "プリセットの名前", config.Presets[i].Name);
        if (name is null) return;
        config.Presets[i] = config.Presets[i] with { Name = name };
        config.Save();
        Fill(i);
    }

    void Shift(int step)
    {
        var i = Index;
        var j = i + step;
        if (i < 0 || j < 0 || j >= config.Presets.Count) return;
        (config.Presets[i], config.Presets[j]) = (config.Presets[j], config.Presets[i]);
        config.Save();
        Fill(j);
    }

    void Delete()
    {
        var i = Index;
        if (i < 0) return;
        if (MessageBox.Show(this, $"「{config.Presets[i].Name}」を削除しますか？", "窓割り", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        config.Presets.RemoveAt(i);
        config.Save();
        Fill(i);
    }

    void Reset()
    {
        if (MessageBox.Show(this, "プリセットを最初の状態に戻しますか？\n自分で保存したプリセットは消えます。", "窓割り", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        config.Presets = Preset.Defaults();
        config.Save();
        Fill(0);
    }
}
