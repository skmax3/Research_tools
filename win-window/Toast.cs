// 動かしたときに、場所の名前を画面の中央に一瞬出す
using System.Drawing.Drawing2D;

namespace MadoWariWin;

public sealed class Toast : Form
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 700 };
    string text = "";
    float scale = 1;

    public Toast()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(32, 32, 32);
        Opacity = 0.9;
        DoubleBuffered = true;
        timer.Tick += (_, _) => { timer.Stop(); Hide(); };
    }

    // 手前の窓を奪わない・クリックを通す・Alt+Tab に出さない
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */ | 0x20 /* TRANSPARENT */ | 0x8 /* TOPMOST */;
            return p;
        }
    }

    Font MakeFont() => new("Yu Gothic UI", 20 * scale, FontStyle.Bold, GraphicsUnit.Pixel);

    public void ShowAt(string message, Monitor m)
    {
        text = message;
        scale = (float)m.Scale;
        using var font = MakeFont();
        var size = TextRenderer.MeasureText(text, font);
        var w = size.Width + (int)(48 * scale);
        var h = size.Height + (int)(24 * scale);
        var bounds = new Rectangle((int)(m.Area.MidX - w / 2.0), (int)(m.Area.MidY - h / 2.0), w, h);
        // 先に移してから大きさを決める（拡大率の違う画面へ移ると、大きさが変えられることがあるため）
        Location = bounds.Location;
        if (!Visible) Show();
        Bounds = bounds;
        using var path = Rounded(new Rectangle(Point.Empty, bounds.Size), (int)(12 * scale));
        Region = new Region(path);
        Invalidate();
        timer.Stop();
        timer.Start();
    }

    static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var font = MakeFont();
        TextRenderer.DrawText(e.Graphics, text, font, ClientRectangle, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
