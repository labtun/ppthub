using System.Diagnostics;

namespace PptClient;

/// <summary>
/// 经典的本地配置窗口：菜单栏 + 分组设置 + 底部状态栏。
/// 只承担本机配置与简单操作，不重复管理端功能。
/// </summary>
public class ConfigForm : Form
{
    private readonly ClientService _service;
    private readonly AppConfig _cfg;
    private readonly string _deviceCode;

    private readonly TextBox _code = new() { ReadOnly = true, Font = new Font("Consolas", 9.75f) };
    private readonly TextBox _server = new();
    private readonly TextBox _defaultPpt = new();
    private readonly TextBox _player = new();
    private readonly TextBox _args = new();
    private readonly RadioButton _modePpt = new() { Text = "PowerPoint", AutoSize = true };
    private readonly RadioButton _modeWps = new() { Text = "WPS 演示", AutoSize = true };
    private readonly CheckBox _autoReplay = new() { Text = "播放结束后自动重新播放", AutoSize = true };
    private readonly NumericUpDown _delay = new() { Minimum = 1, Maximum = 3600, Width = 64 };
    private readonly CheckBox _idleMinimize = new() { Text = "无操作时自动最小化配置界面", AutoSize = true };
    private readonly NumericUpDown _idleDelay = new() { Minimum = 1, Maximum = 3600, Width = 64 };
    private readonly CheckBox _startup = new() { Text = "开机自动启动客户端（登录 Windows 后自动运行）", AutoSize = true };

    private readonly Button _copyBtn = NewButton("复制");
    private readonly Button _testBtn = NewButton("测试连接");
    private readonly Button _registerBtn = NewButton("注册 / 重新注册");
    private readonly Button _detectBtn = NewButton("自动检测");
    private readonly Button _saveBtn = NewButton("保存");
    private readonly Button _closeBtn = NewButton("关闭");

    private readonly StatusStrip _statusStrip = new();
    private readonly ToolStripStatusLabel _connStatus = new("连接：连接中");
    private readonly ToolStripStatusLabel _playStatus = new("播放：未播放");
    private readonly ToolStripStatusLabel _message = new("就绪") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _deviceLabel = new();
    private readonly ToolStripStatusLabel _versionLabel = new();
    private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _idleTimer = new() { Interval = 1000 };
    private readonly InputActivityFilter _activityFilter;

    private DateTime _messageAt = DateTime.MinValue;
    private long _lastActivityTick = Environment.TickCount64;

    public ConfigForm(AppConfig cfg, string deviceCode, ClientService service)
    {
        _cfg = cfg;
        _deviceCode = deviceCode;
        _service = service;

        Text = "PPT 客户端设置";
        Icon = AppIcon.Window;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(780, 610);
        MinimumSize = Size;
        MaximizeBox = false;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = SystemColors.Control;

        var mode = PlayerLocator.ParseMode(cfg.PlayerMode);
        _modePpt.Checked = mode != PlayerKind.Wps;
        _modeWps.Checked = mode == PlayerKind.Wps;

        BuildUi();
        LoadValues(cfg, mode);
        WireEvents();

        _activityFilter = new InputActivityFilter(NoteActivity);
        Application.AddMessageFilter(_activityFilter);
        Activated += (_, _) => NoteActivity();
        _idleTimer.Tick += (_, _) => CheckIdle();
        _idleTimer.Start();

        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();
        FormClosed += (_, _) =>
        {
            _statusTimer.Dispose();
            _idleTimer.Dispose();
            Application.RemoveMessageFilter(_activityFilter);
        };

        RefreshStatus();
        ShowMessage("修改设置后点击「保存」或按 Ctrl+S 生效");
    }

