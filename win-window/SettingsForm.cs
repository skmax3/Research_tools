// 設定の窓：キーの変更・すき間・場所の名前の表示
namespace MadoWariWin;

public sealed class SettingsForm : Form
{
    readonly Config config;
    readonly ListView list = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, Dock = DockStyle.Fill, HideSelection = false };

    /// キーを入力している間は、登録を外す（登録中のキーは、この窓に届かないため）
    public event Action? CapturingStarted;
    public event Action? KeysChanged;

    public SettingsForm(Config config)
    {
        this.config = config;
        SuspendLayout();  // 部品を全部置いてから、拡大率に合わせて大きさを直す
        Text = "窓割りの設定";
        Font = new Font("Yu Gothic UI", 9);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 560);
        MinimizeBox = false;

        list.Columns.Add("できること", 420);
        list.Columns.Add("キー", 170);
        list.DoubleClick += (_, _) => ChangeKey();

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        buttons.Controls.Add(MakeButton("キーを変える…", ChangeKey));
        buttons.Controls.Add(MakeButton("使わない", () => SetKey(null)));
        buttons.Controls.Add(MakeButton("初期のキーに戻す", ResetKey));

        var options = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        options.Controls.Add(MakeLabel("ウィンドウの間のすき間"));
        options.Controls.Add(MakeNumber(config.Gap, v => config.Gap = v));
        options.Controls.Add(MakeLabel("画面の端の余白"));
        options.Controls.Add(MakeNumber(config.EdgeGap, v => config.EdgeGap = v));
        var toast = new CheckBox { Text = "場所の名前を一瞬表示", Checked = config.ShowToast, AutoSize = true, Margin = new Padding(12, 5, 3, 3) };
        toast.CheckedChanged += (_, _) => { config.ShowToast = toast.Checked; config.Save(); };
        options.Controls.Add(toast);

        var top = new Label
        {
            Dock = DockStyle.Top, AutoSize = false, Height = 28, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(6, 0, 0, 0), Text = "行をダブルクリックすると、キーを変えられます。",
        };

        Controls.Add(list);
        Controls.Add(top);
        Controls.Add(buttons);
        Controls.Add(options);
        Fill();
        ResumeLayout(false);
        PerformLayout();
    }

    /// 一覧の列の幅は自動で変わらないので、窓の大きさに合わせる
    void FitColumns()
    {
        var keys = 170 * DeviceDpi / 96;
        list.Columns[1].Width = keys;
        list.Columns[0].Width = Math.Max(keys, list.ClientSize.Width - keys - SystemInformation.VerticalScrollBarWidth * DeviceDpi / 96);
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); FitColumns(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (IsHandleCreated && list.Columns.Count == 2) FitColumns(); }

    static Button MakeButton(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += (_, _) => click();
        return b;
    }

    static Label MakeLabel(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 6, 0, 0) };

    NumericUpDown MakeNumber(int value, Action<int> set)
    {
        var n = new NumericUpDown { Minimum = 0, Maximum = 40, Value = Math.Clamp(value, 0, 40), Width = 55 };
        n.ValueChanged += (_, _) => { set((int)n.Value); config.Save(); };
        return n;
    }

    void Fill()
    {
        var selected = Selected?.Id;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var s in Shortcut.All.Where(s => s.Ready))
        {
            var item = new ListViewItem(s.Title) { Tag = s };
            item.SubItems.Add(config.ComboFor(s)?.Label ?? "（なし）");
            list.Items.Add(item);
            if (s.Id == selected) item.Selected = true;
        }
        list.EndUpdate();
    }

    Shortcut? Selected => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as Shortcut : null;

    void ChangeKey()
    {
        if (Selected is not { } s) return;
        CapturingStarted?.Invoke();
        using var dialog = new KeyCaptureForm(s.Title);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { } k)
        {
            var other = Shortcut.All.FirstOrDefault(o => o.Ready && o.Id != s.Id && config.ComboFor(o) is { } c && c.Vk == k.Vk && c.Mods == k.Mods);
            if (other is not null)
                MessageBox.Show(this, $"{k.Label} は「{other.Title}」で使っています。\n別のキーを選んでください。", "窓割り");
            else
            {
                SetKey(k);
                return;
            }
        }
        KeysChanged?.Invoke();
    }

    void SetKey(KeyCombo? k)
    {
        if (Selected is not { } s) return;
        config.Keys[s.Id] = k;
        config.Save();
        Fill();
        KeysChanged?.Invoke();
    }

    void ResetKey()
    {
        if (Selected is not { } s) return;
        config.Keys.Remove(s.Id);
        config.Save();
        Fill();
        KeysChanged?.Invoke();
    }
}

/// 押されたキーを読み取る小さな窓
public sealed class KeyCaptureForm : Form
{
    public KeyCombo? Result { get; private set; }

    public KeyCaptureForm(string title)
    {
        SuspendLayout();
        Text = "キーを押してください";
        Font = new Font("Yu Gothic UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 110);
        Controls.Add(new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
            Text = title + "\n\n新しいキーを押してください（例 Ctrl+Alt+Y）。Esc でやめる",
        });
        ResumeLayout(false);
        PerformLayout();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return true;
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
        var mods = ((keyData & Keys.Control) != 0 ? KeyCombo.Ctrl : 0)
                 | ((keyData & Keys.Alt) != 0 ? KeyCombo.Alt : 0)
                 | ((keyData & Keys.Shift) != 0 ? KeyCombo.Shift : 0);
        var name = KeyCombo.SpecialName((int)key)
                   ?? (key is >= Keys.D0 and <= Keys.D9 or >= Keys.A and <= Keys.Z ? ((char)key).ToString() : key.ToString());
        var combo = new KeyCombo((int)key, mods, name);
        if (!combo.HasModifier && !combo.IsFunctionKey) return true;  // 文字だけ・Shift だけは使わない
        Result = combo;
        DialogResult = DialogResult.OK;
        return true;
    }
}
