using System.Diagnostics;

namespace PptClient;

public static class WatchdogManager
{
    private const string WatchdogName = "PptClient.Watchdog";

    public static void EnsureRunning(int mainPid)
    {
        try
        {
            if (Process.GetProcessesByName(WatchdogName).Length > 0) return;
            var exe = Path.Combine(AppContext.BaseDirectory, WatchdogName + ".exe");
            if (!File.Exists(exe))
            {
                Logger.Error("未找到守护进程: " + exe);
                return;
            }
            Process.Start(new ProcessStartInfo(exe, $"--watch {mainPid}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            });
            Logger.Info("已启动守护进程");
        }
        catch (Exception ex)
        {
            Logger.Error("启动守护进程失败", ex);
        }
    }

    public static void Stop()
    {
        foreach (var p in Process.GetProcessesByName(WatchdogName))
        {
            try
            {
                p.Kill();
            }
            catch
            {
                // ignore
            }
        }
    }
}
