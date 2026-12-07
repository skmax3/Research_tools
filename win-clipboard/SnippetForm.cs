namespace ClipShelfWin;

/// スニペットを新しく作る・直す窓
public sealed class SnippetForm : Form
{
    readonly TextBox title = new() { Dock = DockStyle.Fill };
    readonly TextBox body = new() { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, AcceptsTab = true, ScrollBars = ScrollBars.Vertical };

    public string SnippetTitle => title.Text;
    public string SnippetText => body.Text.Replace("\r\n", "\n");

    public SnippetForm(string caption, string initialTitle, string initialText)
    {
        var scale = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * scale);

        Text = caption;
        Font = Theme.Body;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = true;
        ClientSize = new Size(S(520), S(360));
        Padding = new Padding(S(12));
        KeyPreview = true;

        title.Text = initialTitle;
        body.Text = initialText.Replace("\r\n", "\n").Replace("\n", "\r\n");

        var save = new Button { Text = "保存（Ctrl+Enter）", AutoSize = true };
        var cancel = new Button { Text = "キャンセル（Esc）", AutoSize = true, DialogResult = DialogResult.Cancel };
        save.Click += (_, _) => TrySave();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);
        CancelButton = cancel;

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(new Label { Text = "名前（空なら、本文の最初の行）", AutoSize = true }, 0, 0);
        table.Controls.Add(title, 0, 1);
        table.Controls.Add(new Label { Text = "本文（貼り付ける文章）", AutoSize = true }, 0, 2);
        table.Controls.Add(body, 0, 3);
        table.Controls.Add(buttons, 0, 4);
        Controls.Add(table);

        Shown += (_, _) =>
        {
            Activate();
            if (initialText.Length > 0) title.Focus(); else body.Focus();
        };
    }

    void TrySave()
    {
        if (body.Text.Trim().Length == 0) { body.Focus(); return; }
        DialogResult = DialogResult.OK;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Return)) { TrySave(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
