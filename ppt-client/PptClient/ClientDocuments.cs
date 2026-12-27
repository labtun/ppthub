using System.Text.Json.Serialization;

namespace PptClient;

/// <summary>管理客户端 文档\ppt-rc 目录下的 PPT 文件（列出、重命名、删除、上传到内容库、接收纯下发）。</summary>
public static class ClientDocuments
{
    public static string Dir => AppConfig.ContentDir;

    public static DocListResult ListPptFiles()
    {
        var dir = Dir;
        var files = new List<DocFileItem>();
        try
        {
            if (Directory.Exists(dir))
            {
                foreach (var path in Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly))
                {
                    var name = Path.GetFileName(path);
                    if (!IsPptFile(name)) continue;
                    var info = new FileInfo(path);
                    files.Add(new DocFileItem
                    {
                        Name = name,
                        Path = Path.GetFullPath(path),
                        Size = info.Length,
                        ModifiedAt = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds(),
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("读取文档目录失败", ex);
        }
        files.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return new DocListResult { Dir = dir, Files = files };
    }

    public static string Rename(AppConfig cfg, string name, string newName)
    {
        var oldPath = Resolve(name);
        newName = (newName ?? "").Trim();
        if (newName.Length == 0 || newName != Path.GetFileName(newName) ||
            newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException("新文件名不正确");
        }
        if (!IsPptFile(newName))
        {
            throw new InvalidOperationException("新文件名必须以 .ppt 或 .pptx 结尾");
        }
        if (!File.Exists(oldPath))
        {
            throw new InvalidOperationException("文件不存在：" + name);
        }
        var newPath = Path.Combine(Dir, newName);
        if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase)) return newName;
        if (File.Exists(newPath))
        {
            throw new InvalidOperationException("目标文件名已存在：" + newName);
        }
        File.Move(oldPath, newPath);

        var changed = false;
        if (string.Equals(cfg.DefaultPptPath, oldPath, StringComparison.OrdinalIgnoreCase))
        {
            cfg.DefaultPptPath = newPath;
            changed = true;
        }
        if (string.Equals(cfg.LastContentFile, name, StringComparison.OrdinalIgnoreCase))
        {
            cfg.LastContentFile = newName;
            changed = true;
        }
        if (changed) cfg.Save();
        Logger.Info($"远程重命名文档: {name} -> {newName}");
        return newName;
    }

    public static void Delete(AppConfig cfg, string name)
    {
        var path = Resolve(name);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException("文件不存在：" + name);
        }
        File.Delete(path);

        var changed = false;
        if (string.Equals(cfg.DefaultPptPath, path, StringComparison.OrdinalIgnoreCase))
        {
            cfg.DefaultPptPath = "";
            changed = true;
        }
        if (string.Equals(cfg.LastContentFile, name, StringComparison.OrdinalIgnoreCase))
        {
            cfg.LastContentId = "";
            cfg.LastContentFile = "";
            changed = true;
        }
        if (changed) cfg.Save();
        Logger.Info("远程删除文档: " + name);
    }

    public static async Task ImportAsync(ServerClient server, string name, CancellationToken ct)
    {
        var path = Resolve(name);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException("文件不存在：" + name);
        }
        await server.ImportContentAsync(path, ct);
        Logger.Info("文档已上传到内容库: " + name);
    }

    public static async Task<string> PushAsync(ServerClient server, string contentId, string filename, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(contentId))
        {
            throw new InvalidOperationException("缺少内容 ID");
        }
        // 纯下发：只保存到 文档\ppt-rc，不修改默认 PPT、不切换当前播放内容。
        var saved = await server.DownloadContentAsync(contentId, filename, ct);
        Logger.Info("已接收下发文档: " + saved);
        return saved;
    }

    public static bool IsPptFile(string name)
    {
        var ext = Path.GetExtension(name);
        return ext.Equals(".ppt", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".pptx", StringComparison.OrdinalIgnoreCase);
    }

    private static string Resolve(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0 || name != Path.GetFileName(name) ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException("文件名不正确");
        }
        return Path.Combine(Dir, name);
    }
}

public class DocFileItem
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("modified_at")] public long ModifiedAt { get; set; }
}

public class DocListResult
{
    [JsonPropertyName("dir")] public string Dir { get; set; } = "";
    [JsonPropertyName("files")] public List<DocFileItem> Files { get; set; } = new();
}
