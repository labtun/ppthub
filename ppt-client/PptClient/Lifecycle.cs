using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace PptClient;

public static class Lifecycle
{
    /// <summary>当前会话是否通过远程桌面连接（随 RDP 连接/断开动态变化）。</summary>
    public static bool IsRdpSession()
    {
        try
        {
            return SystemInformation.TerminalServerSession;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>把当前 RDP 会话交还物理控制台并断开发起连接的 RDP，不触发锁屏。</summary>
    public static void DisconnectRdp()
    {
        if (!IsRdpSession())
        {
            Logger.Info("当前不是 RDP 会话，忽略断开 RDP 请求");
            return;
        }
        var tscon = Path.Combine(Environment.SystemDirectory, "tscon.exe");
        if (!File.Exists(tscon))
        {
            Logger.Error("未找到 tscon.exe，无法断开 RDP");
            return;
        }
        var sessionId = Process.GetCurrentProcess().SessionId;
        var elevated = IsAdministrator();
        try
        {
            Logger.Info($"断开 RDP 并把会话 {sessionId} 切回控制台（已提权={elevated}）");
            var psi = new ProcessStartInfo
            {
                FileName = tscon,
                Arguments = $"{sessionId} /dest:console",
                UseShellExecute = !elevated,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            if (!elevated)
            {
                // tscon 需要管理员权限；未提权运行时弹出 UAC 授权，取消则抛出 1223。
                psi.Verb = "runas";
            }
            using var p = Process.Start(psi);
            if (elevated && p != null)
            {
                if (!p.WaitForExit(5000))
                {
                    Logger.Info("tscon 仍在执行，会话即将切回控制台");
                }
                else if (p.ExitCode != 0)
                {
                    Logger.Error("tscon 执行失败，退出码 " + p.ExitCode);
                }
                else
                {
                    Logger.Info("已断开 RDP，会话已切回控制台");
                }
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Logger.Info("用户取消了管理员授权，未断开 RDP");
        }
        catch (Exception ex)
        {
            Logger.Error("断开 RDP 失败", ex);
        }
    }

    private static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static void Restart(bool applyUpdate)
    {
        try
        {
            Directory.CreateDirectory(AppConfig.Dir);
            File.WriteAllText(AppConfig.StopFlagPath, "restart");
        }
        catch
        {
            // ignore
        }
        WatchdogManager.Stop();
        var pending = applyUpdate ? UpdateManager.PendingPackage() : null;
        if (pending != null)
        {
            Logger.Info("重启并应用更新: " + pending);
            UpdateManager.LaunchUpdater(pending);
        }
        else
        {
            UpdateManager.LaunchSelf();
        }
        Application.Exit();
    }

    public static void Quit()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.Dir);
            File.WriteAllText(AppConfig.StopFlagPath, "quit");
        }
        catch
        {
            // ignore
        }
        WatchdogManager.Stop();
        Application.Exit();
    }

    public static void Reboot()
    {
        PrepareShutdown("reboot");
        Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    public static void Shutdown()
    {
        PrepareShutdown("shutdown");
        Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    private static void PrepareShutdown(string reason)
    {
        try
        {
            Directory.CreateDirectory(AppConfig.Dir);
            File.WriteAllText(AppConfig.StopFlagPath, reason);
        }
        catch
        {
            // ignore
        }
        WatchdogManager.Stop();
    }
}
