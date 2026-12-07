// 配置パネル：配置案を選ぶ → 開いているウィンドウを枠へドラッグ（クリック）→ まとめて並べる
using System.Drawing.Drawing2D;

namespace MadoWariWin;

public sealed class PanelForm : Form
{
    /// 左の一覧の 1 つ（ひな形かプリセット）
    sealed record Choice(string Name, Zone[] Zones, bool[] Maximize, Preset? Preset);

    readonly Config config;
    readonly Arranger arranger;
    readonly List<Monitor> monitors = Monitor.All();
    readonly List<OpenWindow> windows;
    readonly List<Choice> choices = new();

    readonly ComboBox screenBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    readonly ListBox choiceList = new() { Dock = DockStyle.Left, Width = 250, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false };
    readonly ListBox windowList = new() { Dock = DockStyle.Right, Width = 300, IntegralHeight = false, HorizontalScrollbar = true };
    readonly SlotCanvas canvas;

    SlotFill[] fills = Array.Empty<SlotFill>();
    int selected;
    Point dragStart;

    public PanelForm(Config config, Arranger arranger)
    {
        this.config = config;
        this.arranger = arranger;
        // 見えないワークスペースのウィンドウは、並べられないので出さない
        windows = Windows.List().Where(w => !w.Hidden).ToList();
        canvas = new SlotCanvas(this) { Dock = DockStyle.Fill, AllowDrop = true };

        SuspendLayout();
        Text = "窓割り：配置パネル";
        Font = new Font("Yu Gothic UI", 9);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1080, 580);
        MinimumSize = new Size(800, 450);
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        MinimizeBox = false;
        ShowInTaskbar = true;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.Add(new Label { Text = "並べる画面", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        top.Controls.Add(screenBox);
        top.Controls.Add(new Label
        {
            Text = "① 左で配置を選ぶ　② 右のウィンドウを枠へドラッグ（クリックでも可。枠を右クリックで空にする）　③ 並べる",
            AutoSize = true, Margin = new Padding(16, 6, 3, 0),
        });

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        bottom.Controls.Add(MakeButton("並べる（Enter）", Apply));
        bottom.Controls.Add(MakeButton("プリセットに保存", SaveAsPreset));
        bottom.Controls.Add(MakeButton("枠を全部空にする", () => { Array.Fill(fills, SlotFill.Empty); selected = 0; Redraw(); }));
        bottom.Controls.Add(MakeButton("閉じる（Esc）", Close));

        Controls.Add(canvas);
        Controls.Add(choiceList);
        Controls.Add(windowList);
        Controls.Add(top);
        Controls.Add(bottom);
        ResumeLayout(false);
        PerformLayout();

        for (var i = 0; i < monitors.Count; i++)
            screenBox.Items.Add($"画面 {i + 1}（{monitors[i].Area.Width}×{monitors[i].Area.Height}）");
        if (Arranger.Screen(config.PanelScreen) is { } initial)
            screenBox.SelectedIndex = Math.Max(0, monitors.FindIndex(m => m.Area == initial.Area));
        screenBox.SelectedIndexChanged += (_, _) => canvas.Invalidate();

        foreach (var w in windows)
            windowList.Items.Add($"{Arranger.DisplayName(w.App)}：{w.Title}{(w.Minimized ? "（最小化中）" : "")}");
        windowList.MouseDown += (_, e) => dragStart = e.Location;
        windowList.MouseMove += (_, e) =>
        {
            var i = windowList.IndexFromPoint(dragStart);
            if (e.Button != MouseButtons.Left || i < 0) return;
            if (Math.Abs(e.X - dragStart.X) + Math.Abs(e.Y - dragStart.Y) < 8) return;
            windowList.DoDragDrop(windows[i].Id.ToString(), DragDropEffects.Copy);
        };
        windowList.MouseUp += (_, e) =>
        {
            var i = windowList.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0) Put(windows[i].Id, selected);
        };

        choices.AddRange(LayoutTemplate.BuiltIn.Select(t =>
            new Choice(t.Name, t.Zones, t.Zones.Select((_, i) => t.IsFullScreen(i)).ToArray(), null)));
        choices.AddRange(config.Presets.Select((p, i) => new Choice(
            (i < 9 ? $"[{config.ComboFor(Shortcut.PresetKeys[i])?.Label ?? "キーなし"}] " : "") + p.Name,
            p.Slots.Select(s => s.Zone).ToArray(), p.Slots.Select(s => s.FullScreen).ToArray(), p)));
        foreach (var c in choices) choiceList.Items.Add(c.Name);
        choiceList.ItemHeight = LogicalToDeviceUnits(40);
        choiceList.DrawItem += DrawChoice;
        choiceList.SelectedIndexChanged += (_, _) => Choose();
        choiceList.SelectedIndex = Array.FindIndex(LayoutTemplate.BuiltIn, t => t.Id == "thirds");
    }

