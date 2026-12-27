using System.Diagnostics;

namespace PptClient;

public static class UpdateManager
{
    public static string? PendingPackage()
    {
        var dir = Path.Combine(AppConfig.DataDir, "updates");
        if (!Directory.Exists(dir)) return null;
        return Directory.GetFiles(dir, "*.zip")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    public static void LaunchUpdater(string zip)
    {
        var baseDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var updater = Path.Combine(baseDir, "PptClient.Updater.exe");
        var mainExe = Environment.ProcessPath ?? Path.Combine(baseDir, "PptClient.exe");
        if (!File.Exists(updater))
        {
            Logger.Error("未找到 PptClient.Updater.exe，改为普通重启");
            LaunchSelf();
            return;
        }
        try
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "PptClientUpdater", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            // 复制 updater 及其依赖文件；发布版为单文件时只有一个 exe。
            foreach (var file in Directory.GetFiles(baseDir, "PptClient.Updater.*"))
            {
                File.Copy(file, Path.Combine(tempDir, Path.GetFileName(file)), true);
            }
            var tempExe = Path.Combine(tempDir, "PptClient.Updater.exe");
            if (!File.Exists(tempExe))
            {
                throw new FileNotFoundException("复制更新程序失败", tempExe);
            }
            var args = $"--pid {Environment.ProcessId} --zip \"{zip}\" --dir \"{baseDir}\" --exe \"{mainExe}\"";
            Logger.Info("启动更新程序: " + args);
            Process.Start(new ProcessStartInfo(tempExe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = tempDir,
            });
        }
        catch (Exception ex)
        {
            Logger.Error("启动更新程序失败", ex);
            LaunchSelf();
        }
    }

    public static void LaunchSelf()
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PptClient.exe");
        try
        {
            var args = $"/c ping 127.0.0.1 -n 3 >nul & start \"\" \"{exe}\"";
            Process.Start(new ProcessStartInfo("cmd.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
        }
        catch (Exception ex)
        {
            Logger.Error("重新启动客户端失败", ex);
        }
    }
}
