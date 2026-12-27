namespace PptClient;

/// <summary>统一的程序图标：来自嵌入的 ppt.ico，缺失时退回可执行文件图标或系统默认图标。</summary>
internal static class AppIcon
{
    private static Icon? _small;
    private static Icon? _window;

    public static Icon Small => _small ??= Load(SystemInformation.SmallIconSize);
    public static Icon Window => _window ??= Load(SystemInformation.IconSize);

    private static Icon Load(Size size)
    {
        try
        {
            using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("PptClient.ppt.ico");
            if (stream != null)
            {
                return new Icon(stream, size);
            }
        }
        catch
        {
            // 嵌入资源不可用时继续尝试其他来源。
        }

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                var icon = Icon.ExtractAssociatedIcon(exe);
                if (icon != null) return icon;
            }
        }
        catch
        {
            // ignore
        }

        return SystemIcons.Application;
    }
}
