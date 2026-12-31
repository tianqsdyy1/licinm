using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using licinm.Controls;
using licinm.Models;
using licinm.Services;
using LinkState = licinm.Models.LinkState;

namespace licinm;

public sealed class MainWindow : Form
{
    private static readonly Color RailTop = Color.FromArgb(17, 57, 63);
    private static readonly Color RailSurface = Color.FromArgb(13, 65, 67);
    private static readonly Color Paper = Color.FromArgb(249, 242, 232);
    private static readonly Color Ink = Color.FromArgb(23, 54, 56);
    private static readonly Color MutedInk = Color.FromArgb(96, 119, 118);
    private static readonly Color PlayingInk = Color.FromArgb(17, 110, 92);
    private static readonly Color WarmInk = Color.FromArgb(138, 99, 45);
    private static readonly Color WarningInk = Color.FromArgb(154, 72, 47);
    private static readonly Color DarkAction = Color.FromArgb(20, 89, 86);
    private static readonly Color WarmAction = Color.FromArgb(255, 208, 160);
    private static readonly Color UpdatePanel = Color.FromArgb(255, 253, 247);

    /// <summary>界面刷新所需的音频服务和用户偏好；窗口不拥有它们，由 App 统一释放。</summary>
    private readonly PlaybackService _service;
    private readonly AppSettings _settings;
    private readonly UpdateService _updater;
    private readonly DevicePicker _devicePicker = new();
    private readonly SoftButton _refreshButton = new();
    private readonly SoftButton _primaryButton = new();
    private readonly SoftButton _secondaryButton = new();
    private readonly SoftButton _logsButton = new();
    private readonly SoftButton _exitButton = new();
    private readonly SoftButton _uninstallButton = new();
    private readonly SoftButton _updateButton = new();
    private readonly SoftButton _minimizeButton = new();
    private readonly SoftButton _closeButton = new();
    /// <summary>侧栏的五个开关都是自绘 SoftToggle；要改文案、尺寸或配色，请看 Controls/SoftToggle.cs 和 ConfigureToggle。</summary>
    private readonly SoftToggle _autoRepairToggle = new();
    private readonly SoftToggle _autoTakeToggle = new();
    private readonly SoftToggle _startupToggle = new();
    private readonly SoftToggle _periodicUpdateToggle = new();
    private readonly SoftToggle _autoUpdateToggle = new();
    private readonly System.Windows.Forms.Timer _animTimer = new() { Interval = 55 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<string> _rosterIds = new();
    private Pen[] _barPens = Array.Empty<Pen>();
    private StageColors? _barState;
    private readonly string _version = "licinm  ·  v" + (typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");

    private readonly Font _fBrand = new("Microsoft YaHei UI", 33f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fBrandSub = new("Microsoft YaHei UI", 9.5f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fSlogan = new("Microsoft YaHei UI", 23f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fRailLabel = new("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fRailHint = new("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _fHeadline = new("Microsoft YaHei UI", 34f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fDetail = new("Microsoft YaHei UI", 15f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _fEyebrow = new("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fChip = new("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fBadge = new("Microsoft YaHei UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fStageCaption = new("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _fCardCaption = new("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _fLevel = new("Microsoft YaHei UI", 24f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fDb = new("Microsoft YaHei UI", 18f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _fUnit = new("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _fOutputCaption = new("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _fFooter = new("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _fUpdateText = new("Microsoft YaHei UI", 13.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _fTagline = new("Microsoft YaHei UI", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);

    private LinkStatus _status;
    private LinkState? _lastState;
    private bool? _lastEngaged;
    private bool _settingsReady;
    private bool _loadedOnce;
    private bool _rosterReady;
    private bool _refreshing;
    private bool _secondaryRunning;
    private bool _allowClose;
    private bool _closeNoticeShown;
    private bool _restrictedNoticeShown;
    private bool _suppressSelection;
    private string? _detailOverride;
    private UpdateStatus _updateStatus;

    private Color _chipBg;
    private Color _chipFg;
    private Color _chipDot;
    private string _chipText = "";
    private string _stageLabel = "";
    private string _stageCaption = "";
    private string _levelText = "";
    private Color _levelColor;
    private string _outputTitle = "";
    private string _outputCaption = "";
    private Color _outputIconBg;
    private Color _outputIconColor;
    private float _outputTitleSize = 19f;
    private Font _fOutputTitle;

    private float _flowPhase;
    private float _flowEnergy = 0.12f;
    private float _displayedPeak;
    private float _meterLevel;
    private double _lastAnimSeconds;

    // 布局约定：窗口是固定尺寸的工具面板，不再按工作区取舍大小、不提供拖拽缩放或最大化。
    // 所有坐标和字号均以 96 DPI 的逻辑像素书写，只有 P(...) 在交给 WinForms 前换算成物理像素；
    // GDI+ 的画笔仍用逻辑坐标，所以改设计稿时应同时检查 LayoutControls（控件位置）和 Paint*（自绘部分）。
    private const int DesignWidth = 1100;
    private const int DesignHeight = 780;
    private const int RailWidth = 300;

    public MainWindow(PlaybackService service, AppSettings settings, UpdateService updater)
    {
        _service = service;
        _settings = settings;
        _updater = updater;
        _updateStatus = updater.Current;
        _fOutputTitle = new Font("Microsoft YaHei UI", _outputTitleSize, FontStyle.Bold, GraphicsUnit.Pixel);
        _status = _service.Current;
        Text = "licinm";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        // 位置在第一次真正显示时按最终窗口大小计算；句柄在构造阶段已为托盘启动提前创建，不能依赖系统按默认大小居中。
        StartPosition = FormStartPosition.Manual;
        BackColor = Paper;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path)) Icon = Icon.ExtractAssociatedIcon(path);
        }
        catch { }
        BuildControls();
        _ = Handle;
        ClientSize = new Size(P(DesignWidth), P(DesignHeight));
        LayoutControls();

        _settingsReady = false;
        _autoRepairToggle.Checked = _settings.AutoRepairSilence;
        _autoTakeToggle.Checked = _settings.AutoTakeOverOnStartup;
        _periodicUpdateToggle.Checked = _settings.PeriodicUpdateCheck;
        _autoUpdateToggle.Checked = _settings.AutoUpdate;
        if (_settings.IsNewProfile)
        {
            _startupToggle.Checked = false;
            _settings.StartWithWindows = false;
            if (StartupRegistration.IsEnabled() && !StartupRegistration.TrySetEnabled(false, out var startupError))
                Log.Write("Fresh profile could not clear existing autostart: " + startupError);
        }
        else
        {
            bool startupRegistered = StartupRegistration.IsEnabled();
            _startupToggle.Checked = startupRegistered;
            _settings.StartWithWindows = startupRegistered;
        }
        _settingsReady = true;

        _service.DevicesChanged += OnDevicesChanged;
        _service.StatusChanged += OnStatusChanged;
        _updater.StatusChanged += OnUpdateStatusChanged;
        _animTimer.Tick += OnAnimationTick;
        _lastAnimSeconds = _clock.Elapsed.TotalSeconds;
        UpdateDeviceRoster();
        ApplyStatus(_status);
    }

    public event Action? HideToTrayRequested;
    public event Action? ExitRequested;
    public event Action? UninstallRequested;

    public void AllowClose() => _allowClose = true;

    private void BuildControls()
    {
        _devicePicker.Name = "DeviceCombo";
        _devicePicker.AccessibleName = "选择要接管的手机";
        _devicePicker.SelectedIndexChanged += OnDeviceSelectionChanged;

        ConfigureRailButton(_refreshButton, "RefreshGlyph", "", "refresh", "刷新设备列表", true);
        _refreshButton.Click += async (_, _) => await RefreshDevicesAsync(true);

        ConfigureActionButton(_primaryButton, "PrimaryButton", "接管手机音频", "play");
        _primaryButton.Font = new Font("Microsoft YaHei UI", 16.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        _primaryButton.BoldText = true;
        _primaryButton.Radius = 14;
        _primaryButton.Click += OnPrimaryClick;

        ConfigureActionButton(_secondaryButton, "SecondaryButton", "刷新设备", "refresh");
        _secondaryButton.Font = new Font("Microsoft YaHei UI", 15.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        _secondaryButton.BoldText = true;
        _secondaryButton.Radius = 14;
        _secondaryButton.FillColor = Color.FromArgb(255, 253, 247);
        _secondaryButton.HoverFillColor = Color.FromArgb(255, 255, 252);
        _secondaryButton.PressedFillColor = Color.FromArgb(241, 242, 232);
        _secondaryButton.OutlineColor = Color.FromArgb(220, 220, 204);
        _secondaryButton.TextColor = Ink;
        _secondaryButton.DisabledFillColor = Color.FromArgb(245, 240, 229);
        _secondaryButton.DisabledTextColor = Color.FromArgb(152, 165, 155);
        _secondaryButton.Click += OnSecondaryClick;

        ConfigureUpdateButton();

        ConfigureRailButton(_logsButton, "OpenLogsButton", "运行日志", "folder", "打开运行日志", false);
        _logsButton.Click += OnOpenLogsClick;
        ConfigureRailButton(_exitButton, "ExitButton", "退出 licinm", "exit", "退出 licinm", false);
        _exitButton.Click += (_, _) => ExitRequested?.Invoke();
        // 卸载入口放在主窗口侧栏；真正清理前由 LicinmContext.ConfirmUninstall 再向用户确认。
        ConfigureRailButton(_uninstallButton, "UninstallButton", "卸载 licinm…", "trash", "卸载 licinm", false);
        _uninstallButton.TextColor = WarmAction;
        _uninstallButton.Click += (_, _) => UninstallRequested?.Invoke();

        ConfigureWindowButton(_minimizeButton, "MinimizeButton", "最小化", "minimize");
        _minimizeButton.Click += (_, _) => WindowState = FormWindowState.Minimized;
        ConfigureWindowButton(_closeButton, "CloseButton", "关闭到托盘", "close");
        _closeButton.HoverFillColor = Color.FromArgb(247, 220, 210);
        _closeButton.PressedFillColor = Color.FromArgb(242, 199, 184);
        _closeButton.Click += (_, _) => Close();

        ConfigureToggle(_autoRepairToggle, "AutoRepairToggle", "自动修复无声", "卡住时唤醒音频通道");
        ConfigureToggle(_autoTakeToggle, "AutoTakeToggle", "接管上次的手机", "打开 licinm 时自动连接");
        ConfigureToggle(_startupToggle, "StartupToggle", "随电脑启动", "登录后安静驻留托盘");
        ConfigureToggle(_periodicUpdateToggle, "PeriodicUpdateToggle", "定期检查更新", "每 24 小时看一次发布页");
        ConfigureToggle(_autoUpdateToggle, "AutoUpdateToggle", "自动更新", "发现新版后自动下载安装");
        _autoRepairToggle.CheckedChanged += OnPreferenceChanged;
        _autoTakeToggle.CheckedChanged += OnPreferenceChanged;
        _startupToggle.CheckedChanged += OnPreferenceChanged;
        _periodicUpdateToggle.CheckedChanged += OnPreferenceChanged;
        _autoUpdateToggle.CheckedChanged += OnPreferenceChanged;

        // 这里是 WinForms 真实子控件清单。画在窗口上的按钮文字、声波、卡片和小图标不是子控件，
        // 它们由 OnPaint 体系直接绘制；重新设计时请把这两类位置一起改，否则可点击区会与外观错位。
        Controls.AddRange(new Control[] { _devicePicker, _refreshButton, _logsButton, _exitButton, _uninstallButton, _primaryButton, _secondaryButton, _updateButton, _minimizeButton, _closeButton, _autoRepairToggle, _autoTakeToggle, _startupToggle, _periodicUpdateToggle, _autoUpdateToggle });
    }

    private void ConfigureUpdateButton()
    {
        _updateButton.Name = "UpdateButton";
        _updateButton.AccessibleName = "检查或安装更新";
        _updateButton.Text = "检查更新";
        _updateButton.Icon = "refresh";
        _updateButton.IconSize = 15f;
        _updateButton.Radius = 11;
        _updateButton.FillColor = DarkAction;
        _updateButton.HoverFillColor = Color.FromArgb(27, 111, 106);
        _updateButton.PressedFillColor = Color.FromArgb(17, 77, 75);
        _updateButton.TextColor = Color.White;
        _updateButton.BackColor = UpdatePanel;
        _updateButton.DisabledFillColor = Color.FromArgb(184, 201, 192);
        _updateButton.DisabledTextColor = Color.FromArgb(244, 248, 242);
        _updateButton.Click += OnUpdateClick;
    }

    private static void ConfigureRailButton(SoftButton b, string name, string text, string icon, string accessible, bool square)
    {
        b.Name = name;
        b.Text = text;
        b.AccessibleName = accessible;
        b.Icon = icon;
        b.FillColor = RailSurface;
        b.HoverFillColor = Color.FromArgb(24, 82, 83);
        b.PressedFillColor = Color.FromArgb(9, 50, 54);
        b.TextColor = Color.FromArgb(224, 239, 234);
        b.DisabledTextColor = Color.FromArgb(104, 148, 144);
        b.DisabledFillColor = RailSurface;
        b.BackColor = RailSurface;
        b.Radius = square ? 12 : 8;
        b.IconSize = square ? 18f : 17f;
    }

    private static void ConfigureActionButton(SoftButton b, string name, string text, string icon)
    {
        b.Name = name;
        b.Text = text;
        b.Icon = icon;
        b.BackColor = Paper;
        b.FillColor = DarkAction;
        b.HoverFillColor = Color.FromArgb(27, 111, 106);
        b.PressedFillColor = Color.FromArgb(17, 77, 75);
        b.TextColor = Color.White;
        b.IconSize = 17f;
    }

    private static void ConfigureWindowButton(SoftButton b, string name, string accessible, string icon)
    {
        b.Name = name;
        b.AccessibleName = accessible;
        b.Text = "";
        b.Icon = icon;
        b.IconSize = 15f;
        b.FillColor = Paper;
        b.HoverFillColor = Color.FromArgb(237, 229, 216);
        b.PressedFillColor = Color.FromArgb(228, 219, 204);
        b.TextColor = Color.FromArgb(61, 86, 86);
        b.BackColor = Paper;
        b.Radius = 8;
        b.TabStop = false;
    }

    /// <summary>五个偏好开关的配色在这里统一设置；开关形状、胶囊位置和文字排版在 Controls/SoftToggle.cs。</summary>
    private void ConfigureToggle(SoftToggle t, string name, string title, string hint)
    {
        t.Name = name;
        t.AccessibleName = title;
        t.Title = title;
        t.Hint = hint;
        t.SurfaceColor = RailSurface;
        t.BackColor = RailSurface;
        t.ForeColor = Color.FromArgb(233, 244, 238);
    }

    private int P(float logical) => (int)Math.Round(logical * DeviceDpi / 96f);

    /// <summary>
    /// 唯一的 WinForms 控件布局。改窗口设计时先改 DesignWidth/DesignHeight，再改这里各控件矩形；
    /// 自绘内容在 PaintRail、PaintMain、PaintCards、PaintUpdatePanel 中按同一套逻辑坐标绘制。
    /// 固定窗口仍保留 DPI 换算，文字和点击区不会在高分屏上错位。
    /// </summary>
    private void LayoutControls()
    {
        if (_devicePicker == null || !IsHandleCreated) return;
        int w = ClientSize.Width;
        if (w <= 0) return;
        _devicePicker.Bounds = new Rectangle(P(28), P(228), P(200), P(42));
        _refreshButton.Bounds = new Rectangle(P(236), P(228), P(40), P(42));

        // 侧栏五个开关从 y=370 起，每行 44 高、步距 48；PaintRail 中的「偏好」标题也按这个起点画。
        int toggleTop = P(RailToggleTop);
        SoftToggle[] toggles = { _autoRepairToggle, _autoTakeToggle, _startupToggle, _periodicUpdateToggle, _autoUpdateToggle };
        for (int i = 0; i < toggles.Length; i++)
            toggles[i].Bounds = new Rectangle(P(20), toggleTop + P(RailToggleStride * i), P(260), P(RailToggleHeight));

        int railButtonY = P(DesignHeight - 83);
        _logsButton.Bounds = new Rectangle(P(24), railButtonY, P(125), P(38));
        _exitButton.Bounds = new Rectangle(P(151), railButtonY, P(125), P(38));
        _uninstallButton.Bounds = new Rectangle(P(24), P(RailUninstallTop), P(252), P(34));

        int winY = P(20), bw = P(38), bh = P(34);
        int winStart = w - P(40) - bw * 2;
        _minimizeButton.Bounds = new Rectangle(winStart, winY, bw, bh);
        _closeButton.Bounds = new Rectangle(winStart + bw, winY, bw, bh);

        int stageY = StageTop(null);
        int actionsY = P(stageY + StageHeightFor(CountDetailLines(null)) + 19);
        int mainX = P(338);
        _primaryButton.Bounds = new Rectangle(mainX, actionsY, P(200), P(46));
        _secondaryButton.Bounds = new Rectangle(mainX + P(218), actionsY, P(156), P(46));

        var updateRect = UpdatePanelRect(null);
        _updateButton.Bounds = new Rectangle(P(updateRect.Right - 142f), P(updateRect.Y + (updateRect.Height - 38f) / 2f), P(124), P(38));
    }

    // 以下是固定设计稿的共用坐标。改侧栏偏好区高度或卡片下方更新条时，让 LayoutControls 和绘制共用常量，避免漂移。
    private const float RailToggleTop = 370f;
    private const float RailToggleHeight = 44f;
    private const float RailToggleStride = 48f;
    private const float RailUninstallTop = 638f;
    private const float UpdatePanelHeight = 72f;

    private RectangleF UpdatePanelRect(Graphics? g)
    {
        float x = RailWidth + 38f;
        float width = DesignWidth - RailWidth - 76f;
        int stageY = StageTop(g);
        float y = stageY + StageHeightFor(CountDetailLines(g)) + 86 + 139 + 16;
        return new RectangleF(x, y, width, UpdatePanelHeight);
    }

    private int StageTop(Graphics? g) => 162 + (CountDetailLines(g) - 1) * 21;
    private int StageHeightFor(int lines) => lines >= 3 ? 176 : 200;

    private int CountDetailLines(Graphics? g)
    {
        string detail = _detailOverride ?? _status.Detail;
        if (string.IsNullOrEmpty(detail)) return 1;
        float w = _status != null ? (ClientSize.Width - P(376)) / (DeviceDpi / 96f) : 724f;
        if (w <= 0) return 1;
        if (g != null)
        {
            using var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.LineLimit };
            int chars, lines;
            g.MeasureString(detail, _fDetail, new SizeF(w, 200f), sf, out chars, out lines);
            return Math.Clamp(lines, 1, 3);
        }
        int approx = (int)Math.Ceiling(detail.Length * 15.2 / Math.Max(200, w - 6));
        return Math.Clamp(approx, 1, 3);
    }

    private void UpdateAnimationState()
    {
        bool active = Visible && WindowState != FormWindowState.Minimized && !_allowClose;
        if (active && !_animTimer.Enabled)
        {
            _lastAnimSeconds = _clock.Elapsed.TotalSeconds;
            _animTimer.Start();
        }
        else if (!active && _animTimer.Enabled) _animTimer.Stop();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateAnimationState();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        UpdateAnimationState();
        _ = EnsureInitializedAsync();
    }

    private bool _positionedForFirstShow;

    /// <summary>
    /// 第一次显示前按已经定稿的窗口物理尺寸居中；之后托盘唤回或最小化恢复保留用户拖动后的位置。
    /// </summary>
    private void CenterForFirstShow()
    {
        if (_positionedForFirstShow) return;
        _positionedForFirstShow = true;
        Rectangle area = Screen.FromHandle(Handle).WorkingArea;
        int x = area.Left + Math.Max(0, (area.Width - Width) / 2);
        int y = area.Top + Math.Max(0, (area.Height - Height) / 2);
        Location = new Point(x, y);
    }

    public void ShowMainWindow()
    {
        if (_allowClose) return;
        CenterForFirstShow();
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        UpdateAnimationState();
    }

    public async Task EnsureInitializedAsync()
    {
        if (_loadedOnce) return;
        _loadedOnce = true;
        try
        {
            await RefreshDevicesAsync(false);
            if (!_settings.AutoTakeOverOnStartup || string.IsNullOrWhiteSpace(_settings.LastDeviceId) || _service.Engaged) return;
            var remembered = _service.Devices.FirstOrDefault(d => string.Equals(d.Id, _settings.LastDeviceId, StringComparison.OrdinalIgnoreCase));
            if (remembered == null)
            {
                Log.Write("Auto takeover skipped: the remembered phone is not available.");
                if (!_service.Engaged)
                {
                    string name = string.IsNullOrWhiteSpace(_settings.LastDeviceName) ? "上次的手机" : $"「{_settings.LastDeviceName}」";
                    _detailOverride = $"上次接管的{name}暂时不在附近。请确认手机蓝牙已打开，或从左侧选一台在线设备。";
                    Invalidate();
                }
                return;
            }
            SelectDevice(remembered.Id);
            Log.Write($"Auto takeover starting for {remembered.Name}.");
            await BeginTakeOverAsync(remembered, false);
        }
        catch (Exception ex)
        {
            Log.Write("Startup initialization failed: " + ex);
        }
    }

    private void SelectDevice(string id)
    {
        int index = _rosterIds.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        _suppressSelection = true;
        _devicePicker.SelectedIndex = index;
        _suppressSelection = false;
        UpdateActions(_status);
    }

    public async Task<bool> BeginTakeOverAsync(DeviceItem device, bool userRequested = true)
    {
        if (device == null || string.IsNullOrWhiteSpace(device.Id)) return false;
        _settings.LastDeviceId = device.Id;
        _settings.LastDeviceName = device.Name;
        SettingsStore.Save(_settings);
        await _service.TakeOverAsync(device, userRequested);
        return true;
    }

    private async Task RefreshDevicesAsync(bool manual)
    {
        if (_refreshing) return;
        _refreshing = true;
        _refreshButton.Enabled = false;
        if (manual && !_service.Engaged)
        {
            _rosterReady = false;
            UpdateDeviceRoster();
        }
        try
        {
            await _service.RefreshDevicesAsync();
        }
        finally
        {
            _refreshing = false;
            _rosterReady = true;
            _refreshButton.Enabled = true;
            UpdateDeviceRoster();
            UpdateActions(_status);
        }
    }

    private void OnDevicesChanged()
    {
        if (IsDisposed) return;
        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(() => OnDevicesChanged());
            return;
        }
        if (_refreshing && _service.Devices.Count == 0 && !_rosterReady) return;
        UpdateDeviceRoster();
        UpdateActions(_status);
    }

    private void UpdateDeviceRoster()
    {
        var items = _service.Devices.ToList();
        string? previousId = !_suppressSelection && _devicePicker.SelectedIndex >= 0 && _devicePicker.SelectedIndex < _rosterIds.Count ? _rosterIds[_devicePicker.SelectedIndex] : null;
        string? desired = _service.Engaged ? _service.TargetId : previousId ?? _settings.LastDeviceId;
        _rosterIds.Clear();
        _rosterIds.AddRange(items.Select(d => d.Id));
        int index = -1;
        if (!string.IsNullOrEmpty(desired))
            index = _rosterIds.FindIndex(id => string.Equals(id, desired, StringComparison.OrdinalIgnoreCase));
        if (index < 0 && !_service.Engaged)
        {
            index = _rosterIds.FindIndex(id => string.Equals(id, _settings.LastDeviceId, StringComparison.OrdinalIgnoreCase));
            if (index < 0 && items.Count > 0) index = 0;
        }
        _suppressSelection = true;
        _devicePicker.SetItems(items.Select(d => d.Name), index);
        _suppressSelection = false;

        if (!_rosterReady && !_service.Engaged) _devicePicker.Placeholder = "正在寻找附近的手机…";
        else if (_service.Engaged && index < 0 && !string.IsNullOrWhiteSpace(_service.TargetName)) _devicePicker.Placeholder = $"{_service.TargetName} · 暂时离线";
        else if (items.Count == 0) _devicePicker.Placeholder = _service.Engaged ? "手机暂时不在身边" : "未发现可接管的蓝牙手机";
        else if (index < 0) _devicePicker.Placeholder = "选择一台手机";
        _devicePicker.Enabled = items.Count > 0 && !_service.Engaged;
        _devicePicker.Invalidate();
    }

    private void OnDeviceSelectionChanged(object? sender, EventArgs e)
    {
        if (_suppressSelection || !_rosterReady) return;
        UpdateActions(_status);
        _devicePicker.Invalidate();
    }

    private void OnPreferenceChanged(object? sender, EventArgs e)
    {
        if (!_settingsReady) return;
        try
        {
            if (ReferenceEquals(sender, _autoRepairToggle))
            {
                _settings.AutoRepairSilence = _autoRepairToggle.Checked;
                _service.AutoRepairSilence = _settings.AutoRepairSilence;
            }
            else if (ReferenceEquals(sender, _autoTakeToggle))
            {
                _settings.AutoTakeOverOnStartup = _autoTakeToggle.Checked;
            }
            else if (ReferenceEquals(sender, _startupToggle))
            {
                bool wanted = _startupToggle.Checked;
                if (!StartupRegistration.TrySetEnabled(wanted, out string startupError))
                {
                    _settingsReady = false;
                    _settings.StartWithWindows = StartupRegistration.IsEnabled();
                    _startupToggle.Checked = _settings.StartWithWindows;
                    _settingsReady = true;
                    MessageBox.Show(this, "Windows 没有接受开机启动设置。\n\n" + startupError, "licinm", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else _settings.StartWithWindows = wanted;
            }
            else if (ReferenceEquals(sender, _periodicUpdateToggle))
            {
                _settings.PeriodicUpdateCheck = _periodicUpdateToggle.Checked;
                _updater.Configure();
            }
            else if (ReferenceEquals(sender, _autoUpdateToggle))
            {
                _settings.AutoUpdate = _autoUpdateToggle.Checked;
                _updater.Configure();
            }
            SettingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            Log.Write("Preference change failed: " + ex);
        }
    }

    private async void OnUpdateClick(object? sender, EventArgs e)
    {
        if (_updateStatus.Phase is UpdatePhase.Checking or UpdatePhase.Downloading or UpdatePhase.ReadyToRestart) return;
        try
        {
            if (_updater.CanDownloadPending)
            {
                Log.Write("User requested downloading the available update.");
                await _updater.DownloadAndApplyAsync();
            }
            else
            {
                Log.Write("User requested an update check from the window.");
                await _updater.CheckNowAsync(true);
            }
        }
        catch (Exception ex)
        {
            Log.Write("Manual update action failed: " + ex);
        }
    }

    private void OnUpdateStatusChanged(UpdateStatus status)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => ApplyUpdateStatus(status)); }
            catch (InvalidOperationException) { }
            return;
        }
        ApplyUpdateStatus(status);
    }

    private void ApplyUpdateStatus(UpdateStatus status)
    {
        if (IsDisposed) return;
        _updateStatus = status;
        UpdateUpdateButton();
        var r = UpdatePanelRect(null);
        Invalidate(new Rectangle(P(r.X), P(r.Y), P(r.Width), P(r.Height)));
    }

    /// <summary>
    /// 更新按钮的四个外观：文字、图标、可用状态、配色。状态机在 Services/UpdateService.cs，
    /// 这里只把状态翻译成界面，不自己发起计时或改写下载逻辑。
    /// </summary>
    private void UpdateUpdateButton()
    {
        string text;
        string icon;
        bool enabled = true;
        switch (_updateStatus.Phase)
        {
            case UpdatePhase.Checking:
                text = "正在检查…"; icon = "refresh"; enabled = false; break;
            case UpdatePhase.Available:
                if (_settings.AutoUpdate) { text = "准备更新…"; icon = "download"; enabled = false; }
                else { text = "下载并更新"; icon = "download"; }
                break;
            case UpdatePhase.Downloading:
                text = "正在下载…"; icon = "download"; enabled = false; break;
            case UpdatePhase.ReadyToRestart:
                text = "正在更新…"; icon = "download"; enabled = false; break;
            case UpdatePhase.Failed when _updater.CanDownloadPending:
                text = "重试更新"; icon = "download"; break;
            case UpdatePhase.Failed:
                text = "重新检查"; icon = "refresh"; break;
            default:
                text = "检查更新"; icon = "refresh"; break;
        }
        _updateButton.Text = text;
        _updateButton.AccessibleName = text;
        _updateButton.Icon = icon;
        _updateButton.Enabled = enabled;
        _updateButton.Invalidate();
    }

    private void OnOpenLogsClick(object? sender, EventArgs e)
    {
        try { Log.OpenFolder(); }
        catch (Exception ex)
        {
            Log.Write("Could not open log folder: " + ex.Message);
            MessageBox.Show(this, "没有成功打开日志文件夹。\n" + Log.FilePath, "licinm", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_allowClose)
        {
            base.OnFormClosing(e);
            return;
        }
        e.Cancel = true;
        base.OnFormClosing(e);
        if (RuntimePermissions.IsLowIntegrity)
        {
            if (!_restrictedNoticeShown)
            {
                _restrictedNoticeShown = true;
                MessageBox.Show(this, "licinm 正在受限权限下运行，Windows 不允许它添加托盘图标。\n\n这次关闭只会把窗口最小化到任务栏。请退出后，把新版发布包完整解压到一个普通文件夹，再运行 licinm.exe。", "licinm", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            WindowState = FormWindowState.Minimized;
            return;
        }
        if (!_settings.CloseToTray)
        {
            ExitRequested?.Invoke();
            return;
        }
        Hide();
        if (!_closeNoticeShown)
        {
            _closeNoticeShown = true;
            HideToTrayRequested?.Invoke();
        }
    }

    private async void OnPrimaryClick(object? sender, EventArgs e)
    {
        if (_service.Engaged)
        {
            Log.Write("User returned audio to the phone from the main button.");
            _service.Release("用户点击交还手机声音");
            return;
        }
        var device = SelectedDevice();
        if (device == null)
        {
            Log.Write("Takeover clicked with no device selected.");
            return;
        }
        await BeginTakeOverAsync(device);
    }

    private DeviceItem? SelectedDevice()
    {
        int index = _devicePicker.SelectedIndex;
        if (index < 0 || index >= _rosterIds.Count) return null;
        return _service.Devices.FirstOrDefault(d => string.Equals(d.Id, _rosterIds[index], StringComparison.OrdinalIgnoreCase));
    }

    private async void OnSecondaryClick(object? sender, EventArgs e)
    {
        if (_secondaryRunning) return;
        if (!_service.Engaged)
        {
            await RefreshDevicesAsync(true);
            return;
        }
        _secondaryRunning = true;
        UpdateActions(_status);
        try
        {
            switch (_status.State)
            {
                case LinkState.Playing:
                    Log.Write("User requested silence repair.");
                    await _service.RepairSilenceAsync();
                    break;
                case LinkState.NeedsAttention when !_status.LoopbackMuted:
                    Log.Write("User requested a reconnect after the output stayed silent.");
                    await _service.ReconnectNowAsync("用户点击重新连接以恢复实际输出");
                    break;
                case LinkState.Reconnecting:
                    Log.Write("User requested immediate reconnect.");
                    await _service.ReconnectNowAsync("用户点击立即重试");
                    break;
                case LinkState.WaitingForSound:
                case LinkState.NeedsAttention:
                    Log.Write("User requested a fresh reconnect.");
                    await _service.ReconnectNowAsync("用户点击重新连接");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Write("Secondary action failed: " + ex);
        }
        finally
        {
            _secondaryRunning = false;
            UpdateActions(_status);
        }
    }

    private void OnStatusChanged(LinkStatus status)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => ApplyStatus(status));
            return;
        }
        ApplyStatus(status);
    }

    private void ApplyStatus(LinkStatus s)
    {
        _status = s;
        _detailOverride = null;
        SetChip(s);
        _stageLabel = s.State switch
        {
            LinkState.Released => "预备 · 声音的渡口",
            LinkState.Connecting => "搭桥中 · 正在接通",
            LinkState.WaitingForSound => "静候 · 等一段声音",
            LinkState.Playing => "流动中 · 声音正在抵达",
            LinkState.Repairing => "轻推一下 · 正在唤醒",
            LinkState.Reconnecting => "等一等 · 正在找回手机",
            LinkState.NeedsAttention when s.LoopbackMuted => "留意 · 电脑端这一路被静音",
            LinkState.NeedsAttention => "留意 · 还没听见声音",
            LinkState.Cooldown => "静候 · 等你回到电脑前",
            _ => "歇一会儿 · 已交还手机"
        };
        _stageCaption = s.State == LinkState.Playing ? "licinm · 实时声流" : "licinm · 声音的渡口";
        switch (s.State)
        {
            case LinkState.Released: _levelText = "还没有开始接管"; _levelColor = Ink; break;
            case LinkState.Connecting: _levelText = "正在等待接管"; _levelColor = Ink; break;
            case LinkState.WaitingForSound: _levelText = "暂时没有声音"; _levelColor = Ink; break;
            case LinkState.Playing: _levelText = "有声音正在到达"; _levelColor = PlayingInk; break;
            case LinkState.Repairing: _levelText = "正在重新听取"; _levelColor = WarmInk; break;
            case LinkState.Reconnecting: _levelText = "连接中断，等你回来"; _levelColor = MutedInk; break;
            case LinkState.NeedsAttention when s.LoopbackMuted: _levelText = "电脑端这一路被静音"; _levelColor = WarningInk; break;
            case LinkState.NeedsAttention: _levelText = "还没有收到声音"; _levelColor = WarningInk; break;
            case LinkState.Cooldown: _levelText = "先不重试，等你回来"; _levelColor = MutedInk; break;
            default: _levelText = _service.ManualHandbackLocked ? "已交还 · 暂停自动接管" : "已交还手机"; _levelColor = MutedInk; break;
        }
        UpdateOutputCard(s);
        bool engagementChanged = _lastEngaged != s.Engaged;
        if (engagementChanged)
        {
            _lastEngaged = s.Engaged;
            if (_rosterReady || s.Engaged) UpdateDeviceRoster();
        }
        _lastState = s.State;
        UpdateActions(s);
        LayoutControls();
        if (IsHandleCreated) Invalidate();
    }

    private void SetChip(LinkStatus s)
    {
        (_chipBg, _chipFg, _chipDot, _chipText) = s.State switch
        {
            LinkState.Released => (Color.FromArgb(228, 239, 234), Color.FromArgb(56, 101, 100), Color.FromArgb(44, 145, 134), "待命中"),
            LinkState.Connecting => (Color.FromArgb(252, 235, 207), Color.FromArgb(133, 88, 29), Color.FromArgb(226, 154, 56), "正在接管"),
            LinkState.WaitingForSound => (Color.FromArgb(221, 236, 241), Color.FromArgb(37, 95, 115), Color.FromArgb(59, 154, 181), "已接通 · 等声音"),
            LinkState.Playing => (Color.FromArgb(217, 241, 227), Color.FromArgb(20, 94, 74), Color.FromArgb(28, 169, 120), "正在播放"),
            LinkState.Repairing => (Color.FromArgb(255, 240, 207), Color.FromArgb(133, 88, 23), Color.FromArgb(240, 160, 32), "正在修复"),
            LinkState.Reconnecting => (Color.FromArgb(253, 240, 216), Color.FromArgb(139, 91, 31), Color.FromArgb(224, 148, 66), "正在重连"),
            LinkState.NeedsAttention => (Color.FromArgb(251, 226, 213), Color.FromArgb(154, 72, 47), Color.FromArgb(228, 111, 74), "需要看一眼"),
            LinkState.Cooldown => (Color.FromArgb(232, 236, 234), Color.FromArgb(83, 99, 106), Color.FromArgb(135, 154, 152), "守候中 · 等你回来"),
            _ => (Color.FromArgb(232, 236, 234), Color.FromArgb(83, 99, 106), Color.FromArgb(135, 154, 152), "待命中")
        };
    }

    private void UpdateOutputCard(LinkStatus s)
    {
        bool warning = false, neutral = false;
        switch (s.State)
        {
            case LinkState.Released when _service.ManualHandbackLocked:
                _outputTitle = "已暂停自动接管"; _outputCaption = "再次点「接管手机音频」\n或重启 licinm 后恢复。"; neutral = true; break;
            case LinkState.Released:
                _outputTitle = "等待接通"; _outputCaption = "接通后，声音会跟随\n电脑当前的默认扬声器。"; break;
            case LinkState.Connecting:
                _outputTitle = "正在准备输出…"; _outputCaption = "接通后会自动跟随\n电脑当前的默认播放设备。"; break;
            case LinkState.Playing:
                _outputTitle = string.IsNullOrWhiteSpace(s.OutputName) ? "正在送往电脑" : s.OutputName!;
                _outputCaption = string.IsNullOrWhiteSpace(s.OutputName) ? "声音已经到达，\n正在确认去向。" : "声音正在由这台设备播放。"; break;
            case LinkState.Repairing:
                _outputTitle = string.IsNullOrWhiteSpace(s.OutputName) ? "正在唤醒音频通道" : s.OutputName!;
                _outputCaption = "只轻推这一路音频，\n不改系统音量，也不换设备。"; break;
            case LinkState.NeedsAttention when s.LoopbackMuted:
                _outputTitle = string.IsNullOrWhiteSpace(s.OutputName) ? "电脑当前的输出设备" : s.OutputName!;
                _outputCaption = "这一路被系统静音了。\n取消静音即可恢复；\nlicinm 不会替你取消。"; warning = true; break;
            case LinkState.NeedsAttention:
                _outputTitle = string.IsNullOrWhiteSpace(s.OutputName) ? "电脑当前的输出设备" : s.OutputName!;
                _outputCaption = "实际输出是静音。\n请确认手机正在播放，\n并将声音切回蓝牙。"; warning = true; break;
            case LinkState.WaitingForSound:
                _outputTitle = string.IsNullOrWhiteSpace(s.OutputName) ? "等待声音" : s.OutputName!;
                _outputCaption = string.IsNullOrWhiteSpace(s.OutputName) ? "通道已经打开，\n声音一到达，就有去处。" : "通道已经打开，\n声音到达后将从这台设备播放。"; break;
            case LinkState.Reconnecting:
                _outputTitle = "等待手机回来"; _outputCaption = "连接恢复后，会继续送往\n电脑当前的输出设备。"; neutral = true; break;
            case LinkState.Cooldown:
                _outputTitle = "暂时没有接通"; _outputCaption = "手机先留在身边。\n你回来使用电脑时，\nlicinm 会自动再试着接上。"; neutral = true; break;
            default:
                _outputTitle = "已交还手机"; _outputCaption = "手机声音留在手机上，\n直到你再次接管。"; neutral = true; break;
        }
        if (warning)
        {
            _outputIconBg = Color.FromArgb(251, 227, 212); _outputIconColor = Color.FromArgb(179, 102, 67);
        }
        else if (neutral)
        {
            _outputIconBg = Color.FromArgb(233, 234, 224); _outputIconColor = Color.FromArgb(107, 130, 123);
        }
        else
        {
            _outputIconBg = Color.FromArgb(225, 239, 230); _outputIconColor = Color.FromArgb(26, 116, 109);
        }
        const float preferred = 19f;
        _outputTitleSize = preferred;
        float available = 294f - 79f - 16f;
        while (_outputTitleSize > 14f)
        {
            using var probe = new Font("Microsoft YaHei UI", _outputTitleSize, FontStyle.Bold, GraphicsUnit.Pixel);
            var measured = TextRenderer.MeasureText(_outputTitle, probe, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (measured.Width <= available) break;
            _outputTitleSize -= 0.5f;
        }
        _fOutputTitle.Dispose();
        _fOutputTitle = new Font("Microsoft YaHei UI", _outputTitleSize, FontStyle.Bold, GraphicsUnit.Pixel);
    }

    private void UpdateActions(LinkStatus s)
    {
        bool engaged = s.Engaged;
        _primaryButton.Text = engaged ? "交还手机声音" : "接管手机音频";
        _primaryButton.Icon = engaged ? "stop" : "play";
        _primaryButton.FillColor = engaged ? WarmAction : DarkAction;
        _primaryButton.HoverFillColor = engaged ? Color.FromArgb(255, 219, 177) : Color.FromArgb(27, 111, 106);
        _primaryButton.PressedFillColor = engaged ? Color.FromArgb(247, 190, 140) : Color.FromArgb(17, 77, 75);
        _primaryButton.TextColor = engaged ? Ink : Color.White;
        _primaryButton.DisabledFillColor = engaged ? Color.FromArgb(246, 208, 168) : Color.FromArgb(165, 192, 183);
        _primaryButton.DisabledTextColor = engaged ? Ink : Color.FromArgb(244, 248, 242);
        _primaryButton.Enabled = engaged || (!_refreshing && SelectedDevice() != null);
        _primaryButton.Invalidate();

        string label;
        string icon;
        bool enabled;
        if (!engaged)
        {
            label = _refreshing ? "正在寻找…" : "刷新设备";
            icon = "refresh";
            enabled = !_refreshing;
        }
        else
        {
            switch (s.State)
            {
                case LinkState.Playing: label = "修复无声"; icon = "sparkle"; enabled = true; break;
                case LinkState.Reconnecting: label = "立即重试"; icon = "refresh"; enabled = true; break;
                case LinkState.WaitingForSound: label = "重新连接"; icon = "refresh"; enabled = true; break;
                case LinkState.NeedsAttention: label = "重新连接"; icon = "refresh"; enabled = true; break;
                case LinkState.Repairing: label = "正在修复…"; icon = "sparkle"; enabled = false; break;
                default: label = "正在接通…"; icon = "refresh"; enabled = false; break;
            }
        }
        _secondaryButton.Text = label;
        _secondaryButton.Icon = icon;
        _secondaryButton.Enabled = enabled && !_secondaryRunning;
        _secondaryButton.Invalidate();
        UpdateUpdateButton();
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - _lastAnimSeconds, 0.0, 0.12);
        _lastAnimSeconds = now;
        float targetEnergy;
        float speed;
        switch (_status.State)
        {
            case LinkState.Playing: targetEnergy = 1.0f; speed = 3.6f; break;
            case LinkState.Repairing: targetEnergy = 0.60f; speed = 6.2f; break;
            case LinkState.Connecting: targetEnergy = 0.38f; speed = 5.4f; break;
            case LinkState.Reconnecting: targetEnergy = 0.34f; speed = 4.4f; break;
            case LinkState.NeedsAttention: targetEnergy = _status.LoopbackMuted ? 0.19f : 0.26f; speed = 1.7f; break;
            case LinkState.WaitingForSound: targetEnergy = 0.21f; speed = 1.35f; break;
            case LinkState.Cooldown: targetEnergy = 0.15f; speed = 0.85f; break;
            default: targetEnergy = 0.12f; speed = 0.75f; break;
        }
        _flowPhase += dt * speed;
        _flowEnergy += (targetEnergy - _flowEnergy) * Math.Min(1f, dt * 5.5f);
        float targetPeak = _status.State == LinkState.Playing && _status.Peak > 0 ? _status.Peak : 0f;
        _displayedPeak += (targetPeak - _displayedPeak) * Math.Min(1f, dt * 14f);
        if (_displayedPeak < 0.000001f) _displayedPeak = 0f;
        float targetLevel = LevelFromPeak(_displayedPeak);
        _meterLevel += (targetLevel - _meterLevel) * Math.Min(1f, dt * 10f);
        if (!Visible) return;
        int x = P(338), y = P(StageTop(null)), w = ClientSize.Width - P(376), h = P(StageHeightFor(CountDetailLines(null)));
        Invalidate(new Rectangle(x, y, w, h));
    }

    private static float LevelFromPeak(float peak)
    {
        if (peak <= 0.000001f) return 0f;
        double db = 20 * Math.Log10(peak);
        return (float)Math.Clamp((db + 60.0) / 60.0, 0.0, 1.0);
    }

    private static string FormatDb(float peak)
    {
        if (peak <= 0.000001f) return "—";
        double db = 20 * Math.Log10(peak);
        if (db < -60) return "—";
        return db.ToString("0.0", CultureInfo.InvariantCulture);
    }

    private bool _shapingCorners;

    private void RefreshWindowCorners()
    {
        if (_shapingCorners || !IsHandleCreated) return;
        _shapingCorners = true;
        try { WindowCorners.Apply(Handle, ClientSize.Width, ClientSize.Height, P(12)); }
        finally { _shapingCorners = false; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RefreshWindowCorners();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RefreshWindowCorners();
    }

    /// <summary>
    /// 自绘无边框窗体不再由系统提供标题栏拖动。把绘制区域的点击命中交给系统的标题栏行为；
    /// 按钮、开关和设备选择器等真实子控件仍各自处理点击，不会被这里抢走。
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x0084;
        const int HTCLIENT = 1;
        const int HTCAPTION = 2;
        base.WndProc(ref m);
        if (m.Msg == WM_NCHITTEST && m.Result == (IntPtr)HTCLIENT)
            m.Result = (IntPtr)HTCAPTION;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = DeviceDpi / 96f;
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var stagePhysical = new Rectangle(P(338), P(StageTop(null)), ClientSize.Width - P(376), P(StageHeightFor(CountDetailLines(null))));
        if (Visible && e.ClipRectangle.Width > 0 && e.ClipRectangle.Height > 0 && stagePhysical.Contains(e.ClipRectangle))
        {
            g.ScaleTransform(s, s);
            float pw = ClientSize.Width / s;
            int ln = CountDetailLines(g);
            var sr = new RectangleF(338f, StageTop(g), pw - 338f - 38f, StageHeightFor(ln));
            using (var paper = new SolidBrush(Paper)) g.FillRectangle(paper, sr.X - 2f, sr.Y - 2f, sr.Width + 4f, sr.Height + 4f);
            PaintStage(g, sr, ln, StageHeightFor(ln));
            return;
        }
        g.ScaleTransform(s, s);
        float w = ClientSize.Width / s, h = ClientSize.Height / s;
        const float railW = 300f;
        PaintRail(g, w, h, railW);
        PaintMain(g, w, h, railW);
    }

    private void PaintRail(Graphics g, float w, float h, float railW)
    {
        var rail = new RectangleF(0, 0, railW, h);
        using (var rb = new LinearGradientBrush(new RectangleF(0, -1, railW + 2, h + 2), RailTop, RailSurface, 90f)) g.FillRectangle(rb, rail);
        using (var glow = new SolidBrush(Color.FromArgb(12, 119, 192, 174))) g.FillEllipse(glow, railW - 132f, -122f, 228f, 228f);
        using (var ring = new Pen(Color.FromArgb(18, 119, 186, 171), 1.2f))
        {
            g.DrawEllipse(ring, railW - 71f, h - 138f, 204f, 204f);
            g.DrawEllipse(ring, railW - 144f, h - 183f, 294f, 294f);
            g.DrawEllipse(ring, railW - 207f, h - 219f, 364f, 364f);
        }

        var brand = new RectangleF(28f, 29f, 64f, 64f);
        using (var bp = UiPaint.Round(brand, 19f))
        using (var bb = new LinearGradientBrush(new RectangleF(26f, 27f, 68f, 68f), Color.FromArgb(255, 207, 137), Color.FromArgb(244, 128, 101), 48f)) g.FillPath(bb, bp);
        using (var bar = new SolidBrush(Color.FromArgb(19, 60, 62)))
        {
            float[] heights = { .32f, .58f, .43f };
            float[] centers = { .31f, .50f, .69f };
            for (int i = 0; i < 3; i++)
            {
                float bh = 64f * heights[i], bw = 64f * .105f, bx = 28f + 64f * centers[i] - bw / 2f, by = 29f + 32f - bh / 2f;
                using var p = UiPaint.Round(new RectangleF(bx, by, bw, bh), bw / 2f);
                g.FillPath(bar, p);
            }
        }
        DrawText(g, "licinm", _fBrand, Color.FromArgb(246, 250, 243), 118f, 33f);
        DrawSpaced(g, "LICINM", _fBrandSub, Color.FromArgb(166, 198, 190), 121f, 79f, 1.8f);
        DrawText(g, "把手机的声音，", _fSlogan, Color.FromArgb(246, 249, 242), 29f, 110f);
        DrawText(g, "稳稳接到电脑上。", _fSlogan, Color.FromArgb(246, 249, 242), 29f, 146f);
        DrawText(g, "接管哪一台", _fRailLabel, Color.FromArgb(184, 211, 202), 28f, 195f);
        DrawText(g, "在手机上播放音乐或视频，licinm 会让电脑", _fRailHint, Color.FromArgb(174, 202, 194), 28f, 285f);
        DrawText(g, "成为它的扬声器。不需要时，随时交还。", _fRailHint, Color.FromArgb(174, 202, 194), 28f, 306f);
        int toggleTop = (int)RailToggleTop;
        DrawText(g, "偏好", _fRailLabel, Color.FromArgb(184, 211, 202), 28f, toggleTop - 30f);
        using (var sep = new Pen(Color.FromArgb(33, 168, 203, 190), 1f)) g.DrawLine(sep, 28f, h - 92f, 272f, h - 92f);
        DrawText(g, _version, _fTagline, Color.FromArgb(143, 188, 180), 28f, h - 30f);
    }

    private void PaintMain(Graphics g, float w, float h, float railW)
    {
        float x = railW + 38f;
        float mainW = w - railW - 76f;
        float winStart = w - 40f - 38f * 2f;

        using (var dot = new SolidBrush(Color.FromArgb(242, 151, 95))) g.FillEllipse(dot, x + 1f, 36.5f, 6f, 6f);
        DrawText(g, "此刻的声音", _fEyebrow, Color.FromArgb(65, 104, 100), x + 13f, 30f);

        var chipFont = _fChip;
        var chipSize = g.MeasureString(_chipText, chipFont, 1000, StringFormat.GenericTypographic);
        float chipW = (float)Math.Ceiling(chipSize.Width) + 36f;
        float chipX = winStart - 14f - chipW;
        var chipRect = new RectangleF(chipX, 30f, chipW, 28f);
        using (var cp = UiPaint.Round(chipRect, 14f))
        using (var cb = new SolidBrush(_chipBg)) g.FillPath(cb, cp);
        using (var db = new SolidBrush(_chipDot)) g.FillEllipse(db, chipX + 13f, 40.5f, 6.5f, 6.5f);
        DrawTextCentered(g, _chipText, chipFont, _chipFg, new RectangleF(chipX + 24f, 30f, chipW - 30f, 28f), StringAlignment.Near);

        DrawText(g, _status.Headline, _fHeadline, Ink, x, 68f);
        string detail = _detailOverride ?? _status.Detail;
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.None })
        using (var db = new SolidBrush(Color.FromArgb(79, 111, 108)))
            g.DrawString(detail ?? "", _fDetail, db, new RectangleF(x + 1f, 120f, mainW - 3f, 64f), sf);

        int lines = CountDetailLines(g);
        int stageY = StageTop(g);
        int stageH = StageHeightFor(lines);
        var stage = new RectangleF(x, stageY, mainW, stageH);
        PaintStage(g, stage, lines, stageH);

        int cardsY = stageY + stageH + 86;
        PaintCards(g, x, cardsY, mainW, h);
        PaintUpdatePanel(g, UpdatePanelRect(g));
    }

    /// <summary>
    /// 卡片下方的更新状态条。左边两行是说明文字，右边真正的操作入口是 UpdateButton；
    /// 这里只负责底板、标题和状态文字，不能把按钮的点击区误画成另一个按钮。
    /// </summary>
    private void PaintUpdatePanel(Graphics g, RectangleF rect)
    {
        using var path = UiPaint.Round(rect, 18f);
        using (var fill = new SolidBrush(UpdatePanel)) g.FillPath(fill, path);
        using (var border = new Pen(Color.FromArgb(244, 237, 222), 1f)) g.DrawPath(border, path);
        DrawText(g, "软件更新", _fCardCaption, Color.FromArgb(96, 124, 118), rect.X + 22f, rect.Y + 11f);
        Color color = _updateStatus.Phase switch
        {
            UpdatePhase.Failed => WarningInk,
            UpdatePhase.Available or UpdatePhase.ReadyToRestart or UpdatePhase.UpToDate => PlayingInk,
            UpdatePhase.Checking or UpdatePhase.Downloading => DarkAction,
            _ => Ink
        };
        using var text = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.None };
        g.DrawString(_updateStatus.Message, _fUpdateText, text, new RectangleF(rect.X + 22f, rect.Y + 32f, rect.Width - 180f, 36f), format);
    }

    private readonly record struct StageColors(Color Bg1, Color Bg2, Color Bar1, Color Bar2, Color Bar3);

    private static StageColors StageFor(LinkState state) => state switch
    {
        LinkState.Released => new(Color.FromArgb(0xDE, 0xEE, 0xE7), Color.FromArgb(0xF7, 0xE7, 0xD4), Color.FromArgb(0x2D, 0x7C, 0x78), Color.FromArgb(0x40, 0xA8, 0x98), Color.FromArgb(0xEC, 0xA1, 0x6B)),
        LinkState.Connecting => new(Color.FromArgb(0xD4, 0xEE, 0xE5), Color.FromArgb(0xFB, 0xE5, 0xCB), Color.FromArgb(0x16, 0x7F, 0x78), Color.FromArgb(0x27, 0xAF, 0x9D), Color.FromArgb(0xF2, 0xAB, 0x6C)),
        LinkState.WaitingForSound => new(Color.FromArgb(0xD4, 0xEB, 0xE5), Color.FromArgb(0xF7, 0xE9, 0xD5), Color.FromArgb(0x18, 0x83, 0x7D), Color.FromArgb(0x3D, 0xB6, 0xA4), Color.FromArgb(0xF2, 0xAA, 0x70)),
        LinkState.Playing => new(Color.FromArgb(0xC8, 0xED, 0xE0), Color.FromArgb(0xFF, 0xDF, 0xBB), Color.FromArgb(0x08, 0x62, 0x64), Color.FromArgb(0x12, 0x9A, 0x8C), Color.FromArgb(0xEC, 0x8C, 0x50)),
        LinkState.Repairing => new(Color.FromArgb(0xFB, 0xE8, 0xCF), Color.FromArgb(0xFA, 0xDD, 0xCE), Color.FromArgb(0x8C, 0x63, 0x35), Color.FromArgb(0xDC, 0x97, 0x50), Color.FromArgb(0xF0, 0x81, 0x6C)),
        LinkState.Reconnecting => new(Color.FromArgb(0xE0, 0xEB, 0xE5), Color.FromArgb(0xF5, 0xE5, 0xD3), Color.FromArgb(0x4F, 0x80, 0x7D), Color.FromArgb(0x82, 0xAF, 0xA6), Color.FromArgb(0xDF, 0xAD, 0x82)),
        LinkState.NeedsAttention => new(Color.FromArgb(0xFC, 0xE4, 0xD4), Color.FromArgb(0xF8, 0xD9, 0xD1), Color.FromArgb(0x99, 0x54, 0x38), Color.FromArgb(0xD4, 0x7A, 0x57), Color.FromArgb(0xB4, 0x5A, 0x70)),
        _ => new(Color.FromArgb(0xE3, 0xE9, 0xE7), Color.FromArgb(0xEF, 0xE8, 0xDB), Color.FromArgb(0x52, 0x7B, 0x76), Color.FromArgb(0x79, 0xA6, 0x9C), Color.FromArgb(0xCF, 0x9F, 0x7C))
    };

    private void PaintStage(Graphics g, RectangleF rect, int lines, int stageH)
    {
        var sc = StageFor(_status.State);
        using var path = UiPaint.Round(rect, 24f);
        using (var bg = new LinearGradientBrush(new RectangleF(rect.X - 1f, rect.Y - 1f, rect.Width + 2f, rect.Height + 2f), sc.Bg1, sc.Bg2, 9f))
            g.FillPath(bg, path);

        var saved = g.Save();
        g.SetClip(path, CombineMode.Intersect);
        float cy = rect.Y + 104f;
        using (var orbit = new Pen(Color.FromArgb(46, 255, 255, 255), 1.15f))
        {
            g.DrawEllipse(orbit, rect.X + 70f, cy - 89f, rect.Width - 140f, 178f);
            g.DrawEllipse(orbit, rect.X + 145f, cy - 107f, rect.Width - 290f, 214f);
            g.DrawEllipse(orbit, rect.X + 8f, cy - 68f, rect.Width - 16f, 136f);
        }
        const int bars = 49;
        EnsureBarPens(sc);
        float left = rect.X + 35f, right = rect.Right - 35f, span = right - left;
        float maxHeight = (stageH >= 200 ? 104f : 88f) * _flowEnergy;
        for (int i = 0; i < bars; i++)
        {
            float t = i / (float)(bars - 1);
            double wave = 0.5 + 0.27 * Math.Sin(i * .93 - _flowPhase * 2.05) + .16 * Math.Sin(i * .41 + _flowPhase * 1.13) + .09 * Math.Sin(i * 1.77 + _flowPhase * .53);
            wave = Math.Max(.055, wave);
            double env = .38 + .62 * Math.Pow(Math.Sin(Math.PI * Math.Clamp(t * .94 + .03, 0.0, 1.0)), .62);
            float barH = 4.8f + (float)(wave * env) * maxHeight;
            float bx = left + t * span;
            float half = Math.Max(0f, barH - 4.6f) / 2f;
            g.DrawLine(_barPens[i], bx, cy - half, bx, cy + half);
        }
        g.Restore(saved);

        using var badgeText = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap };
        var measured = g.MeasureString(_stageLabel, _fBadge, 1000, badgeText);
        var badgeRect = new RectangleF(rect.X + 20f, rect.Y + 16f, (float)Math.Ceiling(measured.Width) + 38f, 28f);
        using (var bp = UiPaint.Round(badgeRect, 14f))
        using (var bb = new SolidBrush(Color.FromArgb(184, 255, 255, 255))) g.FillPath(bb, bp);
        using (var dot = new SolidBrush(_chipDot)) g.FillEllipse(dot, badgeRect.X + 14f, badgeRect.Y + 10f, 6.5f, 6.5f);
        DrawTextCentered(g, _stageLabel, _fBadge, _chipFg, new RectangleF(badgeRect.X + 26f, badgeRect.Y, badgeRect.Width - 34f, 28f), StringAlignment.Near);
        DrawTextAligned(g, _stageCaption, _fStageCaption, Color.FromArgb(220, sc.Bar1), new RectangleF(rect.X + 20f, rect.Bottom - 34f, rect.Width - 41f, 20f), StringAlignment.Far);
    }

    private void EnsureBarPens(StageColors sc)
    {
        if (_barState.HasValue && _barState.Value.Equals(sc) && _barPens.Length == 49) return;
        foreach (var p in _barPens) p.Dispose();
        _barPens = new Pen[49];
        for (int i = 0; i < 49; i++)
        {
            float t = i / 48f;
            Color bc = t < .62f ? UiPaint.Mix(sc.Bar1, sc.Bar2, t / .62f) : UiPaint.Mix(sc.Bar2, sc.Bar3, (t - .62f) / .38f);
            _barPens[i] = new Pen(bc, 4.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        }
        _barState = sc;
    }

    private void PaintCards(Graphics g, float x, float y, float mainW, float h)
    {
        float rightW = 294f, gap = 18f, leftW = mainW - rightW - gap;
        var leftRect = new RectangleF(x, y, leftW, 139f);
        using (var shadowPath = UiPaint.Round(new RectangleF(x - 1f, y + 3f, leftW + 2f, 139f), 23f))
        using (var shadow = new SolidBrush(Color.FromArgb(16, 75, 68, 45))) g.FillPath(shadow, shadowPath);
        using (var lp = UiPaint.Round(leftRect, 23f))
        using (var lb = new SolidBrush(Color.FromArgb(255, 253, 247))) g.FillPath(lb, lp);
        using (var border = new Pen(Color.FromArgb(244, 237, 222), 1f)) { using var lpp = UiPaint.Round(leftRect, 23f); g.DrawPath(border, lpp); }
        DrawText(g, "电脑实际收到的声音", _fCardCaption, Color.FromArgb(88, 123, 117), x + 21f, y + 15f);
        DrawText(g, _levelText, _fLevel, _levelColor, x + 22f, y + 47f);
        string dbText = FormatDb(_displayedPeak);
        var labelW = g.MeasureString(_levelText, _fLevel, 1000, StringFormat.GenericTypographic).Width;
        float dbX = x + 22f + labelW + 9f;
        DrawText(g, dbText, _fDb, Color.FromArgb(77, 118, 111), dbX, y + 54f);
        if (dbText != "—")
        {
            var dbW = g.MeasureString(dbText, _fDb, 1000, StringFormat.GenericTypographic).Width;
            DrawText(g, "dBFS", _fUnit, Color.FromArgb(122, 144, 137), dbX + dbW + 4f, y + 61f);
        }
        const int segments = 24;
        float segY = y + 101f, segH = 18f;
        float available = leftW - 42f;
        float segW = 8.4f, segGap = (available - segments * segW) / (segments - 1);
        for (int i = 0; i < segments; i++)
        {
            float threshold = i / (float)(segments - 1);
            bool lit = i < segments - 1 ? _meterLevel >= threshold : _meterLevel >= .985f;
            Color c = lit ? UiPaint.Mix(Color.FromArgb(30, 153, 139), Color.FromArgb(66, 171, 143), threshold) : Color.FromArgb(223, 232, 225);
            using var sb = new SolidBrush(c);
            using var sp = UiPaint.Round(new RectangleF(x + 21f + i * (segW + segGap), segY, segW, segH), 3.2f);
            g.FillPath(sb, sp);
        }

        float rx = x + mainW - rightW;
        var rightRect = new RectangleF(rx, y, rightW, 139f);
        using (var rp = UiPaint.Round(rightRect, 23f))
        using (var rb = new SolidBrush(Color.FromArgb(252, 247, 237))) g.FillPath(rb, rp);
        using (var border = new Pen(Color.FromArgb(236, 224, 206), 1f)) { using var rpp = UiPaint.Round(rightRect, 23f); g.DrawPath(border, rpp); }
        DrawText(g, "声音最后去哪里", _fCardCaption, Color.FromArgb(137, 116, 91), rx + 21f, y + 15f);
        var iconRect = new RectangleF(rx + 20f, y + 66f, 44f, 44f);
        using (var ip = UiPaint.Round(iconRect, 14f))
        using (var ib = new SolidBrush(_outputIconBg)) g.FillPath(ib, ip);
        PaintSpeaker(g, iconRect, _outputIconColor);
        DrawText(g, _outputTitle, _fOutputTitle, Ink, rx + 79f, y + 55f);
        using (var cfb = new SolidBrush(Color.FromArgb(88, 119, 112)))
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.None })
            g.DrawString(_outputCaption, _fOutputCaption, cfb, new RectangleF(rx + 79f, y + 82f, rightW - 94f, 52f), sf);

        float footerY = h - 32f;
        using (var lockPen = new Pen(Color.FromArgb(104, 139, 131), 1.45f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            using var lockBody = UiPaint.Round(new RectangleF(x + 1f, footerY + 6.5f, 10f, 8f), 2.1f);
            g.FillPath(lockPen.Brush, lockBody);
            g.DrawArc(lockPen, x + 2.6f, footerY + 1.7f, 6.8f, 10f, 185, 170);
        }
        DrawText(g, "只在本机处理 · 不录音、不上传", _fFooter, Color.FromArgb(104, 139, 131), x + 19f, footerY + 1f);
        DrawTextAligned(g, "licinm，为听清而来", _fTagline, Color.FromArgb(143, 161, 154), new RectangleF(x, footerY + 2f, mainW, 18f), StringAlignment.Far);
    }

    private static void PaintSpeaker(Graphics g, RectangleF box, Color color)
    {
        using var brush = new SolidBrush(color);
        using var pen = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var p = new GraphicsPath();
        p.AddPolygon(new[]
        {
            new PointF(box.X + 12f, box.Y + 18f), new PointF(box.X + 16.5f, box.Y + 18f), new PointF(box.X + 23f, box.Y + 12.5f),
            new PointF(box.X + 23f, box.Y + 31.5f), new PointF(box.X + 16.5f, box.Y + 26f), new PointF(box.X + 12f, box.Y + 26f)
        });
        g.FillPath(brush, p);
        g.DrawPath(pen, p);
        g.DrawArc(pen, box.X + 22f, box.Y + 15.5f, 12f, 13f, -55f, 110f);
        g.DrawArc(pen, box.X + 22f, box.Y + 11.5f, 19f, 21f, -52f, 104f);
    }

    private static void DrawText(Graphics g, string? text, Font font, Color color, float x, float y)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var b = new SolidBrush(color);
        g.DrawString(text, font, b, x, y, StringFormat.GenericTypographic);
    }

    private static void DrawTextCentered(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment align)
    {
        using var b = new SolidBrush(color);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, b, rect, sf);
    }

    private static void DrawTextAligned(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment align)
    {
        using var b = new SolidBrush(color);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Near, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, b, rect, sf);
    }

    private static void DrawSpaced(Graphics g, string text, Font font, Color color, float x, float y, float spacing)
    {
        using var b = new SolidBrush(color);
        using var sf = StringFormat.GenericTypographic;
        foreach (char ch in text)
        {
            string c = ch.ToString();
            g.DrawString(c, font, b, x, y, sf);
            x += g.MeasureString(c, font, 100, sf).Width + spacing;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animTimer.Stop();
            _animTimer.Dispose();
            foreach (var p in _barPens) { try { p.Dispose(); } catch { } }
            _service.DevicesChanged -= OnDevicesChanged;
            _service.StatusChanged -= OnStatusChanged;
            _updater.StatusChanged -= OnUpdateStatusChanged;
            Font[] fonts = { _fBrand, _fBrandSub, _fSlogan, _fRailLabel, _fRailHint, _fHeadline, _fDetail, _fEyebrow, _fChip, _fBadge, _fStageCaption, _fCardCaption, _fLevel, _fDb, _fUnit, _fOutputCaption, _fFooter, _fUpdateText, _fTagline, _fOutputTitle };
            foreach (var f in fonts) { try { f.Dispose(); } catch { } }
        }
        base.Dispose(disposing);
    }
}
