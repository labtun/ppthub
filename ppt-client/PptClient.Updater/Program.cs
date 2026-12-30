using System.Diagnostics;
using System.IO.Compression;

namespace PptClient.Updater;

internal static class Program
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PptClient", "updater.log");

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine);
        }
        catch
        {
            // ignore
        }
    }

    private static void Main(string[] args)
    {
        Log("启动 updater: " + string.Join(" ", args));
        var pid = 0;
        var zip = "";
        var dir = "";
        var exe = "";
        for (var i = 0; i < args.Length - 1; i++)
        {
            switch (args[i])
            {
                case "--pid":
                    int.TryParse(args[i + 1], out pid);
                    break;
                case "--zip":
                    zip = args[i + 1];
                    break;
                case "--dir":
                    dir = args[i + 1];
                    break;
                case "--exe":
                    exe = args[i + 1];
                    break;
            }
        }
        Log($"参数 pid={pid} zip={zip} dir={dir} exe={exe}");

        try
        {
            if (pid > 0)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    Log("等待主进程退出");
                    if (!proc.WaitForExit(120_000))
                    {
                        throw new TimeoutException("等待客户端退出超时");
                    }
                }
                catch (ArgumentException)
                {
                    // 进程已退出。
                }
            }
            Thread.Sleep(800);
            if (string.IsNullOrWhiteSpace(zip) || !File.Exists(zip))
            {
                throw new FileNotFoundException("升级包不存在", zip);
            }
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                throw new DirectoryNotFoundException("目标目录不存在: " + dir);
            }
            Log("开始解压 " + zip + " -> " + dir);
            SafeExtract(zip, dir);
            Log("解压完成");
            try
            {
                File.Delete(zip);
            }
            catch
            {
                // ignore
            }
            if (string.IsNullOrWhiteSpace(exe)) exe = Path.Combine(dir, "PptClient.exe");
            try
            {
                File.Delete(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PptClient", "stop.flag"));
            }
            catch
            {
                // ignore
            }
            if (File.Exists(exe))
            {
                Log("启动客户端 " + exe);
                Process.Start(new ProcessStartInfo(exe)
                {
                    UseShellExecute = true,
                    WorkingDirectory = dir,
                });
            }
            else
            {
                Log("更新完成，但未找到客户端程序: " + exe);
            }
        }
        catch (Exception ex)
        {
            Log("更新失败: " + ex);
            // 删除有问题的升级包，避免每次启动反复尝试；并重新拉起旧版本客户端，避免客户端无人运行。
            try
            {
                if (!string.IsNullOrWhiteSpace(zip) && File.Exists(zip)) File.Delete(zip);
            }
            catch
            {
                // ignore
            }
            try
            {
                if (string.IsNullOrWhiteSpace(exe) && !string.IsNullOrWhiteSpace(dir)) exe = Path.Combine(dir, "PptClient.exe");
                if (!string.IsNullOrWhiteSpace(dir) && !string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
                {
                    Log("更新失败，启动原客户端 " + exe);
                    Process.Start(new ProcessStartInfo(exe)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = dir,
                    });
                }
            }
            catch (Exception startEx)
            {
                Log("重新启动客户端失败: " + startEx);
            }
        }
    }

    private static void SafeExtract(string zip, string dir)
    {
        var root = Path.GetFullPath(dir);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zip);
        foreach (var entry in archive.Entries)
        {
            var dest = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("升级包包含非法路径: " + entry.FullName);
            }
            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(dest);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (File.Exists(dest))
            {
                File.SetAttributes(dest, FileAttributes.Normal);
            }
            entry.ExtractToFile(dest, true);
        }
    }
}
