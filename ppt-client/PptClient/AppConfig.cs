using System.Text.Json;

namespace PptClient;

public class AppConfig
{
    public string ServerUrl { get; set; } = "http://127.0.0.1:8080";
    public string DeviceCode { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceToken { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string DefaultPptPath { get; set; } = "";
    public string PlayerMode { get; set; } = "PowerPoint";
    public string PlayerPath { get; set; } = "";
    public string PlayerArgs { get; set; } = "";
    public bool AutoReplay { get; set; } = false;
    public int RelaunchDelaySeconds { get; set; } = 10;
    public bool IdleMinimize { get; set; } = true;
    public int IdleMinimizeSeconds { get; set; } = 30;
    public bool StartWithWindows { get; set; } = true;
    public string LastContentId { get; set; } = "";
    public string LastContentFile { get; set; } = "";

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PptClient");

    public static string ConfigPath => Path.Combine(Dir, "config.json");
    public static string DataDir => Path.Combine(Dir, "data");

    /// <summary>下发的 PPT 直接保存在“文档\ppt-rc”下，便于现场人员直接查看。</summary>
    public static string ContentDir
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(docs)) return Path.Combine(DataDir, "content");
            return Path.Combine(docs, "ppt-rc");
        }
    }
    public static string LogDir => Path.Combine(Dir, "logs");
    public static string StopFlagPath => Path.Combine(Dir, "stop.flag");

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json);
                if (cfg != null)
                {
                    MigrateLegacyMode(json, cfg);
                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("读取配置失败", ex);
        }
        return new AppConfig();
    }

    /// <summary>旧版本没有 PlayerMode 字段：按已配置的播放器路径推断 PowerPoint / WPS，避免升级后切错模式。</summary>
    private static void MigrateLegacyMode(string json, AppConfig cfg)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            if (doc.RootElement.TryGetProperty(nameof(PlayerMode), out _)) return;
            if (PlayerLocator.KindOf(cfg.PlayerPath) == PlayerKind.Wps)
            {
                cfg.PlayerMode = "WPS";
            }
        }
        catch
        {
            // 配置结构异常时保持默认值。
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        var tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, ConfigPath, true);
    }

    public string NormalizedServerUrl()
    {
        var url = (ServerUrl ?? "").Trim();
        if (url.Length == 0) url = "http://127.0.0.1:8080";
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "http://" + url;
        }
        return url.TrimEnd('/');
    }
}