    private void BuildUi()
    {
        // 添加顺序影响停靠结果：先内容，再按钮和状态栏，最后菜单栏。
        Controls.Add(BuildContent());
        Controls.Add(BuildButtonBar());
        Controls.Add(BuildStatusStrip());
        Controls.Add(BuildMenu());
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip { Font = Font };

        var file = new ToolStripMenuItem("文件(&F)");
        var save = new ToolStripMenuItem("保存(&S)", null, (_, _) => SaveConfig(true))
        {
            ShortcutKeys = Keys.Control | Keys.S,
            ShowShortcutKeys = true,
        };
        var exit = new ToolStripMenuItem("关闭(&C)", null, (_, _) => Close());
        file.DropDownItems.Add(save);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(exit);

        var actions = new ToolStripMenuItem("操作(&O)");
        actions.DropDownItems.Add(new ToolStripMenuItem("测试服务端连接(&T)", null, async (_, _) => await TestConnectionAsync()));
        actions.DropDownItems.Add(new ToolStripMenuItem("注册 / 重新注册(&R)", null, async (_, _) => await RegisterAsync()));
        actions.DropDownItems.Add(new ToolStripMenuItem("重新播放(&P)", null, (_, _) => ReloadPlayback()));
        actions.DropDownItems.Add(new ToolStripSeparator());
        actions.DropDownItems.Add(new ToolStripMenuItem("打开日志目录(&L)", null, (_, _) => OpenLogs()));

        var help = new ToolStripMenuItem("帮助(&H)");
        help.DropDownItems.Add(new ToolStripMenuItem("关于(&A)", null, (_, _) => ShowAbout()));

        menu.Items.AddRange(new ToolStripItem[] { file, actions, help });
        MainMenuStrip = menu;
        return menu;
    }

    private Control BuildContent()
    {
        // 行高全部由内容决定，剩余空间交给最后一行，避免写死像素高度导致高 DPI 下挤压控件。
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(12, 10, 12, 10),
            BackColor = SystemColors.Control,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        root.Controls.Add(BuildConnectionGroup(), 0, 0);
        root.Controls.Add(BuildPlaybackGroup(), 0, 1);
        root.Controls.Add(BuildInterfaceGroup(), 0, 2);
        root.Controls.Add(BuildStartupGroup(), 0, 3);
        return root;
    }

