using Microsoft.Win32;

namespace PptClient;

public enum PlayerKind { Unknown, PowerPoint, Wps }

public record PlayerInfo(string Path, PlayerKind Kind, string DefaultArgs);

public static class PlayerLocator
{
    public static PlayerKind ParseMode(string? mode)
    {
        return string.Equals(mode, "WPS", StringComparison.OrdinalIgnoreCase)
               || string.Equals(mode, "wpp", StringComparison.OrdinalIgnoreCase)
            ? PlayerKind.Wps
            : PlayerKind.PowerPoint;
    }

    public static string ModeName(PlayerKind kind) => kind == PlayerKind.Wps ? "WPS" : "PowerPoint";

    public static string ModeLabel(PlayerKind kind) => kind == PlayerKind.Wps ? "WPS 演示" : "Microsoft PowerPoint";

    public static PlayerKind KindOf(string? path)
    {
        return string.IsNullOrWhiteSpace(path) ? PlayerKind.Unknown : Describe(path).Kind;
    }

    /// <summary>按指定模式查找播放器：优先使用与模式匹配的已配置路径，其次扫描该模式的常见安装位置。</summary>
    public static PlayerInfo? LocateFor(PlayerKind kind, string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            var configured = Describe(configuredPath);
            if (configured.Kind == kind) return configured;
        }

        foreach (var path in Candidates())
        {
            if (!File.Exists(path)) continue;
            var info = Describe(path);
            if (info.Kind == kind) return info;
        }

        // 该模式没有找到时，退回用户明确配置的路径，避免完全无法播放。
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return Describe(configuredPath);
        }
        return null;
    }

    public static IEnumerable<string> Candidates()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (var root in new[] { pf, pf86 })
        {
            if (string.IsNullOrEmpty(root)) continue;
            foreach (var ver in new[] { "Office16", "Office15", "Office14", "Office12" })
            {
                yield return Path.Combine(root, "Microsoft Office", "root", ver, "POWERPNT.EXE");
                yield return Path.Combine(root, "Microsoft Office", ver, "POWERPNT.EXE");
            }
        }

        foreach (var root in new[]
                 {
                     Path.Combine(local, "Kingsoft", "WPS Office"),
                     Path.Combine(pf, "Kingsoft", "WPS Office"),
                     Path.Combine(pf86, "Kingsoft", "WPS Office"),
                     Path.Combine(pf, "WPS Office"),
                     Path.Combine(pf86, "WPS Office"),
                 })
        {
            foreach (var path in EnumerateWps(root)) yield return path;
        }

        var appPath = ReadAppPath("POWERPNT.EXE");
        if (!string.IsNullOrEmpty(appPath)) yield return appPath;
        var wppPath = ReadAppPath("wpp.exe");
        if (!string.IsNullOrEmpty(wppPath)) yield return wppPath;
    }

    private static IEnumerable<string> EnumerateWps(string root)
    {
        if (!Directory.Exists(root)) yield break;
        string[] dirs;
        try
        {
            dirs = Directory.GetDirectories(root);
        }
        catch
        {
            yield break;
        }
        foreach (var dir in dirs)
        {
            yield return Path.Combine(dir, "office6", "wpp.exe");
        }
        yield return Path.Combine(root, "office6", "wpp.exe");
    }

    private static string ReadAppPath(string exe)
    {
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                var value = key?.GetValue(null)?.ToString();
                if (!string.IsNullOrWhiteSpace(value)) return value.Trim('"');
            }
            catch
            {
                // ignore
            }
        }
        return "";
    }

    private static PlayerInfo Describe(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        if (name == "powerpnt.exe") return new PlayerInfo(path, PlayerKind.PowerPoint, "/S \"{file}\"");
        if (name == "wpp.exe") return new PlayerInfo(path, PlayerKind.Wps, "\"{file}\"");
        return new PlayerInfo(path, PlayerKind.Unknown, "\"{file}\"");
    }
}
