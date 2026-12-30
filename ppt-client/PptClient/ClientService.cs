using System.Net;
using System.Net.NetworkInformation;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace PptClient;

/// <summary>设备主服务：注册、WebSocket、状态上报、模式切换与命令处理。</summary>
public class ClientService : IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _shotLock = new(1, 1);
    private static readonly TimeSpan ScreenshotInterval = TimeSpan.FromSeconds(60);
    private readonly string _deviceCode;
    private readonly ServerClient _server;
    private readonly PlaybackController _player;
    private readonly SynchronizationContext _ui;
    private readonly string _version;
    private AppConfig _cfg;
    private CancellationTokenSource _cts = new();
    private WebDisplayForm? _webForm;
    private string _mode = "ppt";
    private string? _currentPptId;
    private string? _currentPptName;
    private string _status = "启动中";
    private string _connection = "连接中";
    private bool _fallbackPlayed;
    private volatile bool _hasServerState;
    private string? _downloadingVersion;
    private bool _disposed;

    public event Action<string>? StatusChanged;
    public event Action<string>? ModeChanged;

    public ClientService(AppConfig cfg, string deviceCode, SynchronizationContext ui)
    {
        _cfg = cfg;
        _deviceCode = deviceCode;
        _ui = ui;
        _version = typeof(ClientService).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        _server = new ServerClient(cfg.NormalizedServerUrl());
        _player = new PlaybackController(cfg);
        _player.StatusChanged += s => SetStatus(s);
        if (!string.IsNullOrEmpty(cfg.DeviceId) && !string.IsNullOrEmpty(cfg.DeviceToken))
        {
            _server.SetCredentials(cfg.DeviceId, cfg.DeviceToken);
        }
    }

    public string Status => _status;
    public string Connection => _connection;
    public string Mode => _mode;
    public AppConfig Config => _cfg;
    public bool IsPlaying => _player.IsRunning;
    public string? CurrentFile => _player.CurrentFile;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => RunAsync(ct));
        }
    }

    public void Reconnect()
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_disposed) return;
            _cts.Cancel();
            _cts.Dispose();
            _cts = new CancellationTokenSource();
            token = _cts.Token;
        }
        _ = Task.Run(() => RunAsync(token));
    }

    public void ApplyConfig(AppConfig cfg)
    {
        lock (_gate) _cfg = cfg;
        _server.SetServerUrl(cfg.NormalizedServerUrl());
        _player.Configure(cfg);
        if (!string.IsNullOrEmpty(cfg.DeviceId) && !string.IsNullOrEmpty(cfg.DeviceToken))
        {
            _server.SetCredentials(cfg.DeviceId, cfg.DeviceToken);
        }
        Reconnect();
    }

    public void Reload()
    {
        _player.Reload();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        if (!_fallbackPlayed)
        {
            _fallbackPlayed = true;
            _ = PlayFallbackDefaultAsync(ct);
        }

        while (!ct.IsCancellationRequested && !_disposed)
        {
            try
            {
                _connection = "连接中";
                await EnsureRegisteredAsync(ct);
                await ConnectAndReceiveAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _connection = "离线";
                SetStatus("离线: " + ex.Message);
                Logger.Error("连接服务端失败", ex);
            }
            try
            {
                await Task.Delay(5000, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    // 离线兜底：稍等片刻再播放本地默认 PPT，在线时先接收服务端 state，避免默认 PPT 刚启动就被内容替换。
    private async Task PlayFallbackDefaultAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(2000, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (ct.IsCancellationRequested || _disposed || _hasServerState || _player.IsRunning) return;
        if (!string.IsNullOrWhiteSpace(_cfg.DefaultPptPath) && File.Exists(_cfg.DefaultPptPath))
        {
            Logger.Info("按本地默认 PPT 启动: " + _cfg.DefaultPptPath);
            _player.Play(_cfg.DefaultPptPath);
            SetStatus("离线播放默认 PPT");
        }
    }

    private async Task EnsureRegisteredAsync(CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(_cfg.DeviceId) && !string.IsNullOrEmpty(_cfg.DeviceToken))
        {
            _server.SetCredentials(_cfg.DeviceId, _cfg.DeviceToken);
            return;
        }
        if (string.IsNullOrWhiteSpace(_cfg.DeviceCode))
        {
            _cfg.DeviceCode = _deviceCode;
        }
        _connection = "注册中";
        SetStatus("正在注册设备");
        var result = await _server.RegisterAsync(_cfg.DeviceCode, Environment.MachineName, LocalMac(), _version, ct);
        _cfg.DeviceId = result.DeviceId;
        _cfg.DeviceToken = result.Token;
        _cfg.DeviceName = result.Name;
        _cfg.Save();
        Logger.Info("设备注册成功: " + result.DeviceId);
        SetStatus("已注册");
    }

    private async Task ConnectAndReceiveAsync(CancellationToken ct)
    {
        using var ws = await _server.ConnectWsAsync(ct);
        _connection = "在线";
        SetStatus("在线");
        Logger.Info("WebSocket 已连接");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var statusTask = StatusLoopAsync(ws, linked.Token);
        var screenshotTask = ScreenshotLoopAsync(linked.Token);
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
                ms.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) continue;
                var text = Encoding.UTF8.GetString(ms.ToArray());
                ms.SetLength(0);
                await DispatchAsync(ws, text, ct);
            }
        }
        finally
        {
            linked.Cancel();
            try
            {
                await statusTask;
            }
            catch
            {
                // ignore
            }
            try
            {
                await screenshotTask;
            }
            catch
            {
                // ignore
            }
            try
            {
                if (ws.State == WebSocketState.Open)
                {
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                }
            }
            catch
            {
                // ignore
            }
            _connection = "已断开";
            SetStatus("连接已断开");
        }
    }

    /// <summary>连接期间每 60 秒截取一次当前屏幕并上传，服务端只保留最新一张。</summary>
    private async Task ScreenshotLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await CaptureAndUploadScreenshotAsync(ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Logger.Error("自动截图失败", ex);
            }
            try
            {
                await Task.Delay(ScreenshotInterval, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task CaptureAndUploadScreenshotAsync(CancellationToken ct)
    {
        await _shotLock.WaitAsync(ct);
        try
        {
            var path = ScreenCapture.CaptureJpeg();
            await _server.UploadScreenshotAsync(path, ct);
            Logger.Info("截图已上传");
        }
        finally
        {
            _shotLock.Release();
        }
    }

    private async Task StatusLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            try
            {
                await SendJsonAsync(ws, BuildStatus(), ct);
            }
            catch (Exception ex)
            {
                Logger.Error("上报状态失败", ex);
                return;
            }
            try
            {
                await Task.Delay(10000, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task DispatchAsync(ClientWebSocket ws, string text, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(text);
        if (!doc.RootElement.TryGetProperty("type", out var typeEl)) return;
        var type = typeEl.GetString();
        switch (type)
        {
            case "state":
                var state = JsonSerializer.Deserialize<StateMessage>(text);
                if (state != null) await HandleStateAsync(state, ct);
                break;
            case "command":
                var cmd = JsonSerializer.Deserialize<CommandMessage>(text);
                if (cmd != null) await HandleCommandAsync(ws, cmd, ct);
                break;
            case "ping":
                await SendJsonAsync(ws, new { type = "pong" }, ct);
                break;
        }
    }

    private async Task HandleStateAsync(StateMessage state, CancellationToken ct)
    {
        _hasServerState = true;
        _mode = string.IsNullOrWhiteSpace(state.Mode) ? "ppt" : state.Mode;
        ModeChanged?.Invoke(_mode);
        if (state.ClientUpdate != null)
        {
            MaybeDownloadUpdate(state.ClientUpdate);
        }

        switch (_mode)
        {
            case "ppt":
            {
                HideWeb();
                string? path = null;
                string? oldContentPath = null;
                if (state.Ppt != null)
                {
                    var downloadName = string.IsNullOrWhiteSpace(state.Ppt.Filename) ? state.Ppt.Name : state.Ppt.Filename;
                    path = LocalContentPath(state.Ppt.Id);
                    if (string.IsNullOrEmpty(path))
                    {
                        try
                        {
                            SetStatus("正在下载 PPT");
                            oldContentPath = CurrentContentPath();
                            path = await _server.DownloadContentAsync(state.Ppt.Id, downloadName, ct);
                            _cfg.LastContentId = state.Ppt.Id;
                            _cfg.LastContentFile = Path.GetFileName(path);
                            _cfg.Save();
                        }
                        catch (Exception ex)
                        {
                            Logger.Error("下载 PPT 失败，尝试使用默认 PPT", ex);
                            path = null;
                        }
                    }
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        _currentPptId = state.Ppt.Id;
                        _currentPptName = state.Ppt.Name;
                    }
                }
                if (string.IsNullOrEmpty(path) && !string.IsNullOrWhiteSpace(_cfg.DefaultPptPath) && File.Exists(_cfg.DefaultPptPath))
                {
                    path = _cfg.DefaultPptPath;
                }
                if (!string.IsNullOrEmpty(path))
                {
                    // 人工退出播放器且未开启自动重播时，Play 会拒绝重复拉起，此时保留“播放已结束”状态。
                    if (_player.Play(path)) SetStatus("播放 PPT");
                    CleanupOldContent(oldContentPath, path);
                }
                else
                {
                    SetStatus("未配置 PPT");
                }
                break;
            }
            case "welcome":
                _player.Stop();
                ShowWebHtml(state.WelcomeHtml);
                SetStatus("欢迎页");
                break;
            case "web":
                _player.Stop();
                ShowWebUrl(state.WebUrl);
                SetStatus("网页模式");
                break;
        }
    }

    private async Task HandleCommandAsync(ClientWebSocket ws, CommandMessage cmd, CancellationToken ct)
    {
        var ok = true;
        var error = "";
        object? data = null;
        switch (cmd.Action)
        {
            case "next":
                ok = _player.Next();
                if (!ok) error = "播放器未运行或不在前台";
                break;
            case "prev":
                ok = _player.Prev();
                if (!ok) error = "播放器未运行或不在前台";
                break;
            case "reload":
                _player.Reload();
                break;
            case "set_default_ppt":
                var defaultPath = (cmd.Path ?? "").Trim();
                if (defaultPath.Length == 0)
                {
                    ok = false;
                    error = "PPT 路径不能为空";
                    break;
                }
                if (!File.Exists(defaultPath))
                {
                    ok = false;
                    error = "客户端未找到文件：" + defaultPath;
                    break;
                }
                lock (_gate)
                {
                    _cfg.DefaultPptPath = defaultPath;
                }
                try
                {
                    _cfg.Save();
                }
                catch (Exception ex)
                {
                    Logger.Error("保存默认 PPT 路径失败", ex);
                    ok = false;
                    error = "保存配置失败：" + ex.Message;
                    break;
                }
                Logger.Info("远程设置默认 PPT: " + defaultPath);
                if (_mode == "ppt" && _player.Play(defaultPath, force: true))
                {
                    SetStatus("播放默认 PPT");
                }
                // 立即上报最新路径，无需等待下一个状态周期。
                await SendJsonAsync(ws, BuildStatus(), ct);
                break;
            case "screenshot":
                try
                {
                    await CaptureAndUploadScreenshotAsync(ct);
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.Message;
                    Logger.Error("截图上传失败", ex);
                }
                break;
            case "list_ppt_files":
                data = ClientDocuments.ListPptFiles();
                break;
            case "rename_ppt_file":
                try
                {
                    var renamed = ClientDocuments.Rename(_cfg, cmd.Name, cmd.NewName);
                    data = new { name = renamed };
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.Message;
                }
                break;
            case "delete_ppt_file":
                try
                {
                    ClientDocuments.Delete(_cfg, cmd.Name);
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.Message;
                }
                break;
            case "import_ppt_file":
                try
                {
                    await ClientDocuments.ImportAsync(_server, cmd.Name, ct);
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.Message;
                    Logger.Error("上传文档到内容库失败", ex);
                }
                break;
            case "push_content":
                try
                {
                    var saved = await ClientDocuments.PushAsync(_server, cmd.ContentId, cmd.Filename, ct);
                    var savedName = Path.GetFileName(saved);
                    // 纯下发覆盖了当前播放内容的同名缓存文件时，清除映射以便下次播放重新下载原内容。
                    if (string.Equals(_cfg.LastContentFile, savedName, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(_cfg.LastContentId, cmd.ContentId, StringComparison.Ordinal))
                    {
                        _cfg.LastContentId = "";
                        _cfg.LastContentFile = "";
                        _cfg.Save();
                    }
                    data = new { filename = savedName };
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.Message;
                    Logger.Error("接收下发文档失败", ex);
                }
                break;
            case "restart_client":
                await SendJsonAsync(ws, new { type = "ack", id = cmd.Id, ok = true, error = "" }, ct);
                _ui.Post(_ => Lifecycle.Restart(applyUpdate: true), null);
                return;
            case "reboot":
                // 按当前要求只做模拟，不真正重启工控机。
                Logger.Info("收到重启电脑指令（模拟模式，未实际执行）");
                await SendJsonAsync(ws, new { type = "ack", id = cmd.Id, ok = true, error = "" }, ct);
                return;
            case "shutdown":
                // 按当前要求只做模拟，不真正关机。
                Logger.Info("收到关机指令（模拟模式，未实际执行）");
                await SendJsonAsync(ws, new { type = "ack", id = cmd.Id, ok = true, error = "" }, ct);
                return;
            default:
                ok = false;
                error = "不支持的操作";
                break;
        }
        await SendJsonAsync(ws, new { type = "ack", id = cmd.Id, ok, error, data }, ct);
    }

    private void MaybeDownloadUpdate(UpdateRef update)
    {
        if (string.IsNullOrWhiteSpace(update.Version)) return;
        if (!Version.TryParse(update.Version, out var remote)) return;
        if (Version.TryParse(_version, out var local) && remote <= local) return;
        if (_downloadingVersion == update.Version) return;
        var dest = Path.Combine(AppConfig.DataDir, "updates", update.Version + ".zip");
        if (File.Exists(dest)) return;
        _downloadingVersion = update.Version;
        _ = Task.Run(async () =>
        {
            try
            {
                SetStatus("正在下载客户端更新 " + update.Version);
                await _server.DownloadClientUpdateAsync(dest, CancellationToken.None);
                Logger.Info("客户端更新已下载: " + dest);
                SetStatus("更新已下载，需重启客户端后生效");
            }
            catch (Exception ex)
            {
                Logger.Error("下载客户端更新失败", ex);
                SetStatus("更新下载失败");
            }
            finally
            {
                _downloadingVersion = null;
            }
        });
    }

    // 内容文件直接保存在“文档\ppt-rc”根目录；仅当记录的内容 ID 与文件名一致且文件存在时才复用。
    private string? LocalContentPath(string id)
    {
        if (!string.Equals(_cfg.LastContentId, id, StringComparison.Ordinal)) return null;
        if (string.IsNullOrWhiteSpace(_cfg.LastContentFile)) return null;
        var path = Path.Combine(AppConfig.ContentDir, _cfg.LastContentFile);
        return File.Exists(path) ? path : null;
    }

    private string? CurrentContentPath()
    {
        if (string.IsNullOrWhiteSpace(_cfg.LastContentFile)) return null;
        return Path.Combine(AppConfig.ContentDir, _cfg.LastContentFile);
    }

    private static void CleanupOldContent(string? oldPath, string newPath)
    {
        if (string.IsNullOrWhiteSpace(oldPath)) return;
        try
        {
            if (string.Equals(Path.GetFullPath(oldPath), Path.GetFullPath(newPath), StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(oldPath))
            {
                File.Delete(oldPath);
                Logger.Info("已清理旧 PPT 文件: " + oldPath);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("清理旧 PPT 文件失败: " + oldPath, ex);
        }
    }

    private void HideWeb()
    {
        _ui.Post(_ =>
        {
            try
            {
                _webForm?.CloseDisplay();
            }
            catch (Exception ex)
            {
                Logger.Error("关闭网页窗口失败", ex);
            }
        }, null);
    }

    private void ShowWebHtml(string html)
    {
        Logger.Info("准备显示欢迎页, 长度=" + html.Length);
        _ui.Post(_ =>
        {
            try
            {
                Logger.Info("UI 线程创建/显示欢迎页");
                EnsureWebForm();
                _webForm!.ShowHtml(html);
            }
            catch (Exception ex)
            {
                Logger.Error("显示欢迎页失败", ex);
            }
        }, null);
    }

    private void ShowWebUrl(string url)
    {
        Logger.Info("准备显示网页: " + url);
        _ui.Post(_ =>
        {
            try
            {
                Logger.Info("UI 线程创建/显示网页");
                EnsureWebForm();
                _webForm!.ShowUrl(url);
            }
            catch (Exception ex)
            {
                Logger.Error("显示网页失败", ex);
            }
        }, null);
    }

    private void EnsureWebForm()
    {
        if (_webForm == null || _webForm.IsDisposed)
        {
            _webForm = new WebDisplayForm();
        }
    }

    private object BuildStatus()
    {
        return new
        {
            type = "status",
            mode = _mode,
            playing = _player.IsRunning,
            ppt_id = _currentPptId ?? "",
            ppt_name = _currentPptName ?? "",
            default_ppt_path = _cfg.DefaultPptPath ?? "",
            client_version = _version,
            ip = LocalIPv4(),
            mac = LocalMac(),
            hostname = Environment.MachineName,
            message = _status,
        };
    }

    private async Task SendJsonAsync(ClientWebSocket ws, object obj, CancellationToken ct)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(obj);
        await _sendLock.WaitAsync(ct);
        try
        {
            if (ws.State == WebSocketState.Open)
            {
                await ws.SendAsync(data, WebSocketMessageType.Text, true, ct);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void SetStatus(string status)
    {
        _status = status;
        StatusChanged?.Invoke(status);
    }

    public static string LocalIPv4()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    {
                        return addr.Address.ToString();
                    }
                }
            }
        }
        catch
        {
            // ignore
        }
        return "";
    }

    public static string LocalMac()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var mac = nic.GetPhysicalAddress().GetAddressBytes();
                if (mac.Length == 6)
                {
                    return string.Join(":", mac.Select(b => b.ToString("X2")));
                }
            }
        }
        catch
        {
            // ignore
        }
        return "";
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _cts.Cancel();
            _cts.Dispose();
        }
        _player.Dispose();
        _ui.Post(_ =>
        {
            try
            {
                _webForm?.Shutdown();
            }
            catch
            {
                // ignore
            }
        }, null);
        _server.Dispose();
    }
}