    Button MakeButton(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += (_, _) => click();
        return b;
    }

    Choice Current => choices[Math.Max(0, choiceList.SelectedIndex)];
    Monitor Target => monitors[Math.Max(0, screenBox.SelectedIndex)];

    void Choose()
    {
        fills = Current.Preset is { } p ? Planner.FillPreset(p, windows) : Planner.FillTemplate(Current.Zones.Length, fills, windows);
        var empty = Array.FindIndex(fills, f => f.IsEmpty);
        selected = Math.Max(0, empty);
        Redraw();
    }

    void Put(long window, int slot)
    {
        Planner.Assign(fills, window, slot);
        var empty = Array.FindIndex(fills, f => f.IsEmpty);
        selected = empty >= 0 ? empty : slot;
        Redraw();
    }

    void Redraw() => canvas.Invalidate();

    /// 一覧の 1 行：小さな図と名前
    void DrawChoice(object? sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0) return;
        var c = choices[e.Index];
        var pad = LogicalToDeviceUnits(4);
        var icon = new Rectangle(e.Bounds.X + pad, e.Bounds.Y + pad, LogicalToDeviceUnits(52), e.Bounds.Height - pad * 2);
        using var line = new Pen(e.ForeColor);
        e.Graphics.DrawRectangle(line, icon);
        using var fill = new SolidBrush(Color.FromArgb(150, 37, 99, 235));
        foreach (var z in c.Zones)
            e.Graphics.FillRectangle(fill, (float)(icon.X + z.X * icon.Width) + 1, (float)(icon.Y + z.Y * icon.Height) + 1,
                (float)(z.W * icon.Width) - 2, (float)(z.H * icon.Height) - 2);
        var text = new Rectangle(icon.Right + pad * 2, e.Bounds.Y, e.Bounds.Right - icon.Right - pad * 2, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, c.Name, Font, text, e.ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    }

    async void Apply()
    {
        var items = new List<ArrangeItem>();
        for (var i = 0; i < fills.Length; i++)
        {
            var f = fills[i];
            if (f.IsEmpty) continue;
            var app = f.App ?? windows.First(w => w.Id == f.Window).App;
            items.Add(new ArrangeItem(f.Window, app, f.AppName ?? Arranger.DisplayName(app), Current.Zones[i], Current.Maximize[i]));
        }
        if (items.Count == 0) { System.Media.SystemSounds.Beep.Play(); return; }
        var monitor = Target;
        var name = Current.Preset?.Name ?? Current.Name;
        Hide();
        try { await arranger.Arrange(items, monitor, name, null); }
        catch (Exception e) { Log.Write("並べるときにエラー: " + e); }
        Close();
    }

    /// 枠に入れたアプリの組み合わせを、プリセットとして残す
    void SaveAsPreset()
    {
        var slots = new List<Slot>();
        for (var i = 0; i < fills.Length; i++)
        {
            var f = fills[i];
            if (f.IsEmpty) continue;
            var app = f.App ?? windows.First(w => w.Id == f.Window).App;
            if (f.Window is { } id) AppLauncher.Learn(config, new IntPtr(id));
            slots.Add(new Slot
            {
                App = app, AppName = Arranger.DisplayName(app), Zone = Current.Zones[i], FullScreen = Current.Maximize[i],
                Launch = f.Window is null || string.Equals(app, config.AiApp, StringComparison.OrdinalIgnoreCase),
            });
        }
        if (slots.Count == 0) { MessageBox.Show(this, "枠にウィンドウを入れてから保存してください。", "窓割り"); return; }
        var name = InputForm.Ask(this, "プリセットの名前", $"保存した配置 {config.Presets.Count + 1}");
        if (name is null) return;
        var largest = Arranger.Screen(ScreenTarget.Largest);
        config.Presets.Add(new Preset
        {
            Name = name, Slots = slots,
            Screen = largest?.Area == Target.Area ? ScreenTarget.Largest : ScreenTarget.Mouse,
        });
        config.Save();
        var n = config.Presets.Count;
        var key = n <= 9 ? config.ComboFor(Shortcut.PresetKeys[n - 1])?.Label : null;
        MessageBox.Show(this, key is null ? "保存しました。" : $"保存しました。{key} で呼び出せます。", "窓割り");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Center();
        Center();  // 拡大率の違う画面へ移ると大きさが変わるので、もう一度合わせる
        Activate();
    }