    private GroupBox BuildConnectionGroup()
    {
        var group = NewGroup("设备与连接");
        var grid = NewGrid(3, 2);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));

        grid.Controls.Add(NewLabel("设备码"), 0, 0);
        _code.Dock = DockStyle.Fill;
        _code.Margin = new Padding(0, 6, 8, 6);
        _code.BackColor = SystemColors.Control;
        _code.TabIndex = 0;
        grid.Controls.Add(_code, 1, 0);
        _copyBtn.Dock = DockStyle.Fill;
        _copyBtn.Margin = new Padding(0, 5, 0, 5);
        _copyBtn.TabIndex = 1;
        grid.Controls.Add(_copyBtn, 2, 0);

        grid.Controls.Add(NewLabel("服务端地址"), 0, 1);
        _server.Dock = DockStyle.Fill;
        _server.Margin = new Padding(0, 6, 8, 6);
        _server.TabIndex = 2;
        grid.Controls.Add(_server, 1, 1);
        _testBtn.Dock = DockStyle.Fill;
        _testBtn.Margin = new Padding(0, 5, 0, 5);
        _testBtn.TabIndex = 3;
        grid.Controls.Add(_testBtn, 2, 1);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildPlaybackGroup()
    {
        var group = NewGroup("播放");
        var grid = NewGrid(3, 5);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 178));

        // 播放器模式：先选模式，再确认该模式的程序路径。
        grid.Controls.Add(NewLabel("播放器模式"), 0, 0);
        var modePanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 4),
        };
        _modePpt.Margin = new Padding(0, 2, 18, 0);
        _modePpt.TabIndex = 0;
        _modeWps.Margin = new Padding(0, 2, 0, 0);
        _modeWps.TabIndex = 1;
        modePanel.Controls.Add(_modePpt);
        modePanel.Controls.Add(_modeWps);
        grid.Controls.Add(modePanel, 1, 0);
        grid.SetColumnSpan(modePanel, 2);

        grid.Controls.Add(NewLabel("程序路径"), 0, 1);
        _player.Dock = DockStyle.Fill;
        _player.Margin = new Padding(0, 6, 8, 6);
        _player.TabIndex = 2;
        grid.Controls.Add(_player, 1, 1);
        var playerButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
        };
        _detectBtn.Margin = new Padding(0, 0, 8, 0);
        _detectBtn.TabIndex = 3;
        var playerBrowse = BrowseButton("选择可执行文件", "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*", _player, BrowseKind.Player);
        playerBrowse.TabIndex = 4;
        playerButtons.Controls.Add(_detectBtn);
        playerButtons.Controls.Add(playerBrowse);
        grid.Controls.Add(playerButtons, 2, 1);

        grid.Controls.Add(NewLabel("启动参数"), 0, 2);
        _args.Dock = DockStyle.Fill;
        _args.Margin = new Padding(0, 6, 8, 6);
        _args.TabIndex = 5;
        grid.Controls.Add(_args, 1, 2);
        grid.SetColumnSpan(_args, 2);

        grid.Controls.Add(NewLabel("默认 PPT"), 0, 3);
        _defaultPpt.Dock = DockStyle.Fill;
        _defaultPpt.Margin = new Padding(0, 6, 8, 6);
        _defaultPpt.TabIndex = 6;
        grid.Controls.Add(_defaultPpt, 1, 3);
        var pptBrowse = BrowseButton("选择默认 PPT", "PPT 文件 (*.ppt;*.pptx)|*.ppt;*.pptx|所有文件 (*.*)|*.*", _defaultPpt, BrowseKind.Ppt);
        pptBrowse.Dock = DockStyle.Fill;
        pptBrowse.Margin = new Padding(0, 5, 0, 5);
        pptBrowse.TabIndex = 7;
        grid.Controls.Add(pptBrowse, 2, 3);

        // 自动重播默认关闭，避免人工强制退出后又被重新拉起。
        var replay = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 0),
        };
        _autoReplay.Margin = new Padding(0, 3, 0, 0);
        _autoReplay.TabIndex = 8;
        replay.Controls.Add(_autoReplay);
        replay.Controls.Add(new Label
        {
            Text = "延迟",
            AutoSize = true,
            Margin = new Padding(18, 5, 4, 0),
        });
        _delay.Margin = new Padding(0, 1, 4, 0);
        _delay.TabIndex = 9;
        replay.Controls.Add(_delay);
        replay.Controls.Add(new Label
        {
            Text = "秒后重新打开",
            AutoSize = true,
            Margin = new Padding(0, 5, 0, 0),
        });
        grid.Controls.Add(replay, 1, 4);
        grid.SetColumnSpan(replay, 2);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildInterfaceGroup()
    {
        var group = NewGroup("界面");
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
        };
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
        };
        _idleMinimize.Margin = new Padding(0, 3, 0, 0);
        _idleMinimize.TabIndex = 0;
        row.Controls.Add(_idleMinimize);
        row.Controls.Add(new Label
        {
            Text = "超时",
            AutoSize = true,
            Margin = new Padding(18, 5, 4, 0),
        });
        _idleDelay.Margin = new Padding(0, 1, 4, 0);
        _idleDelay.TabIndex = 1;
        row.Controls.Add(_idleDelay);
        row.Controls.Add(new Label
        {
            Text = "秒",
            AutoSize = true,
            Margin = new Padding(0, 5, 0, 0),
        });
        panel.Controls.Add(row);
        panel.Controls.Add(new Label
        {
            Text = "连续无操作达到设定秒数后自动最小化，避免遮挡播放画面；欢迎页和网页模式窗口不受影响。",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 6, 0, 0),
        });
        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildStartupGroup()
    {
        var group = NewGroup("启动");
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
        };
        _startup.Margin = new Padding(0, 2, 0, 0);
        _startup.TabIndex = 0;
        panel.Controls.Add(_startup);
        panel.Controls.Add(new Label
        {
            Text = "登录 Windows 后自动运行并保持终端在线；关闭后只能手动启动客户端。",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 6, 0, 0),
        });
        group.Controls.Add(panel);
        return group;
    }

    private Control BuildButtonBar()
    {
        // 高度由按钮内容决定，不再写死像素；所有按钮共用同一套外边距保证纵向对齐。
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 1,
            Padding = new Padding(12, 8, 12, 8),
            BackColor = SystemColors.Control,
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var buttons = new FlowLayoutPanel
        {
            Anchor = AnchorStyles.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = SystemColors.Control,
            Margin = new Padding(0),
        };
        _registerBtn.Margin = new Padding(0, 0, 8, 0);
        _registerBtn.TabIndex = 0;
        _saveBtn.Margin = new Padding(0, 0, 8, 0);
        _saveBtn.TabIndex = 1;
        _closeBtn.Margin = new Padding(0);
        _closeBtn.TabIndex = 2;
        _saveBtn.MinimumSize = new Size(80, 0);
        _closeBtn.MinimumSize = new Size(80, 0);
        buttons.Controls.Add(_registerBtn);
        buttons.Controls.Add(_saveBtn);
        buttons.Controls.Add(_closeBtn);
        bar.Controls.Add(buttons);
        return bar;
    }

    private StatusStrip BuildStatusStrip()
    {
        _statusStrip.SizingGrip = true;
        _statusStrip.Font = Font;
        _statusStrip.BackColor = SystemColors.Control;

        _connStatus.AutoSize = true;
        _playStatus.AutoSize = true;
        _playStatus.BorderSides = ToolStripStatusLabelBorderSides.Left;
        _playStatus.BorderStyle = Border3DStyle.Etched;
        _message.BorderSides = ToolStripStatusLabelBorderSides.Left;
        _message.BorderStyle = Border3DStyle.Etched;
        _deviceLabel.Text = "设备码：" + _deviceCode;
        _deviceLabel.AutoSize = true;
        _deviceLabel.BorderSides = ToolStripStatusLabelBorderSides.Left;
        _deviceLabel.BorderStyle = Border3DStyle.Etched;
        _versionLabel.Text = "v" + (typeof(ConfigForm).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
        _versionLabel.AutoSize = true;
        _versionLabel.BorderSides = ToolStripStatusLabelBorderSides.Left;
        _versionLabel.BorderStyle = Border3DStyle.Etched;

        _statusStrip.Items.AddRange(new ToolStripItem[]
        {
            _connStatus,
            _playStatus,
            _message,
            _deviceLabel,
            _versionLabel,
        });
        return _statusStrip;
    }

    private void LoadValues(AppConfig cfg, PlayerKind mode)
    {
        _code.Text = _deviceCode;
        _server.Text = cfg.ServerUrl;
        _defaultPpt.Text = cfg.DefaultPptPath;
        _player.Text = cfg.PlayerPath;
        _args.Text = cfg.PlayerArgs;
        _autoReplay.Checked = cfg.AutoReplay;
        _delay.Value = Math.Clamp(cfg.RelaunchDelaySeconds, (int)_delay.Minimum, (int)_delay.Maximum);
        _delay.Enabled = _autoReplay.Checked;
        _idleMinimize.Checked = cfg.IdleMinimize;
        _idleDelay.Value = Math.Clamp(cfg.IdleMinimizeSeconds, (int)_idleDelay.Minimum, (int)_idleDelay.Maximum);
        _idleDelay.Enabled = _idleMinimize.Checked;
        _startup.Checked = cfg.StartWithWindows || StartupManager.IsEnabled();

        _server.PlaceholderText = "http://192.168.1.10:8080";
        _defaultPpt.PlaceholderText = @"C:\ppts\welcome.pptx";
        ApplyModeHints(mode);
        if (string.IsNullOrWhiteSpace(_args.Text)) _args.Text = DefaultArgs(mode);
    }

    private void WireEvents()
    {
        _modePpt.CheckedChanged += (_, _) => { if (_modePpt.Checked) OnModeChanged(PlayerKind.PowerPoint); };
        _modeWps.CheckedChanged += (_, _) => { if (_modeWps.Checked) OnModeChanged(PlayerKind.Wps); };
        _autoReplay.CheckedChanged += (_, _) => _delay.Enabled = _autoReplay.Checked;
        _idleMinimize.CheckedChanged += (_, _) => _idleDelay.Enabled = _idleMinimize.Checked;

        _copyBtn.Click += (_, _) => CopyDeviceCode();
        _testBtn.Click += async (_, _) => await TestConnectionAsync();
        _registerBtn.Click += async (_, _) => await RegisterAsync();
        _detectBtn.Click += (_, _) => DetectPlayer();
        _saveBtn.Click += (_, _) => SaveConfig(true);
        _closeBtn.Click += (_, _) => Close();

        AcceptButton = _saveBtn;
    }

    private PlayerKind SelectedMode() => _modeWps.Checked ? PlayerKind.Wps : PlayerKind.PowerPoint;

    private static string DefaultArgs(PlayerKind kind) => kind == PlayerKind.Wps ? "\"{file}\"" : "/S \"{file}\"";

    private void ApplyModeHints(PlayerKind kind)
    {
        _player.PlaceholderText = kind == PlayerKind.Wps
            ? @"C:\Program Files\Kingsoft\WPS Office\office6\wpp.exe"
            : @"C:\Program Files\Microsoft Office\root\Office16\POWERPNT.EXE";
        _args.PlaceholderText = DefaultArgs(kind);
    }

    private void OnModeChanged(PlayerKind kind)
    {
        ApplyModeHints(kind);
        // 参数为空或仍是另一模式的默认值时，跟随模式切换到对应默认参数。
        var other = DefaultArgs(kind == PlayerKind.Wps ? PlayerKind.PowerPoint : PlayerKind.Wps);
        if (string.IsNullOrWhiteSpace(_args.Text) ||
            string.Equals(_args.Text.Trim(), other, StringComparison.OrdinalIgnoreCase))
        {
            _args.Text = DefaultArgs(kind);
        }

        // 原路径属于另一种播放器时，自动换成当前模式的程序。
        var current = _player.Text.Trim();
        if (current.Length > 0 && File.Exists(current) && PlayerLocator.KindOf(current) != kind)
        {
            var found = PlayerLocator.LocateFor(kind);
            if (found != null) _player.Text = found.Path;
        }
        ShowMessage("已切换到 " + PlayerLocator.ModeLabel(kind) + " 模式", null);
    }

    private void CopyDeviceCode()
    {
        try
        {
            Clipboard.SetText(_deviceCode);
            ShowMessage("设备码已复制到剪贴板", Color.DarkGreen);
        }
        catch
        {
            ShowMessage("复制失败，请手动选择设备码", Color.DarkRed);
        }
    }

    private void DetectPlayer()
    {
        var kind = SelectedMode();
        var player = PlayerLocator.LocateFor(kind);
        if (player == null)
        {
            ShowMessage("未检测到 " + PlayerLocator.ModeLabel(kind) + "，请手动选择程序路径", Color.DarkRed);
            return;
        }
        _player.Text = player.Path;
        _args.Text = player.DefaultArgs;
        ShowMessage("已检测到 " + player.Path, Color.DarkGreen);
    }

    private bool SaveConfig(bool apply)
    {
        var mode = SelectedMode();
        var playerPath = _player.Text.Trim();
        if (playerPath.Length > 0 && File.Exists(playerPath))
        {
            var actual = PlayerLocator.KindOf(playerPath);
            if (actual != PlayerKind.Unknown && actual != mode)
            {
                var answer = MessageBox.Show(this,
                    $"当前选择的是“{PlayerLocator.ModeLabel(mode)}”模式，但程序路径对应“{PlayerLocator.ModeLabel(actual)}”。\r\n\r\n仍要保存吗？",
                    "程序与模式不匹配", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes) return false;
            }
        }

        _cfg.ServerUrl = _server.Text.Trim();
        _cfg.DefaultPptPath = _defaultPpt.Text.Trim();
        _cfg.PlayerMode = PlayerLocator.ModeName(mode);
        _cfg.PlayerPath = playerPath;
        _cfg.PlayerArgs = _args.Text.Trim();
        _cfg.AutoReplay = _autoReplay.Checked;
        _cfg.RelaunchDelaySeconds = (int)_delay.Value;
        _cfg.IdleMinimize = _idleMinimize.Checked;
        _cfg.IdleMinimizeSeconds = (int)_idleDelay.Value;
        _cfg.StartWithWindows = _startup.Checked;
        _cfg.DeviceCode = _deviceCode;
        _cfg.Save();
        StartupManager.Apply(_cfg.StartWithWindows);

        if (apply)
        {
            _service.ApplyConfig(_cfg);
            ShowMessage("设置已保存并生效", Color.DarkGreen);
        }
        return true;
    }

    private async Task TestConnectionAsync()
    {
        _testBtn.Enabled = false;
        ShowMessage("正在测试服务端连接…", Color.DarkOrange);
        try
        {
            using var client = new ServerClient(_server.Text.Trim());
            var ok = await client.TestConnectionAsync(CancellationToken.None);
            ShowMessage(ok ? "服务端连接正常" : "无法连接服务端，请检查地址与网络", ok ? Color.DarkGreen : Color.DarkRed);
        }
        catch (Exception ex)
        {
            ShowMessage("连接失败：" + ex.Message, Color.DarkRed);
        }
        finally
        {
            _testBtn.Enabled = true;
        }
    }

    private async Task RegisterAsync()
    {
        if (!SaveConfig(false)) return;
        _registerBtn.Enabled = false;
        ShowMessage("正在向服务端注册设备…", Color.DarkOrange);
        try
        {
            using var client = new ServerClient(_cfg.NormalizedServerUrl());
            var version = typeof(ConfigForm).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            var result = await client.RegisterAsync(_deviceCode, Environment.MachineName, ClientService.LocalMac(), version, CancellationToken.None);
            _cfg.DeviceId = result.DeviceId;
            _cfg.DeviceToken = result.Token;
            _cfg.DeviceName = result.Name;
            _cfg.Save();
            _service.ApplyConfig(_cfg);
            ShowMessage("注册成功：" + result.Name, Color.DarkGreen);
        }
        catch (Exception ex)
        {
            ShowMessage("注册失败：" + ex.Message, Color.DarkRed);
            Logger.Error("注册失败", ex);
        }
        finally
        {
            _registerBtn.Enabled = true;
        }
    }

    private void ReloadPlayback()
    {
        _service.Reload();
        ShowMessage("已请求重新播放", Color.DarkGreen);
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

    private void ShowAbout()
    {
        var version = typeof(ConfigForm).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        MessageBox.Show(this,
            $"PPT 客户端 {version}\r\n\r\n设备码：{_deviceCode}\r\n服务端：{_cfg.NormalizedServerUrl()}\r\n\r\n工控机显示终端 · 播放与连接配置",
            "关于 PPT 客户端", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void RefreshStatus()
    {
        var conn = string.IsNullOrWhiteSpace(_service.Connection) ? "连接中" : _service.Connection;
        _connStatus.Text = "连接：" + conn;
        _connStatus.ForeColor = conn switch
        {
            "在线" => Color.DarkGreen,
            "离线" or "已断开" => Color.DarkRed,
            _ => Color.DarkOrange,
        };

        if (_service.IsPlaying)
        {
            var file = _service.CurrentFile;
            _playStatus.Text = "播放：" + (string.IsNullOrWhiteSpace(file) ? "播放中" : Path.GetFileName(file));
            _playStatus.ForeColor = Color.DarkGreen;
        }
        else
        {
            _playStatus.Text = "播放：未播放";
            _playStatus.ForeColor = SystemColors.GrayText;
        }

        if ((DateTime.UtcNow - _messageAt).TotalSeconds > 8)
        {
            _message.Text = string.IsNullOrWhiteSpace(_service.Status) ? "就绪" : _service.Status;
            _message.ForeColor = SystemColors.ControlText;
        }
    }

    private void ShowMessage(string text, Color? color = null)
    {
        _message.Text = text;
        _message.ForeColor = color ?? SystemColors.ControlText;
        _messageAt = DateTime.UtcNow;
    }

    private void NoteActivity()
    {
        _lastActivityTick = Environment.TickCount64;
    }

    // 配置界面闲置一段时间后自动最小化，避免长时间遮挡播放画面。
    private void CheckIdle()
    {
        if (!_cfg.IdleMinimize || !Visible || WindowState != FormWindowState.Normal)
        {
            NoteActivity();
            return;
        }
        var seconds = Math.Clamp(_cfg.IdleMinimizeSeconds, 1, 3600);
        if (Environment.TickCount64 - _lastActivityTick < seconds * 1000L) return;
        Logger.Info($"配置界面 {seconds} 秒无操作，自动最小化");
        WindowState = FormWindowState.Minimized;
    }

    private sealed class InputActivityFilter : IMessageFilter
    {
        private readonly Action _onActivity;

        public InputActivityFilter(Action onActivity) => _onActivity = onActivity;

        public bool PreFilterMessage(ref Message m)
        {
            if (IsInputMessage(m.Msg)) _onActivity();
            return false;
        }

        // 键盘、客户区鼠标与非客户区（标题栏、边框）鼠标消息均视为界面操作。
        private static bool IsInputMessage(int msg) =>
            (msg >= 0x0100 && msg <= 0x0109) ||
            (msg >= 0x0200 && msg <= 0x020E) ||
            (msg >= 0x00A0 && msg <= 0x00AD);
    }

    private static GroupBox NewGroup(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(10, 6, 10, 8),
        Margin = new Padding(0, 0, 0, 8),
        BackColor = SystemColors.Control,
    };

    private static TableLayoutPanel NewGrid(int columns, int rows)
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = columns,
            RowCount = rows,
            BackColor = SystemColors.Control,
            Margin = new Padding(0),
        };
        for (var i = 0; i < rows; i++)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        return grid;
    }

    private static Button NewButton(string text) => new()
    {
        Text = text,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = new Padding(0, 0, 8, 0),
    };

    private static Label NewLabel(string text) => new()
    {
        Text = text,
        AutoSize = false,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Margin = new Padding(0, 0, 8, 0),
    };

    private enum BrowseKind { Player, Ppt }

    private Button BrowseButton(string title, string filter, TextBox target, BrowseKind kind)
    {
        var button = NewButton("浏览…");
        button.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            target.Text = dlg.FileName;
            if (kind == BrowseKind.Player)
            {
                var actual = PlayerLocator.KindOf(dlg.FileName);
                if (actual == PlayerKind.Wps) _modeWps.Checked = true;
                else if (actual == PlayerKind.PowerPoint) _modePpt.Checked = true;
                if (actual != PlayerKind.Unknown && string.IsNullOrWhiteSpace(_args.Text))
                {
                    _args.Text = DefaultArgs(actual);
                }
            }
        };
        return button;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
