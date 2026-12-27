using System.Diagnostics;

namespace PptClient;

public class TrayAppContext : ApplicationContext
{
    private readonly AppConfig _cfg;
    private readonly string _deviceCode;
    private readonly ClientService _service;
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _watchdogTimer;
    private ConfigForm? _configForm;
    private bool _exiting;

    public TrayAppContext(AppConfig cfg, string deviceCode)
    {
        _cfg = cfg;
        _deviceCode = deviceCode;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _service = new ClientService(cfg, deviceCode, _ui);
        _service.StatusChanged += status => _ui.Post(_ => UpdateTooltip(status), null);

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开配置", null, (_, _) => ShowConfig());
        menu.Items.Add("重新播放", null, (_, _) => _service.Reload());
        var rdpItem = new ToolStripMenuItem("断开 RDP 但不锁屏");
        rdpItem.Click += (_, _) => _ui.Post(_ => Lifecycle.DisconnectRdp(), null);
        menu.Items.Add(rdpItem);
        menu.Items.Add("打开日志目录", null, (_, _) => OpenLogs());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Quit());
        // 仅在远程桌面会话中显示；会话可随时连接/断开，打开菜单时再判断。
        menu.Opening += (_, _) => rdpItem.Visible = Lifecycle.IsRdpSession();

        _tray = new NotifyIcon
        {
            Icon = AppIcon.Small,
            Text = "PPT 控制客户端",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => ShowConfig();

        _service.Start();

        _watchdogTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _watchdogTimer.Tick += (_, _) => WatchdogManager.EnsureRunning(Environment.ProcessId);
        _watchdogTimer.Start();
    }

    private void UpdateTooltip(string status)
    {
        var text = "PPT 控制客户端 - " + status;
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    private void ShowConfig()
    {
        if (_configForm == null || _configForm.IsDisposed)
        {
            _configForm = new ConfigForm(_cfg, _deviceCode, _service);
            _configForm.FormClosed += (_, _) => _configForm = null;
        }
        if (!_configForm.Visible) _configForm.Show();
        _configForm.WindowState = FormWindowState.Normal;
        _configForm.Activate();
        _configForm.BringToFront();
    }

    private static void OpenLogs()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.LogDir);
            Process.Start(new ProcessStartInfo("explorer.exe", AppConfig.LogDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Error("打开日志目录失败", ex);
        }
    }

    private void Quit()
    {
        if (_exiting) return;
        _exiting = true;
        _watchdogTimer.Stop();
        _watchdogTimer.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _service.Dispose();
        Lifecycle.Quit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_exiting)
        {
            _exiting = true;
            _watchdogTimer.Stop();
            _watchdogTimer.Dispose();
            _tray.Dispose();
            _service.Dispose();
        }
        base.Dispose(disposing);
    }
}