    void Center()
    {
        var a = Target.Area;
        Location = new Point((int)(a.MidX - Width / 2.0), (int)(a.MidY - Height / 2.0));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); }
        else if (e.KeyCode == Keys.Enter && ActiveControl is not Button) { e.Handled = true; Apply(); }
    }

    /// 画面の縮図。枠を描き、ドロップを受ける
    sealed class SlotCanvas : Control
    {
        readonly PanelForm owner;

        public SlotCanvas(PanelForm owner)
        {
            this.owner = owner;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        RectangleF Board()
        {
            var a = owner.Target.Area;
            var margin = LogicalToDeviceUnits(14);
            var w = (float)(Width - margin * 2);
            var h = (float)(Height - margin * 2);
            var ratio = (float)(a.Width / a.Height);
            if (w / h > ratio) w = h * ratio; else h = w / ratio;
            return new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);
        }

        RectangleF SlotRect(Zone z)
        {
            var b = Board();
            var r = new RectangleF(b.X + (float)z.X * b.Width, b.Y + (float)z.Y * b.Height, (float)z.W * b.Width, (float)z.H * b.Height);
            r.Inflate(-3, -3);
            return r;
        }

        int SlotAt(Point p)
        {
            var zones = owner.Current.Zones;
            for (var i = 0; i < zones.Length; i++)
                if (SlotRect(zones[i]).Contains(p)) return i;
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var back = new SolidBrush(Color.FromArgb(235, 237, 242));
            g.FillRectangle(back, Board());
            var zones = owner.Current.Zones;
            for (var i = 0; i < zones.Length && i < owner.fills.Length; i++)
            {
                var r = SlotRect(zones[i]);
                var f = owner.fills[i];
                using var fill = new SolidBrush(f.IsEmpty ? Color.White : Color.FromArgb(219, 232, 254));
                g.FillRectangle(fill, r);
                using var line = new Pen(i == owner.selected ? Color.FromArgb(37, 99, 235) : Color.Silver, i == owner.selected ? 3 : 1);
                g.DrawRectangle(line, r.X, r.Y, r.Width, r.Height);
                var text = f.IsEmpty ? $"{i + 1}\nここへドラッグ"
                    : f.Window is { } id && owner.windows.FirstOrDefault(w => w.Id == id) is { } w
                        ? $"{i + 1}　{Arranger.DisplayName(w.App)}\n{w.Title}"
                        : $"{i + 1}　{f.AppName}\n（起動して並べる）";
                var inner = Rectangle.Round(r);
                inner.Inflate(-6, -6);
                TextRenderer.DrawText(g, text, Font, inner, f.IsEmpty ? Color.Gray : Color.Black,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var i = SlotAt(e.Location);
            if (i < 0) return;
            if (e.Button == MouseButtons.Right) owner.fills[i] = SlotFill.Empty;
            owner.selected = i;
            Invalidate();
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            var i = SlotAt(PointToClient(new Point(e.X, e.Y)));
            e.Effect = i >= 0 ? DragDropEffects.Copy : DragDropEffects.None;
            if (i >= 0 && i != owner.selected) { owner.selected = i; Invalidate(); }
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            var i = SlotAt(PointToClient(new Point(e.X, e.Y)));
            if (i >= 0 && long.TryParse(e.Data?.GetData(DataFormats.UnicodeText) as string, out var id)
                && owner.windows.Any(w => w.Id == id))
                owner.Put(id, i);
        }
    }
}

/// 1 行の文字を入力する小さな窓
public sealed class InputForm : Form
{
    readonly TextBox box = new() { Dock = DockStyle.Top };

    InputForm(string title, string value)
    {
        SuspendLayout();
        Text = title;
        Font = new Font("Yu Gothic UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(360, 90);
        Padding = new Padding(10);
        box.Text = value;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        var cancel = new Button { Text = "やめる", DialogResult = DialogResult.Cancel, AutoSize = true };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(box);
        Controls.Add(buttons);
        ResumeLayout(false);
        PerformLayout();
    }

    /// 入力された文字。やめた・空なら null
    public static string? Ask(IWin32Window owner, string title, string value)
    {
        using var f = new InputForm(title, value);
        return f.ShowDialog(owner) == DialogResult.OK && f.box.Text.Trim().Length > 0 ? f.box.Text.Trim() : null;
    }
}
