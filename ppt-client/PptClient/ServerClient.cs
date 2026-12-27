using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json.Serialization;

namespace PptClient;

public class RegisterResult
{
    [JsonPropertyName("device_id")] public string DeviceId { get; set; } = "";
    [JsonPropertyName("token")] public string Token { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("mode")] public string Mode { get; set; } = "ppt";
}

public class PptRef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("filename")] public string Filename { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}

public class UpdateRef
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}

public class StateMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("mode")] public string Mode { get; set; } = "ppt";
    [JsonPropertyName("ppt")] public PptRef? Ppt { get; set; }
    [JsonPropertyName("welcome_html")] public string WelcomeHtml { get; set; } = "";
    [JsonPropertyName("web_url")] public string WebUrl { get; set; } = "";
    [JsonPropertyName("client_update")] public UpdateRef? ClientUpdate { get; set; }
}

public class CommandMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("new_name")] public string NewName { get; set; } = "";
    [JsonPropertyName("content_id")] public string ContentId { get; set; } = "";
    [JsonPropertyName("filename")] public string Filename { get; set; } = "";
}

public class ClientUpdateInfo
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("filename")] public string Filename { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
}

public class ServerClient : IDisposable
{
    private readonly HttpClient _http;
    private string _baseUrl;
    private string _deviceId = "";
    private string _token = "";

    public ServerClient(string serverUrl)
    {
        _baseUrl = Normalize(serverUrl);
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }

    public string BaseUrl => _baseUrl;

    public void SetServerUrl(string url) => _baseUrl = Normalize(url);

    public void SetCredentials(string deviceId, string token)
    {
        _deviceId = deviceId;
        _token = token;
    }

    private static string Normalize(string url)
    {
        var s = (url ?? "").Trim();
        if (s.Length == 0) s = "http://127.0.0.1:8080";
        if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            s = "http://" + s;
        }
        return s.TrimEnd('/');
    }

    public async Task<RegisterResult> RegisterAsync(string code, string hostname, string mac, string version, CancellationToken ct)
    {
        var body = new
        {
            code,
            hostname,
            mac,
            client_version = version,
        };
        using var resp = await _http.PostAsJsonAsync(_baseUrl + "/api/device/register", body, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(ExtractError(text, (int)resp.StatusCode));
        }
        var result = System.Text.Json.JsonSerializer.Deserialize<RegisterResult>(text);
        if (result == null) throw new InvalidOperationException("注册响应为空");
        SetCredentials(result.DeviceId, result.Token);
        return result;
    }

    public async Task<ClientWebSocket> ConnectWsAsync(CancellationToken ct)
    {
        var wsUrl = _baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? "wss://" + _baseUrl[8..]
            : "ws://" + _baseUrl[7..];
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("X-Device-Id", _deviceId);
        ws.Options.SetRequestHeader("X-Device-Token", _token);
        await ws.ConnectAsync(new Uri(wsUrl + "/api/device/ws"), ct);
        return ws;
    }

    public async Task<string> DownloadContentAsync(string contentId, string filename, CancellationToken ct)
    {
        var dir = AppConfig.ContentDir;
        Directory.CreateDirectory(dir);
        var safe = Sanitize(filename);
        var tmp = Path.Combine(dir, safe + "." + Guid.NewGuid().ToString("N") + ".tmp");
        using (var req = DeviceRequest(HttpMethod.Get, "/api/device/files/" + contentId))
        using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException("下载内容失败: " + (int)resp.StatusCode);
            }
            await using var fs = File.Create(tmp);
            await resp.Content.CopyToAsync(fs, ct);
        }
        return MoveIntoPlace(tmp, dir, safe);
    }

    // 直接覆盖同名文件；若旧文件正被播放器占用，则改存为“名称 (2).ext”等，不影响播放。
    private static string MoveIntoPlace(string tmp, string dir, string filename)
    {
        var stem = Path.GetFileNameWithoutExtension(filename);
        var ext = Path.GetExtension(filename);
        Exception? last = null;
        for (var i = 1; i <= 99; i++)
        {
            var name = i == 1 ? filename : $"{stem} ({i}){ext}";
            var dest = Path.Combine(dir, name);
            try
            {
                File.Move(tmp, dest, true);
                return dest;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
            }
        }
        try { File.Delete(tmp); } catch { /* ignore */ }
        throw new IOException("无法保存下载的 PPT: " + filename, last);
    }

    public async Task<ClientUpdateInfo?> GetClientUpdateAsync(CancellationToken ct)
    {
        using var req = DeviceRequest(HttpMethod.Get, "/api/device/client-update");
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;
        var info = await resp.Content.ReadFromJsonAsync<ClientUpdateInfo>(cancellationToken: ct);
        return info;
    }

    public async Task<string> DownloadClientUpdateAsync(string destPath, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        using var req = DeviceRequest(HttpMethod.Get, "/api/device/client-update/file");
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("下载升级包失败: " + (int)resp.StatusCode);
        }
        var tmp = destPath + ".tmp";
        await using (var fs = File.Create(tmp))
        {
            await resp.Content.CopyToAsync(fs, ct);
        }
        File.Move(tmp, destPath, true);
        return destPath;
    }

    public async Task ImportContentAsync(string path, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        await using var fs = File.OpenRead(path);
        var content = new StreamContent(fs);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(content, "file", Path.GetFileName(path));
        using var req = DeviceRequest(HttpMethod.Post, "/api/device/documents/import");
        req.Content = form;
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(ExtractError(text, (int)resp.StatusCode));
        }
    }

    public async Task UploadScreenshotAsync(string path, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var bytes = await File.ReadAllBytesAsync(path, ct);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(content, "file", "screenshot.jpg");
        using var req = DeviceRequest(HttpMethod.Post, "/api/device/screenshot");
        req.Content = form;
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(ExtractError(text, (int)resp.StatusCode));
        }
    }

    public async Task<bool> TestConnectionAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(_baseUrl + "/", ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private HttpRequestMessage DeviceRequest(HttpMethod method, string path)
    {
        var req = new HttpRequestMessage(method, _baseUrl + path);
        req.Headers.Add("X-Device-Id", _deviceId);
        req.Headers.Add("X-Device-Token", _token);
        return req;
    }

    private static string Sanitize(string name)
    {
        name = Path.GetFileName(name);
        return string.IsNullOrWhiteSpace(name) ? "content.pptx" : name;
    }

    private static string ExtractError(string text, int status)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("error", out var e)) return e.GetString() ?? $"HTTP {status}";
        }
        catch
        {
            // ignore
        }
        return $"HTTP {status}";
    }

    public void Dispose() => _http.Dispose();
}
