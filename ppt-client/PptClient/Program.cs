using System.Text;

namespace PptClient;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Directory.CreateDirectory(AppConfig.Dir);
        var cfg = AppConfig.Load();
        var code = DeviceCode.Compute();

        if (args.Contains("--diagnostics", StringComparer.OrdinalIgnoreCase))
        {
            RunDiagnostics(cfg, code, args.Contains("--register", StringComparer.OrdinalIgnoreCase));
            return;
        }

        using var mutex = new Mutex(false, @"Local\PptClient.Main");
        try
        {
            // 重启时旧进程可能还在关闭播放器，新进程稍等片刻再接管，避免误判已有实例而直接退出。
            if (!mutex.WaitOne(TimeSpan.FromSeconds(15)))
            {
                return;
            }
        }
        catch (AbandonedMutexException)
        {
            // 旧进程异常结束时互斥量被放弃，当前进程已获得所有权。
        }

        try
        {
            if (File.Exists(AppConfig.StopFlagPath)) File.Delete(AppConfig.StopFlagPath);
        }
        catch
        {
            // ignore
        }

        Logger.Info("客户端启动，设备码 " + code);
        // 已下载的升级包在启动时自动应用（覆盖程序目录后由更新程序重新拉起新版本）。
        if (TryApplyPendingUpdate()) return;
        StartupManager.Apply(cfg.StartWithWindows);
        PowerPointCompat.DisableSafeModePrompt();
        WatchdogManager.EnsureRunning(Environment.ProcessId);

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // 先安装 WinForms 同步上下文，保证 WebView2 与窗口操作发生在 STA 的 UI 线程。
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Application.Run(new TrayAppContext(cfg, code));
        Logger.Info("客户端退出");
    }

    private static bool TryApplyPendingUpdate()
    {
        var zip = UpdateManager.PendingPackage();
        if (zip == null) return false;

        var current = typeof(Program).Assembly.GetName().Version ?? new Version(0, 0);
        var current3 = new Version(current.Major, current.Minor, Math.Max(current.Build, 0));
        if (!Version.TryParse(Path.GetFileNameWithoutExtension(zip), out var pending) || pending <= current3)
        {
            Logger.Info("清理过期或无法识别的升级包: " + zip);
            try
            {
                File.Delete(zip);
            }
            catch (Exception ex)
            {
                Logger.Error("删除过期升级包失败", ex);
            }
            return false;
        }

        Logger.Info("发现待应用升级包 " + pending + "，启动更新程序: " + zip);
        if (UpdateManager.TryLaunchUpdater(zip)) return true;
        Logger.Info("更新程序未能启动，继续使用当前版本");
        return false;
    }

    private static void RunDiagnostics(AppConfig cfg, string code, bool register)
    {
        ConsoleHelper.Attach();
        var sb = new StringBuilder();
        void Line(string s)
        {
            sb.AppendLine(s);
            Console.WriteLine(s);
        }

        Line("PptClient diagnostics");
        Line("Version: " + (typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"));
        Line("Config: " + AppConfig.ConfigPath);
        Line("Data: " + AppConfig.DataDir);
        Line("ContentDir: " + AppConfig.ContentDir);
        Line("DeviceCode: " + code);
        foreach (var kv in DeviceCode.Components())
        {
            Line($"  {kv.Key}: {kv.Value}");
        }
        var mode = PlayerLocator.ParseMode(cfg.PlayerMode);
        var player = PlayerLocator.LocateFor(mode, cfg.PlayerPath);
        Line("PlayerMode: " + PlayerLocator.ModeName(mode));
        Line("Player: " + (player == null ? "(not found)" : player.Path + " [" + player.Kind + "]"));
        Line("AutoReplay: " + cfg.AutoReplay + " (" + Math.Clamp(cfg.RelaunchDelaySeconds, 1, 3600) + "s)");
        Line("IdleMinimize: " + cfg.IdleMinimize + " (" + Math.Clamp(cfg.IdleMinimizeSeconds, 1, 3600) + "s)");
        Line("StartWithWindows: " + cfg.StartWithWindows + " (registry=" + StartupManager.IsEnabled() + ")");
        Line("ServerUrl: " + cfg.NormalizedServerUrl());
        Line("DefaultPpt: " + cfg.DefaultPptPath);
        Line("Registered: " + (!string.IsNullOrEmpty(cfg.DeviceId)));

        try
        {
            using var client = new ServerClient(cfg.NormalizedServerUrl());
            var ok = client.TestConnectionAsync(CancellationToken.None).GetAwaiter().GetResult();
            Line("ServerReachable: " + ok);
            if (register)
            {
                try
                {
                    var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
                    var r = client.RegisterAsync(code, Environment.MachineName, ClientService.LocalMac(), version, CancellationToken.None)
                        .GetAwaiter().GetResult();
                    cfg.DeviceCode = code;
                    cfg.DeviceId = r.DeviceId;
                    cfg.DeviceToken = r.Token;
                    cfg.DeviceName = r.Name;
                    cfg.Save();
                    Line("Register: OK device_id=" + r.DeviceId + " name=" + r.Name);
                }
                catch (Exception ex)
                {
                    Line("Register: FAILED " + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            Line("ServerReachable: false (" + ex.Message + ")");
        }

        try
        {
            File.WriteAllText(Path.Combine(AppConfig.Dir, "diagnostics.txt"), sb.ToString());
        }
        catch
        {
            // ignore
        }
    }
}
