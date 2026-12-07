// どのアプリを使っていても効くショートカットキー（RegisterHotKey の薄い包み）
using System.Runtime.InteropServices;

namespace MadoWariWin;

public sealed class HotKeys : NativeWindow, IDisposable
{
    const int WM_HOTKEY = 0x0312;
    const int MOD_NOREPEAT = 0x4000;

    readonly Dictionary<int, Shortcut> registered = new();
    int nextId = 1;

    public event Action<Shortcut>? Pressed;

    public HotKeys()
    {
        // 画面に出ない「メッセージ専用」の窓（親が HWND_MESSAGE = -3）
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
    }

    /// 使うキーを全部登録し直す。登録できなかったものを返す
    public List<(Shortcut Shortcut, KeyCombo Combo)> Apply(Config config)
    {
        Clear();
        var failed = new List<(Shortcut, KeyCombo)>();
        foreach (var s in Shortcut.All.Where(s => s.Ready))
        {
            if (config.ComboFor(s) is not { } k) continue;
            var id = nextId++;
            if (RegisterHotKey(Handle, id, (uint)(k.Mods | MOD_NOREPEAT), (uint)k.Vk)) registered[id] = s;
            else failed.Add((s, k));
        }
        return failed;
    }

    public void Clear()
    {
        foreach (var id in registered.Keys) UnregisterHotKey(Handle, id);
        registered.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && registered.TryGetValue(m.WParam.ToInt32(), out var s)) Pressed?.Invoke(s);
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Clear();
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
