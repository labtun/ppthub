using System.Diagnostics;

namespace PptClient;

/// <summary>以子进程方式启动本机 PowerPoint/WPS，并模拟按键翻页。</summary>
public class PlaybackController : IDisposable
{
    private readonly object _gate = new();
    private AppConfig _cfg;
    private volatile Process? _process;
    private PlayerInfo? _player;
    private volatile string? _currentFile;
    private bool _intentionalStop;
    private bool _disposed;
    private string? _suppressFile;
    private System.Threading.Timer? _relaunchTimer;

    public event Action<string>? StatusChanged;

    public PlaybackController(AppConfig cfg)
    {
        _cfg = cfg;
        _player = LocatePlayer(cfg);
    }

    public void Configure(AppConfig cfg)
    {
        lock (_gate)
        {
            _cfg = cfg;
            _player = LocatePlayer(cfg);
        }
    }

    private static PlayerInfo? LocatePlayer(AppConfig cfg)
    {
        return PlayerLocator.LocateFor(PlayerLocator.ParseMode(cfg.PlayerMode), cfg.PlayerPath);
    }

    // 状态查询会被界面定时器高频调用，不加锁，避免与关闭播放器时的等待互相阻塞。
    public string? CurrentFile => _currentFile;

    public bool IsRunning
    {
        get
        {
            try
            {
                return _process is { HasExited: false };
            }
            catch
            {
                return false;
            }
        }
    }

    public bool Play(string file, bool force = false)
    {
        lock (_gate)
        {
            if (_disposed) return false;
            if (!force && _suppressFile != null && string.Equals(_suppressFile, file, StringComparison.OrdinalIgnoreCase))
            {
                Logger.Info("播放器已退出且未开启自动重播，忽略相同内容的播放请求");
                return false;
            }
            if (!force && IsRunning && string.Equals(_currentFile, file, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            StopInternal();
            if (!File.Exists(file))
            {
                Logger.Error("PPT 文件不存在: " + file);
                return false;
            }
            _player = LocatePlayer(_cfg);
            if (_player == null)
            {
                Logger.Error("未找到 " + PlayerLocator.ModeLabel(PlayerLocator.ParseMode(_cfg.PlayerMode)));
                return false;
            }
            if (!force)
            {
                var existing = FindExistingSlideshow(file);
                if (existing != null && Adopt(existing, file, ensureShow: true))
                {
                    return true;
                }
            }
            var argsTemplate = string.IsNullOrWhiteSpace(_cfg.PlayerArgs) ? _player.DefaultArgs : _cfg.PlayerArgs;
            var args = argsTemplate.Replace("{file}", file);
            if (!argsTemplate.Contains("{file}", StringComparison.Ordinal))
            {
                args = argsTemplate + " \"" + file + "\"";
            }
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _player.Path,
                    Arguments = args,
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(file) ?? Environment.CurrentDirectory,
                };
                Logger.Info($"启动播放器: {_player.Path} {args}");
                var p = Process.Start(psi);
                if (p == null) return false;
                _process = p;
                _currentFile = file;
                _intentionalStop = false;
                _suppressFile = null;
                p.EnableRaisingEvents = true;
                p.Exited += OnPlayerExited;
                StatusChanged?.Invoke("播放中");
                var kind = _player.Kind;
                if (kind == PlayerKind.Wps)
                {
                    var proc = p;
                    var targetFile = file;
                    Task.Run(async () =>
                    {
                        await Task.Delay(2500);
                        try
                        {
                            var target = FindPlayerProcess(targetFile) ?? proc;
                            if (!target.HasExited)
                            {
                                if (!NativeInput.HasSlideshowWindow(target.Id))
                                {
                                    var hwnd = NativeInput.FindSlideshowWindow(target.Id);
                                    NativeInput.Activate(hwnd);
                                    NativeInput.SendKey(NativeInput.VkF5);
                                    Logger.Info("WPS 已发送 F5 进入放映");
                                }
                                await BringSlideshowToFrontAsync(target, targetFile, kind);
                            }
                        }
                        catch (InvalidOperationException)
                        {
                            // 进程已退出或已释放，忽略。
                        }
                        catch (Exception ex)
                        {
                            Logger.Error("WPS 启动放映失败", ex);
                        }
                    });
                }
                else
                {
                    var proc = p;
                    var targetFile = file;
                    Task.Run(() => BringSlideshowToFrontAsync(proc, targetFile, kind));
                }
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("启动播放器失败", ex);
                return false;
            }
        }
    }

