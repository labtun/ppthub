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
        if (!mutex.WaitOne(0))
        {
            return;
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
