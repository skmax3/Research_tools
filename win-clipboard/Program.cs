using System.IO.Pipes;

namespace ClipShelfWin;

internal static class Program
{
    static string PipeName => "ClipShelfWin-" + Environment.UserName;

    [STAThread]
    static void Main(string[] args)
    {
        // 二重に起動しない。すでに動いているときは、渡された clipshelf:// をそちらに伝えて終わる（引数なしなら、パネルを開く）
        using var mutex = new Mutex(true, "ClipShelfWin-single-instance", out var created);
        if (!created)
        {
            Forward(args.Length > 0 ? args[0] : "clipshelf://open");
            return;
        }

        ApplicationConfiguration.Initialize();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Application.ThreadException += (_, e) => Log.Write("エラー: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("致命的なエラー: " + e.ExceptionObject);
        Application.Run(new TrayApp(args.Length > 0 ? args[0] : null));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);

    static void Forward(string line)
    {
        try
        {
            AllowSetForegroundWindow(-1);  // 先に動いているほうが、パネルを前面に出せるようにする（ASFW_ANY）
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(3000);
            using var w = new StreamWriter(client) { AutoFlush = true };
            w.WriteLine(line);
        }
        catch (Exception) { /* 伝えられなくても、何もしない */ }
    }

    /// 2つ目に起動した exe からの伝言を受け取る（自分のユーザーだけ）。UI のスレッドで呼ぶ
    public static void Listen(Action<string> onLine)
    {
        var ui = SynchronizationContext.Current ?? new SynchronizationContext();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync();
                    using var r = new StreamReader(server);
                    var line = await r.ReadLineAsync();
                    if (line is not null) ui.Post(_ => onLine(line), null);
                }
                catch (Exception e)
                {
                    Log.Write("伝言の受け取りでエラー: " + e.Message);
                    await Task.Delay(1000);
                }
            }
        });
    }
}