    private static Process? FindExistingSlideshow(string file)
    {
        var p = FindPlayerProcess(file);
        if (p == null) return null;
        try
        {
            var name = p.ProcessName.ToLowerInvariant();
            var title = p.MainWindowTitle ?? "";
            if (name is "wps" or "wpp")
            {
                // WPS 常把文档交给常驻的 wps.exe，标题能匹配文件即视为可复用。
                return title.Contains(Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase) ? p : null;
            }
            var slideshow = NativeInput.HasSlideshowWindow(p.Id)
                            || title.Contains("幻灯片放映")
                            || title.Contains("Slide Show");
            return slideshow ? p : null;
        }
        catch
        {
            return null;
        }
    }

    private static Process? FindPlayerProcess(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        foreach (var name in new[] { "POWERPNT", "wpp", "wps" })
        {
            var wps = name is "wpp" or "wps";
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (p.HasExited) continue;
                    var title = p.MainWindowTitle ?? "";
                    var stemMatches = stem.Length > 0 &&
                                      title.Contains(stem, StringComparison.OrdinalIgnoreCase);
                    if (!wps)
                    {
                        // PowerPoint 必须仍处于放映状态；人工按 Esc 回到编辑窗口后不复用，避免被重新拉起。
                        if (NativeInput.HasSlideshowWindow(p.Id) && (stemMatches || title.Length == 0)) return p;
                        continue;
                    }
                    // WPS 常驻进程的标题可能不含文件名，标题匹配或仍在放映窗口都视为可复用。
                    if (stemMatches || NativeInput.HasSlideshowWindow(p.Id)) return p;
                }
                catch
                {
                    // ignore
                }
            }
        }
        return null;
    }

    private bool Adopt(Process p, string file, bool ensureShow = false)
    {
        try
        {
            if (p.HasExited) return false;
        }
        catch
        {
            return false;
        }
        _process = p;
        _currentFile = file;
        _intentionalStop = false;
        _suppressFile = null;
        p.EnableRaisingEvents = true;
        p.Exited += OnPlayerExited;
        Logger.Info("复用正在放映的播放器 PID=" + p.Id);
        StatusChanged?.Invoke("播放中");
        if (ensureShow)
        {
            var proc = p;
            var targetFile = file;
            var kind = _player?.Kind ?? PlayerKind.Unknown;
            Task.Run(async () =>
            {
                await Task.Delay(1200);
                try
                {
                    if (proc.HasExited) return;
                    if (!NativeInput.HasSlideshowWindow(proc.Id))
                    {
                        NativeInput.Activate(NativeInput.FindSlideshowWindow(proc.Id));
                        NativeInput.SendKey(NativeInput.VkF5);
                        Logger.Info("复用播放器后发送 F5 进入放映");
                    }
                    await BringSlideshowToFrontAsync(proc, targetFile, kind);
                }
                catch
                {
                    // ignore
                }
            });
        }
        return true;
    }

    // 启动/复用播放器后等待放映窗口出现，把放映窗口置顶一次并切到前台，避免被其他窗口遮挡。
    private static async Task BringSlideshowToFrontAsync(Process proc, string file, PlayerKind kind)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var target = kind == PlayerKind.Wps ? FindPlayerProcess(file) ?? proc : proc;
                if (target.HasExited) return;
                if (NativeInput.HasSlideshowWindow(target.Id))
                {
                    var hwnd = NativeInput.FindSlideshowWindow(target.Id);
                    if (NativeInput.Activate(hwnd))
                    {
                        Logger.Info("已将放映窗口置顶并切到前台");
                        return;
                    }
                }
            }
            catch (InvalidOperationException)
            {
                return;
            }
            catch (Exception ex)
            {
                Logger.Error("置顶播放器失败", ex);
                return;
            }
            await Task.Delay(500);
        }
        Logger.Info("等待播放器放映窗口超时，未能置顶到前台");
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopInternal();
        }
    }

    private void StopInternal()
    {
        _intentionalStop = true;
        _suppressFile = null;
        _relaunchTimer?.Dispose();
        _relaunchTimer = null;
        var p = _process;
        _process = null;
        if (p == null) return;
        try
        {
            if (!p.HasExited)
            {
                // 优先请求播放器正常关闭窗口，避免强制结束被 PowerPoint 判定为上次启动失败，
                // 导致下次启动弹出“安全模式”对话框阻塞放映。超时后再强制结束。
                ClosePlayerGracefully(p);
                if (!p.HasExited)
                {
                    Logger.Info("播放器未在等待时间内退出，强制结束进程");
                    p.Kill(true);
                    p.WaitForExit(3000);
                }
                else
                {
                    Logger.Info("播放器已正常关闭");
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("结束播放器失败", ex);
        }
        finally
        {
            // 不能持有 _gate 调用 Process.Dispose：播放器退出事件的线程可能正阻塞在 OnPlayerExited 等待 _gate，
            // 而 Dispose 会等待事件回调结束，双方互相等待会死锁（重启客户端时卡死在退出流程）。
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    p.Dispose();
                }
                catch
                {
                    // ignore
                }
            });
        }
    }

    // 反复请求正常关闭窗口，兼容播放器刚启动、窗口尚未就绪的情况；超时由调用方强制结束。
    private static void ClosePlayerGracefully(Process p)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(3000);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (p.HasExited) return;
                p.Refresh();
                if (p.CloseMainWindow()) p.WaitForExit(800);
                if (p.HasExited) return;
            }
            catch
            {
                return;
            }
            Thread.Sleep(150);
        }
    }

    public void Reload()
    {
        string? file;
        lock (_gate) file = _currentFile ?? _cfg.DefaultPptPath;
        if (!string.IsNullOrWhiteSpace(file)) Play(file, force: true);
    }

    public bool Next()
    {
        return SendKey(NativeInput.VkNext, "下一页");
    }

    public bool Prev()
    {
        return SendKey(NativeInput.VkPrior, "上一页");
    }

    private bool SendKey(ushort vk, string label)
    {
        Process? p;
        lock (_gate) p = _process;
        if (p == null) return false;
        try
        {
            if (p.HasExited) return false;
            var hwnd = NativeInput.FindSlideshowWindow(p.Id);
            if (hwnd == IntPtr.Zero) return false;

            // 人工操作优先：有前台窗口且不是播放器时不抢焦点；没有前台窗口（例如无人值守/锁屏）时主动激活播放器。
            var fg = NativeInput.ForegroundWindow;
            if (fg == IntPtr.Zero)
            {
                NativeInput.Activate(hwnd);
            }
            else
            {
                NativeInput.GetWindowThreadProcessId(fg, out var fgPid);
                if (fgPid != (uint)p.Id)
                {
                    Logger.Info("前台窗口不是播放器，忽略" + label);
                    return false;
                }
            }
            NativeInput.SendKey(vk);
            Logger.Info("发送" + label);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("发送按键失败", ex);
            return false;
        }
    }

    private void OnPlayerExited(object? sender, EventArgs e)
    {
        Process? exited;
        string? file;
        lock (_gate)
        {
            if (_intentionalStop || _disposed) return;
            if (!ReferenceEquals(sender, _process)) return;
            exited = _process;
            _process = null;
            file = _currentFile;
        }
        Logger.Info("播放器进程已退出");
        exited?.Dispose();
        if (string.IsNullOrWhiteSpace(file)) return;

        // 某些播放器（尤其 WPS）会先启动一个短命进程再交给常驻进程，优先复用仍在放映的常驻进程。
        var existing = FindPlayerProcess(file);
        if (existing != null)
        {
            lock (_gate)
            {
                if (_disposed || _intentionalStop) return;
                if (_process is { HasExited: false }) return;
                if (Adopt(existing, file, ensureShow: true)) return;
            }
        }

        bool autoReplay;
        int delaySeconds;
        lock (_gate)
        {
            if (_disposed || _intentionalStop) return;
            autoReplay = _cfg.AutoReplay;
            delaySeconds = Math.Clamp(_cfg.RelaunchDelaySeconds, 1, 3600);
            if (!autoReplay) _suppressFile = file;
        }

        if (!autoReplay)
        {
            Logger.Info("自动重播未开启，播放器退出后不再重新拉起");
            StatusChanged?.Invoke("播放已结束");
            return;
        }

        StatusChanged?.Invoke($"播放器已退出，{delaySeconds} 秒后自动重播");
        lock (_gate)
        {
            _relaunchTimer?.Dispose();
            _relaunchTimer = new System.Threading.Timer(_ =>
            {
                string? target;
                lock (_gate)
                {
                    if (_disposed || _intentionalStop) return;
                    if (!_cfg.AutoReplay) return;
                    if (_process is { HasExited: false }) return;
                    target = _currentFile;
                }
                if (string.IsNullOrWhiteSpace(target)) return;
                var adopted = FindPlayerProcess(target);
                if (adopted != null)
                {
                    lock (_gate)
                    {
                        if (_disposed || _intentionalStop) return;
                        if (Adopt(adopted, target, ensureShow: true)) return;
                    }
                }
                Logger.Info("自动重新拉起播放器");
                Play(target, force: true);
            }, null, TimeSpan.FromSeconds(delaySeconds), Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
        Stop();
    }
}
