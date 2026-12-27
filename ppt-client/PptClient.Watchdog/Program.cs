using System.Diagnostics;

namespace PptClient.Watchdog;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(false, @"Local\PptClient.Watchdog");
        if (!mutex.WaitOne(0)) return;

        var pid = 0;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--watch" && int.TryParse(args[i + 1], out var p)) pid = p;
        }

        var baseDir = AppContext.BaseDirectory;
        var exe = Path.Combine(baseDir, "PptClient.exe");
        var stopFlag = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PptClient", "stop.flag");

        while (true)
        {
            if (File.Exists(stopFlag)) return;

            var alive = false;
            if (pid > 0)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    alive = !proc.HasExited;
                }
                catch
                {
                    alive = false;
                }
            }

            if (!alive)
            {
                try
                {
                    if (File.Exists(stopFlag)) return;
                    Process.Start(new ProcessStartInfo(exe)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = baseDir,
                    });
                }
                catch
                {
                    // 启动失败时等待下一轮。
                }
                return;
            }

            Thread.Sleep(3000);
        }
    }
}
