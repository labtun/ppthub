using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PptClient;

/// <summary>全屏 WebView2 窗口，用于欢迎页和网页模式。</summary>
public class WebDisplayForm : Form
{
    private readonly WebView2 _web;
    private readonly Label _error;
    private bool _ready;
    private bool _allowClose;
    private string? _pendingHtml;
    private string? _pendingUrl;

    public WebDisplayForm()
    {
        Logger.Info("创建 WebDisplayForm");
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        ShowInTaskbar = false;
        BackColor = Color.Black;
        KeyPreview = false;

        _error = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            BackColor = Color.Black,
            TextAlign = ContentAlignment.MiddleCenter,
            Visible = false,
        };
        _web = new WebView2 { Dock = DockStyle.Fill };
        try
        {
            _web.CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = Path.Combine(AppConfig.DataDir, "webview"),
            };
        }
        catch (Exception ex)
        {
            Logger.Error("设置 WebView2 数据目录失败", ex);
        }
        Controls.Add(_web);
        Controls.Add(_error);
        Load += OnLoad;
        FormClosing += (_, e) =>
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }

    private async void OnLoad(object? sender, EventArgs e)
    {
        Logger.Info("WebDisplayForm Load，开始初始化 WebView2");
        try
        {
            await _web.EnsureCoreWebView2Async();
            Logger.Info("WebView2 初始化成功");
            var settings = _web.CoreWebView2.Settings;
            settings.AreDefaultContextMenusEnabled = true;
            settings.AreDevToolsEnabled = true;
            settings.IsStatusBarEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = true;
            _ready = true;
            Logger.Info("应用待显示的欢迎页/网页");
            ApplyPending();
        }
        catch (Exception ex)
        {
            Logger.Error("WebView2 初始化失败", ex);
            _web.Visible = false;
            _error.Text = "WebView2 运行时不可用。\r\n请安装 Microsoft Edge WebView2 Runtime。\r\n" + ex.Message;
            _error.Visible = true;
        }
    }

    public void ShowHtml(string html)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => ShowHtml(html)));
            return;
        }
        _pendingHtml = html;
        _pendingUrl = null;
        if (!Visible) Show();
        BringToFront();
        ApplyPending();
    }

    public void ShowUrl(string url)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => ShowUrl(url)));
            return;
        }
        _pendingUrl = url;
        _pendingHtml = null;
        if (!Visible) Show();
        BringToFront();
        ApplyPending();
    }

    private void ApplyPending()
    {
        if (!_ready) return;
        if (_pendingHtml != null)
        {
            try
            {
                Directory.CreateDirectory(AppConfig.DataDir);
                var file = Path.Combine(AppConfig.DataDir, "welcome.html");
                File.WriteAllText(file, _pendingHtml);
                Logger.Info("导航到欢迎页文件: " + file);
                _web.CoreWebView2.Navigate(new Uri(file).AbsoluteUri);
            }
            catch (Exception ex)
            {
                Logger.Error("加载欢迎页失败", ex);
            }
            _pendingHtml = null;
        }
        else if (!string.IsNullOrWhiteSpace(_pendingUrl))
        {
            try
            {
                _web.CoreWebView2.Navigate(_pendingUrl);
            }
            catch (Exception ex)
            {
                Logger.Error("打开网页失败", ex);
            }
            _pendingUrl = null;
        }
    }

    public void CloseDisplay()
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(CloseDisplay));
            return;
        }
        try
        {
            _web.CoreWebView2?.Navigate("about:blank");
        }
        catch
        {
            // ignore
        }
        Hide();
    }

    public void Shutdown()
    {
        _allowClose = true;
        Close();
    }
}
