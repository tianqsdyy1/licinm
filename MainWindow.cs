using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using licinm.Controls;
using licinm.Models;
using licinm.Services;
using LinkState = licinm.Models.LinkState;

namespace licinm;

/// <summary>
/// Lisrain 的唯一主窗口，也是整个界面改造的中心文件。界面分成三层，改外观时要一起看：
/// 1) BuildControls/LayoutControls 创建并摆放真正可点击的 WinForms 子控件（按钮、开关、设备选择器）；
/// 2) PaintRail/PaintMain/PaintConnectionCapsule/PaintCards/PaintUpdatePanel 直接绘制背景、标题、设备连线胶囊、卡片和装饰；
/// 3) ApplyStatus/SetChip/UpdateOutputCard/UpdateActions/UpdateUpdateButton 把后台状态翻译成文案与配色。
/// 子控件的外观在 Controls/SoftButton.cs、SoftToggle.cs、DevicePicker.cs；托盘在 Services/TrayIcon.cs；
/// 圆角在 Services/WindowCorners.cs。窗口只消费 PlaybackService 与 UpdateService 的状态，不在这里直接操作蓝牙或网络。
/// </summary>
public sealed class MainWindow : Form
{
    // ── 全局基础色板 ─────────────────────────────────────────────────────────────
    // 这些常量只覆盖最常用的主色；各控件属性、状态胶囊、舞台渐变和卡片内还有自己的 Color.FromArgb。
    // 换整套皮肤时应按 docs/redesign-guide.md 的配色清单连同那些局部颜色一起改，不能只替换这十一行。
    // RailTop → RailSurface：左侧深青栏的垂直渐变两端；RailSurface 同时是侧栏按钮和开关要匹配的局部底色。
    // Paper：右侧暖米白底和标题栏空白；Ink：主标题、正文和暖色按钮上的深字。
    // MutedInk：安静/次要状态；PlayingInk：成功/播放绿色；WarmInk：暖色提醒；WarningInk：错误、静音或需注意。
    // DarkAction：主操作按钮的深青底；WarmAction：交还按钮与卸载入口的暖桃强调；UpdatePanel：更新条的乳白卡底。
    private static readonly Color RailTop = Color.FromArgb(17, 57, 63);       // 侧栏顶部深青，纵向渐变起点
    private static readonly Color RailSurface = Color.FromArgb(13, 65, 67);   // 侧栏下部底色，也是侧栏按钮/开关的覆盖底色
    private static readonly Color Paper = Color.FromArgb(249, 242, 232);     // 主区暖米白画布与主区按钮背景
    private static readonly Color Ink = Color.FromArgb(23, 54, 56);           // 主区标题、主要文字、暖桃按钮上的深字
    private static readonly Color MutedInk = Color.FromArgb(96, 119, 118);   // 次要状态/说明的灰青字
    private static readonly Color PlayingInk = Color.FromArgb(17, 110, 92);  // 正在播放/成功的绿色强调字
    private static readonly Color WarmInk = Color.FromArgb(138, 99, 45);     // 修复/提示等暖色文字
    private static readonly Color WarningInk = Color.FromArgb(154, 72, 47);  // 需要处理/失败的红褐警示字
    private static readonly Color DarkAction = Color.FromArgb(20, 89, 86);   // 主操作钮与更新按钮的深青底
    private static readonly Color WarmAction = Color.FromArgb(255, 208, 160); // “交还手机声音”暖桃底、卸载入口暖色字
    private static readonly Color UpdatePanel = Color.FromArgb(255, 253, 247); // 更新状态条浅暖白底

    // ── 非界面服务：窗口只读取和订阅，不负责释放 ─────────────────────────────────
    /// <summary>界面刷新所需的音频服务和用户偏好；窗口不拥有它们，由 App 统一释放。</summary>
    private readonly PlaybackService _service;
    private readonly AppSettings _settings;
    private readonly UpdateService _updater;

    // ── 真实 WinForms 子控件：有独立 HWND/点击区，位置由 LayoutControls 用 P(...) 转成物理像素 ──
    // 它们继承系统控件行为（Tab、键盘、焦点、可访问性），只把外观交给 Controls/ 下的自绘类。
    private readonly DevicePicker _devicePicker = new();
    private readonly SoftButton _refreshButton = new();     // 设备下拉框右侧的纯图标刷新键
    private readonly SoftButton _primaryButton = new();     // 主操作：接管手机音频 / 交还手机声音
    private readonly SoftButton _secondaryButton = new();   // 次操作：刷新设备 / 修复无声 / 重新连接 / 立即重试
    private readonly SoftButton _logsButton = new();        // 侧栏底部“运行日志”
    private readonly SoftButton _exitButton = new();        // 侧栏底部“退出 Lisrain”
    private readonly SoftButton _uninstallButton = new();   // 侧栏“卸载 Lisrain…”，只发 UninstallRequested
    private readonly SoftButton _updateButton = new();      // 更新条右侧的检查/下载/重试按钮
    private readonly SoftButton _minimizeButton = new();    // 自绘标题区右侧的最小化按钮
    private readonly SoftButton _closeButton = new();       // 最右侧窗口按钮；默认隐藏到托盘，不是退出进程
    /// <summary>侧栏的五个开关都是自绘 SoftToggle；要改文案、尺寸或配色，请看 Controls/SoftToggle.cs 和 ConfigureToggle。</summary>
    private readonly SoftToggle _autoRepairToggle = new();
    private readonly SoftToggle _autoTakeToggle = new();
    private readonly SoftToggle _startupToggle = new();
    private readonly SoftToggle _periodicUpdateToggle = new();
    private readonly SoftToggle _autoUpdateToggle = new();
    // 动画计时器每 55ms 触发一次，只重绘舞台；窗口隐藏或最小化时停表，减少后台 CPU 与工作集。
    private readonly System.Windows.Forms.Timer _animTimer = new() { Interval = 55 };
    // 单调高精度秒表用于计算波形相位与帧间隔，不依赖系统时间，不会因校时跳变。
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    // 下拉框当前展示的设备顺序，和 _service.Devices 对象列表解耦；按设备 ID 找回选中项，不保存额外音频对象。
    private readonly List<string> _rosterIds = new();
    // 3 支圆头波浪线画笔的缓存；同一状态配色复用，切换 LinkState 的色组时才重建并释放旧笔。
    private Pen[] _wirePens = Array.Empty<Pen>();
    private Color _wireColor;
    // 版本号从程序集元数据读取，显示在侧栏左下；不要在界面代码里手写发布版本。
    private readonly string _version = "Lisrain  ·  v" + (typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");

    // ── 自绘文字使用的字体 ───────────────────────────────────────────────────────
    // 全部是窗口持有、在 Dispose 统一释放的 Font；单位 Pixel 表示逻辑像素而不是磅值，字体族为微软雅黑 UI。
    // OnPaint 已把 Graphics 按 DeviceDpi/96 整体缩放，所以这里继续写逻辑字号；换字体族时这一组要一起换。
    private readonly Font _fBrand = new("Microsoft YaHei UI", 33f, FontStyle.Bold, GraphicsUnit.Pixel);          // 侧栏“Lisrain”字标
    private readonly Font _fSlogan = new("Microsoft YaHei UI", 23f, FontStyle.Bold, GraphicsUnit.Pixel);         // 侧栏两行口号
    private readonly Font _fRailLabel = new("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);      // “接管哪一台”“偏好”
    private readonly Font _fRailHint = new("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);  // 侧栏说明小字
    private readonly Font _fHeadline = new("Microsoft YaHei UI", 34f, FontStyle.Bold, GraphicsUnit.Pixel);       // 主区大标题
    private readonly Font _fDetail = new("Microsoft YaHei UI", 15f, FontStyle.Regular, GraphicsUnit.Pixel);      // 标题下状态说明
    private readonly Font _fEyebrow = new("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);        // “此刻的声音”
    private readonly Font _fChip = new("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);           // 右上状态胶囊文字
    private readonly Font _fCardCaption = new("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel); // 卡片/更新条小标题
    private readonly Font _fLevel = new("Microsoft YaHei UI", 24f, FontStyle.Bold, GraphicsUnit.Pixel);          // 电平卡主状态字
    private readonly Font _fDb = new("Microsoft YaHei UI", 18f, FontStyle.Bold, GraphicsUnit.Pixel);             // 实时 dBFS 数值
    private readonly Font _fUnit = new("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);        // “dBFS”单位
    private readonly Font _fOutputCaption = new("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel); // 输出卡说明
    private readonly Font _fFooter = new("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);    // 底部隐私说明
    private readonly Font _fUpdateText = new("Microsoft YaHei UI", 13.5f, FontStyle.Regular, GraphicsUnit.Pixel); // 更新状态消息
    private readonly Font _fTagline = new("Microsoft YaHei UI", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);   // 左下版本号

    // ── 服务状态与短期交互标志 ───────────────────────────────────────────────────
    // _status 是最近一次从 PlaybackService 收到的状态快照；绘制只读由它衍生的界面文案，不直接访问硬件。
    private LinkStatus _status;
    // 以下两个只用于判断接通/阶段是否发生变化，以便更新按钮和设备下拉；不是业务状态的来源。
    private LinkState? _lastState;
    private bool? _lastEngaged;
    // 构造时恢复开关期间先关闭 _settingsReady，防止 CheckedChanged 把初始化写回设置；其余短标志用于防重入、关闭和一次性提示。
    private bool _settingsReady;
    private bool _loadedOnce;
    private bool _rosterReady;
    private bool _refreshing;
    private bool _secondaryRunning;
    private bool _allowClose;
    private bool _closeNoticeShown;
    private bool _restrictedNoticeShown;
    // 程序性同步下拉索引时置位，避免把“刷新列表后的选中”误当用户点击；_detailOverride 是覆盖默认说明的一次性文案，下次状态推送清空。
    private bool _suppressSelection;
    private string? _detailOverride;
    // UpdateService 的状态快照，只驱动更新条文字和按钮；下载/检查任务本身不在此运行。
    private UpdateStatus _updateStatus;

    // ── 每次状态推送后生成的显示快照 ─────────────────────────────────────────────
    // ApplyStatus / SetChip / UpdateOutputCard 先算好文案和颜色，PaintMain / PaintConnectionCapsule / PaintCards 只读取；
    // 这样绘制热路径不用反复分支业务状态，也不分配新的颜色字符串。
    private Color _chipBg;
    private Color _chipFg;
    private Color _chipDot;
    private string _chipText = "";
    private string _levelText = "";
    private Color _levelColor;
    private string _outputTitle = "";
    private string _outputCaption = "";
    private Color _outputIconBg;
    private Color _outputIconColor;
    // 输出设备名过长时 UpdateOutputCard 从 19 逻辑像素逐次降到最低 14，并重建 _fOutputTitle；旧字体必须先 Dispose。
    private float _outputTitleSize = 19f;
    private Font _fOutputTitle;

    // ── 纯视觉动画量（不参与真实音频测量）────────────────────────────────────────
    // _flowPhase 是连线波动相位；_flowEnergy 随连接阶段缓动；_wireWave 控制连线从笔直张成多条波动的幅度。
    // 显示电平来自 _status.Peak 平滑后的 _displayedPeak/_meterLevel，与连线的纯装饰动画分开。
    private float _flowPhase;
    private float _flowEnergy = 0.12f;
    private float _wireWave;
    private float _displayedPeak;
    private float _meterLevel;
    private double _lastAnimSeconds;

    // ── 设计稿尺寸与坐标规则 ─────────────────────────────────────────────────────
    // 窗口是固定 1100×780 逻辑像素的工具面板：不按宽度重排侧栏，也不提供最大化；实际边缘缩放会保持几何比例并改变可见范围。
    // 默认物理大小 = 设计逻辑尺寸 × DeviceDpi/96；例如 150% 缩放的 2560×1440 屏上为 1650×1170。
    // 只有 WinForms 子控件的物理 Bounds 经 P(...) 换算；窗口 OnPaint 先整体 ScaleTransform 再直接用逻辑坐标。
    // 三段宽度关系固定：侧栏0～RailWidth(300)，主区从338开始（留38边距），最右留38；两卡右卡宽294、间距18。
    // 改设计稿时必须同时检查 LayoutControls（真实点击区）、OnPaint/Paint*（自绘背景内容）和 OnAnimationTick（局部刷新矩形）。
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
        // ── 窗体本身的外框与绘制方式 ──────────────────────────────────────────────
        // 不交给系统画标题栏/边框，也不启用 WinForms 自动缩放：DPI 换算统一由下方 P(...) 与 OnPaint 的 ScaleTransform 完成。
        // 自绘需要整个客户区、双缓冲防闪烁，并在窗口大小变化时重绘；真正圆角由 OnHandleCreated/OnResize 调用 WindowCorners。
        Text = "Lisrain";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        // 位置在第一次真正显示时按最终窗口大小计算；句柄在构造阶段已为托盘启动提前创建，不能依赖系统按默认大小居中。
        StartPosition = FormStartPosition.Manual;
        BackColor = Paper;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        // 窗口/任务栏/Alt+Tab 小图标取编译进 EXE 的 ApplicationIcon（Assets/Lisrain.ico）；侧栏大标志是 PaintBrandMark 手绘，两者使用同一套造型。
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path)) Icon = Icon.ExtractAssociatedIcon(path);
        }
        catch { }
        // 先创建真实子控件和事件，再强制取得 Handle：即使 --background 从未显示窗口，托盘/消息循环所需句柄也已存在。
        // 取得句柄时窗口还是默认尺寸，所以真正的居中延迟到 ShowMainWindow → CenterOnScreen 每次打开时再做。
        BuildControls();
        _ = Handle;
        ClientSize = new Size(P(DesignWidth), P(DesignHeight));
        LayoutControls();

        // 把已保存偏好映射到开关时先抑制事件，避免切换 Checked 立刻触发 OnPreferenceChanged 又保存/配置一遍。
        // 全页仅“定期检查更新”默认开启；若 IsNewProfile 且注册表有遗留启动项，在这里清理，旧配置文件不经过该分支。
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

        // 三类状态源都转成界面更新；设备/播放/更新事件可能来自后台线程，各自的 On...Changed 会切回 UI 线程。
        _service.DevicesChanged += OnDevicesChanged;
        _service.StatusChanged += OnStatusChanged;
        _updater.StatusChanged += OnUpdateStatusChanged;
        _animTimer.Tick += OnAnimationTick;
        _lastAnimSeconds = _clock.Elapsed.TotalSeconds;
        // 初次同步：先填充设备下拉，再应用当前状态文案，确保第一次绘制时所有显示快照已初始化。
        UpdateDeviceRoster();
        ApplyStatus(_status);
    }

    // 窗口不直接持有 App/托盘对象，通过事件把“隐藏、退出、请求卸载”交给 App；正式关闭时 App 先调用 AllowClose。
    public event Action? HideToTrayRequested;
    public event Action? ExitRequested;
    public event Action? UninstallRequested;

    public void AllowClose() => _allowClose = true;

    /// <summary>
    /// 一次性创建全部真实子控件、绑定事件并按用途设外观。改设计时可把控件分四组理解：
    /// 设备区（下拉+刷新）、主操作区（接管/交还+次按钮）、侧栏（日志/退出/卸载+五开关）、右上窗口按钮与更新按钮。
    /// 绘制型的侧栏品牌、状态胶囊、卡片和页脚不在这里创建，而在 Paint* 中画，因此不是可聚焦控件也不能直接点。
    /// </summary>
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
        ConfigureRailButton(_exitButton, "ExitButton", "退出 Lisrain", "exit", "退出 Lisrain", false);
        _exitButton.Click += (_, _) => ExitRequested?.Invoke();
        // 卸载入口放在主窗口侧栏；真正清理前由 LicinmContext.ConfirmUninstall 再向用户确认。
        ConfigureRailButton(_uninstallButton, "UninstallButton", "卸载 Lisrain…", "trash", "卸载 Lisrain", false);
        _uninstallButton.TextColor = WarmAction;
        _uninstallButton.Click += (_, _) => UninstallRequested?.Invoke();

        ConfigureWindowButton(_minimizeButton, "MinimizeButton", "最小化", "minimize");
        _minimizeButton.Click += (_, _) => WindowState = FormWindowState.Minimized;
        ConfigureWindowButton(_closeButton, "CloseButton", "关闭到托盘", "close");
        _closeButton.HoverFillColor = Color.FromArgb(247, 220, 210);
        _closeButton.PressedFillColor = Color.FromArgb(242, 199, 184);
        _closeButton.Click += (_, _) => Close();

        ConfigureToggle(_autoRepairToggle, "AutoRepairToggle", "自动修复无声", "卡住时唤醒音频通道");
        ConfigureToggle(_autoTakeToggle, "AutoTakeToggle", "接管上次的手机", "打开 Lisrain 时自动连接");
        ConfigureToggle(_startupToggle, "StartupToggle", "随电脑启动", "登录后安静驻留托盘");
        ConfigureToggle(_periodicUpdateToggle, "PeriodicUpdateToggle", "定期检查更新", "每24小时检查一次");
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

    /// <summary>更新条右侧按钮的专用配色：深青底白字、禁用时灰绿色，图标名会随更新阶段由 UpdateUpdateButton 切换。</summary>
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

    /// <summary>
    /// 侧栏文字/图标按钮的主题：普通、悬停、按下的底色都取自深青栏附近，文字为浅青白；square=true 用于仅图标的刷新键。
    /// 卸载按钮在这里只继承通用侧栏色，BuildControls 随后单独把文字改成暖桃色作为强调。
    /// </summary>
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

    /// <summary>
    /// 主区操作按钮的初始主题：深青底白字，背景色设为 Paper 以与主区融在一起。
    /// 主按钮处于“交还”阶段时由 UpdateActions 换成暖桃底深色字；次按钮保留这里的白色/描边覆盖配色。
    /// </summary>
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

    /// <summary>
    /// 自绘标题栏上的最小化/关闭键：没有文字，只有 15 逻辑像素图标；底色随 Paper 透明融入，不用 Tab 抢占导航。
    /// 关闭键的悬停/按下暖红覆盖在 BuildControls 中单独设置；按钮图标由 DrawIcon 的 minimize/close 分支绘制。
    /// </summary>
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

    /// <summary>
    /// 把 96 DPI 设计稿的逻辑像素换成当前窗口 DPI 的物理像素，只用于 WinForms 控件的 Bounds/坐标。
    /// 自绘 Graphics 已整体缩放，内部不要再对 DrawString/矩形套 P(...)，否则同一位置会被放大两次。
    /// </summary>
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
        // 设备区位于侧栏标题和口号下方：选择框 x=28,y=228,200×42；纯图标刷新键紧邻右侧，留8间隙，40×42。
        // 这两个值要和 PaintRail 中 y=195 的标签、y=285 起的说明留出间距；改高度时别让文字压到选择框。
        _devicePicker.Bounds = new Rectangle(P(28), P(228), P(200), P(42));
        _refreshButton.Bounds = new Rectangle(P(236), P(228), P(40), P(42));

        // 侧栏五个开关从 y=370 起，每行 44 高、步距 48（行间空白4）；宽260、x20。PaintRail 中的「偏好」标题按 toggleTop-30 画。
        int toggleTop = P(RailToggleTop);
        SoftToggle[] toggles = { _autoRepairToggle, _autoTakeToggle, _startupToggle, _periodicUpdateToggle, _autoUpdateToggle };
        for (int i = 0; i < toggles.Length; i++)
            toggles[i].Bounds = new Rectangle(P(20), toggleTop + P(RailToggleStride * i), P(260), P(RailToggleHeight));

        // 侧栏底部：日志与退出各125×38，并排放在 y=780-83=697，x=24/151；卸载在 y=638，宽252、高34，位于二者上方并与分隔线留空。
        int railButtonY = P(DesignHeight - 83);
        _logsButton.Bounds = new Rectangle(P(24), railButtonY, P(125), P(38));
        _exitButton.Bounds = new Rectangle(P(151), railButtonY, P(125), P(38));
        _uninstallButton.Bounds = new Rectangle(P(24), P(RailUninstallTop), P(252), P(34));

        // 自绘右上窗口键：两个38×34，顶边和右边各留8，紧贴窗口右上角；绘制状态胶囊时用相同起点向左避让14。
        int winY = P(WindowButtonTop), bw = P(WindowButtonWidth), bh = P(WindowButtonHeight);
        int winStart = w - P(WindowButtonRight) - bw * 2;
        _minimizeButton.Bounds = new Rectangle(winStart, winY, bw, bh);
        _closeButton.Bounds = new Rectangle(winStart + bw, winY, bw, bh);

        // 主操作区：左沿固定 x=338；y 跟随标题下正文行数（StageTop/StageHeight）下移19。
        // 主按钮200×46，次按钮从主按钮左侧加218（间隙18）起、156×46；与 PaintMain/PaintCards 的舞台和卡片位置同源。
        int stageY = StageTop(null);
        int actionsY = P(stageY + StageHeightFor(CountDetailLines(null)) + 19);
        int mainX = P(338);
        _primaryButton.Bounds = new Rectangle(mainX, actionsY, P(200), P(46));
        _secondaryButton.Bounds = new Rectangle(mainX + P(218), actionsY, P(156), P(46));

        // 更新条在卡片下方16；按钮124×38，垂直居中并靠条右边内缩18（rect.Right-142），实际点击区随 UpdatePanelRect 一起动。
        var updateRect = UpdatePanelRect(null);
        _updateButton.Bounds = new Rectangle(P(updateRect.Right - 142f), P(updateRect.Y + (updateRect.Height - 38f) / 2f), P(124), P(38));
    }

    // ── 固定设计稿的共用几何常量（逻辑像素）──────────────────────────────────────
    // 偏好区：第一行 y=370，每行高44，下一行起点加48；卸载入口 y=638；更新条高度72。
    // LayoutControls（点击区）与 PaintRail/PaintUpdatePanel 等（自绘外观）都读这些常量，改一处不会造成点击区与外观漂移。
    private const float RailToggleTop = 370f;
    private const float RailToggleHeight = 44f;
    private const float RailToggleStride = 48f;
    private const float RailUninstallTop = 638f;
    private const float WindowButtonWidth = 38f;
    private const float WindowButtonHeight = 34f;
    private const float WindowButtonTop = 8f;
    private const float WindowButtonRight = 8f;
    private const float UpdatePanelHeight = 72f;

    /// <summary>
    /// 更新条的逻辑矩形：x=侧栏300+38，宽=总宽-侧栏-两侧76（即724），高72。
    /// y = StageTop + 舞台高 + 86（舞台到卡片间距）+ 139（卡片高）+ 16（卡片到更新条间距），随正文行数上下移动。
    /// g 非空时用实际字体测量行数，布局阶段用近似行数；传进来只为共享同一竖向节奏，不在这里绘制。
    /// </summary>
    private RectangleF UpdatePanelRect(Graphics? g)
    {
        float x = RailWidth + 38f;
        float width = DesignWidth - RailWidth - 76f;
        int stageY = StageTop(g);
        float y = stageY + StageHeightFor(CountDetailLines(g)) + 86 + 139 + 16;
        return new RectangleF(x, y, width, UpdatePanelHeight);
    }

    // 主标题下正文决定舞台起点：单行 y=162，每多一行下移21；舞台高通常200，正文到三行时压到176，给下方卡片和更新条让位。
    private int StageTop(Graphics? g) => 162 + (CountDetailLines(g) - 1) * 21;
    private int StageHeightFor(int lines) => lines >= 3 ? 176 : 200;

    /// <summary>
    /// 估算/实测状态说明会占几行（1～3），供舞台、按钮和更新条的纵向布局共用。
    /// 真正绘制时传 Graphics 用 _fDetail 实际测量；只排 WinForms 子控件时 g=null，按字数与可用宽度近似，避免重入布局。
    /// 可用宽度固定为主区宽（ClientSize 物理宽减左376逻辑像素），不要在这里另设换行宽度。
    /// </summary>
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

    /// <summary>
    /// 只有窗口可见且未最小化、也未进入正式退出时才运行55ms动画计时器；隐藏到托盘或最小化即停止，
    /// 避免不可见时反复重绘和唤醒 CPU。重新显示时重置时间基准，防止一次补上很久的动画相位。
    /// </summary>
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

    // 真正显示后才启动动画，并一次性做设备枚举/可选自动接管；后台启动时这一步由 App 直接调用 EnsureInitializedAsync。
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        UpdateAnimationState();
        _ = EnsureInitializedAsync();
    }

    /// <summary>
    /// 按已定稿的窗口物理尺寸，把窗口放到当前显示器工作区正中央；每次从托盘或单实例信号打开都重新计算。
    /// </summary>
    private void CenterOnScreen()
    {
        Rectangle area = Screen.FromHandle(Handle).WorkingArea;
        int x = area.Left + Math.Max(0, (area.Width - Width) / 2);
        int y = area.Top + Math.Max(0, (area.Height - Height) / 2);
        Location = new Point(x, y);
    }

    /// <summary>
    /// 所有“打开窗口”的入口（普通启动、托盘双击/菜单、再次运行程序触发的单实例信号）最终都走这里。
    /// 每次打开先按当前显示器居中，不沿用上次拖动的位置；隐藏的先 Show，最小化的恢复为 Normal，再激活置前并重新打开可见时的动画计时。
    /// </summary>
    public void ShowMainWindow()
    {
        if (_allowClose) return;
        CenterOnScreen();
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

    /// <summary>
    /// 五个自绘开关的统一变更入口：先写入 _settings 并执行对应副作用（噪声修复、更新计划、开机启动注册表），
    /// 再原子保存 settings.json。开机启动注册失败要把开关回滚到真实注册状态并提示；_settingsReady=false 时用于抑制初始化回调。
    /// </summary>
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
                    MessageBox.Show(this, "Windows 没有接受开机启动设置。\n\n" + startupError, "Lisrain", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

    /// <summary>
    /// 更新条按钮的唯一点击入口：检查/下载/替换中的忙碌状态直接忽略重复点击；
    /// 已发现待安装版本时走“下载并应用”，否则（包括失败重试）手动触发一次检查。所有状态文案由 UpdateService 回推。
    /// </summary>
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
            MessageBox.Show(this, "没有成功打开日志文件夹。\n" + Log.FilePath, "Lisrain", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    /// <summary>
    /// 点右上自绘关闭键时：普通情况只取消关闭事件并 Hide 到托盘，真正退出由 ExitRequested/托盘菜单触发；
    /// 低完整性权限没有托盘可回，改为最小化；_allowClose 只由 App 正式退出时设置，此时放行真正关闭。
    /// </summary>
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
                MessageBox.Show(this, "Lisrain 正在受限权限下运行，Windows 不允许它添加托盘图标。\n\n这次关闭只会把窗口最小化到任务栏。请退出后，把新版发布包完整解压到一个普通文件夹，再运行 Lisrain.exe。", "Lisrain", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

    // 服务可在后台线程发状态；WinForms 控件只能在创建它的 UI 线程碰，所以 InvokeRequired 时用 BeginInvoke 异步切回。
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

    /// <summary>
    /// 播放状态到界面显示的核心翻译层：同一个 LinkState 会更新右上状态胶囊、设备连线胶囊的状态色、电平卡主文案、
    /// 输出卡文案与图标色、主/次按钮和更新键，然后触发布局与整窗重绘。这里不改播放服务状态，只是把 _status 的快照拆给各绘制函数。
    /// 若重设计要增减状态文案，优先改本方法、SetChip、UpdateOutputCard、UpdateActions 和 CapsuleFor；CapsulePalette 同步调色。
    /// </summary>
    private void ApplyStatus(LinkStatus s)
    {
        _status = s;
        _detailOverride = null;
        SetChip(s);
        // 断开、重连和冷却阶段立即收直；真正连通及等待声音/修复阶段由动画计时器把多条波浪柔和展开。
        if (!IsConnectionEstablished(s.State)) _wireWave = 0f;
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

    /// <summary>
    /// 每个连接阶段在右上角状态胶囊中使用的四元组：底色、文字色、指示点色、文案。
    /// 主区设备连线胶囊有自己的柔和渐变；三股波浪统一复用这里的圆点色 _chipDot，使状态胶囊与连线同色。改 LinkState 时两处 switch 都要覆盖新状态。
    /// </summary>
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

    /// <summary>
    /// 右侧“声音最后去哪里”卡片的数据准备：按阶段选择标题、说明和扬声器图标的底色/前景色。
    /// 说明中的 '\n' 是主动断行而不是装饰，PaintCards 用固定高度52、无裁剪的 GenericTypographic 绘制，重新包装前要核对三行是否还在卡片内。
    /// 输出设备名较长时从19逻辑px逐次减0.5直到14，再重建 _fOutputTitle；这个动态字体由本方法拥有旧实例并释放。
    /// </summary>
    private void UpdateOutputCard(LinkStatus s)
    {
        bool warning = false, neutral = false;
        switch (s.State)
        {
            case LinkState.Released when _service.ManualHandbackLocked:
                _outputTitle = "已暂停自动接管"; _outputCaption = "再次点「接管手机音频」\n或重启 Lisrain 后恢复。"; neutral = true; break;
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
                _outputCaption = "这一路被系统静音了。\n取消静音即可恢复；\nLisrain 不会替你取消。"; warning = true; break;
            case LinkState.NeedsAttention:
                _outputTitle = string.IsNullOrWhiteSpace(s.OutputName) ? "电脑当前的输出设备" : s.OutputName!;
                _outputCaption = "实际输出是静音。\n请确认手机正在播放，\n并将声音切回蓝牙。"; warning = true; break;
            case LinkState.WaitingForSound:
                _outputTitle = string.IsNullOrWhiteSpace(s.OutputName) ? "等待声音" : s.OutputName!;
                _outputCaption = string.IsNullOrWhiteSpace(s.OutputName) ? "通道已经打开，\n声音一到达，就有去处。" : "通道已经打开，\n声音到达后将从这台设备播放。"; break;
            case LinkState.Reconnecting:
                _outputTitle = "等待手机回来"; _outputCaption = "连接恢复后，会继续送往\n电脑当前的输出设备。"; neutral = true; break;
            case LinkState.Cooldown:
                _outputTitle = "暂时没有接通"; _outputCaption = "手机先留在身边。\n你回来使用电脑时，\nLisrain 会自动再试着接上。"; neutral = true; break;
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

    /// <summary>
    /// 主/次操作按钮的外观状态机（只负责界面）：
    /// 未接管时主键深青“接管手机音频/play”，次键“刷新设备/refresh”；已接管时主键暖桃“交还手机声音/stop”，
    /// 次键按阶段显示修复无声/立即重试/重新连接或禁用。末尾总会调用 UpdateUpdateButton，保证更新条状态与按钮同步。
    /// </summary>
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

    /// <summary>
    /// <summary>
    /// 55ms 界面动画：推进连线波浪的相位、能量、展开程度和显示电平，不修改真实音频状态。
    /// 只有真正接通的四阶段会把 _wireWave 平滑张开到1；其余阶段保持或收回到0（一条笔直水平线）。
    /// 步长 dt 夹到0.12秒以防卡顿后突跳；dBFS 仍来自 _status.Peak 经阻尼后的 _displayedPeak/_meterLevel。
    /// 最后只 Invalidate 胶囊所在物理矩形，不整窗重绘；改胶囊位置或高度时同步 OnPaint 的局部刷新矩形。
    /// </summary>
    private static bool IsConnectionEstablished(LinkState state) =>
        state is LinkState.WaitingForSound or LinkState.Playing or LinkState.Repairing or LinkState.NeedsAttention;

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - _lastAnimSeconds, 0.0, 0.12);
        _lastAnimSeconds = now;
        bool connected = IsConnectionEstablished(_status.State);
        float targetEnergy;
        float speed;
        switch (_status.State)
        {
            case LinkState.Playing: targetEnergy = 1.0f; speed = 3.8f; break;
            case LinkState.Repairing: targetEnergy = .62f; speed = 5.4f; break;
            case LinkState.WaitingForSound: targetEnergy = .42f; speed = 1.8f; break;
            case LinkState.NeedsAttention: targetEnergy = _status.LoopbackMuted ? .28f : .36f; speed = _status.LoopbackMuted ? 1.15f : 1.6f; break;
            default: targetEnergy = .12f; speed = .30f; break;
        }
        _flowPhase += dt * speed;
        _flowEnergy += (targetEnergy - _flowEnergy) * Math.Min(1f, dt * 5.5f);
        float targetWave = connected ? 1f : 0f;
        _wireWave += (targetWave - _wireWave) * Math.Min(1f, dt * (connected ? 4.5f : 6.5f));
        if (Math.Abs(targetWave - _wireWave) < .002f) _wireWave = targetWave;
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

    /// <summary>
    /// 圆角半径按逻辑12px乘DPI；DWM 原生圆角由 WindowCorners.Apply 负责，在创建句柄和每次尺寸变化时刷新。
    /// _shapingCorners 防止设置窗口区域触发重入；这是窗体真实外轮廓，不是 Paint 里画的背景假圆角。
    /// </summary>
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

    /// <summary>
    /// 整窗自绘入口，也是改界面时的总目录：
    /// 先清 Paper 并设抗锯齿/高质量像素/文字抗锯齿，再统一 ScaleTransform(DeviceDpi/96)，之后全部用逻辑坐标。
    /// 为了每55ms只重画连线胶囊，动画 Tick 会 Invalidate 胶囊的小矩形：当本次裁剪区域完全在胶囊物理矩形内时，
    /// 只重画胶囊底和设备波浪线后返回；这个快捷路径假设胶囊没有跨出主区且周边覆盖 Paper。移动/放大胶囊必须同步 OnPaint 和 OnAnimationTick。
    /// 普通重绘依次走 PaintRail（侧栏与品牌）和 PaintMain（标题/状态/舞台/卡片/更新条）；顶部窗口按钮等真实子控件由 WinForms 在之后画。
    /// </summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = DeviceDpi / 96f;
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        // 舞台的物理裁剪矩形；右边留38逻辑像素、左x338，与 LayoutControls/PaintMain 固定主区相同。
        var stagePhysical = new Rectangle(P(338), P(StageTop(null)), ClientSize.Width - P(376), P(StageHeightFor(CountDetailLines(null))));
        if (Visible && e.ClipRectangle.Width > 0 && e.ClipRectangle.Height > 0 && stagePhysical.Contains(e.ClipRectangle))
        {
            // 动画局部刷新分支：只重置本舞台区域和它周围2逻辑像素边，不重画整窗文案与卡片。
            g.ScaleTransform(s, s);
            float pw = ClientSize.Width / s;
            int ln = CountDetailLines(g);
            var sr = new RectangleF(338f, StageTop(g), pw - 338f - 38f, StageHeightFor(ln));
            using (var paper = new SolidBrush(Paper)) g.FillRectangle(paper, sr.X - 2f, sr.Y - 2f, sr.Width + 4f, sr.Height + 4f);
            PaintConnectionCapsule(g, sr);
            return;
        }
        // 完整绘制分支：只用逻辑像素；g 已经在物理输出上缩放，所以画布坐标是1100×780。
        g.ScaleTransform(s, s);
        float w = ClientSize.Width / s, h = ClientSize.Height / s;
        const float railW = 300f;
        PaintRail(g, w, h, railW);
        PaintMain(g, w, h, railW);
    }

    /// <summary>
    /// 左上角 Lisrain 标志：保留当前蓝青雨境渐变底与浅色前景，恢复 main 的三根竖向圆头声音条造型。
    /// 三根竖条仍按主版比例：高度为方块边长的 32%/58%/43%，中心在 31%/50%/69%，线宽为边长的 10.5%。
    /// 不画雨线、云雾、山形、光斑或波浪；全部用 GDI+ 矢量临时绘制，不读取 ICO，也不响应鼠标。
    /// </summary>
    private static void PaintBrandMark(Graphics g, RectangleF brand)
    {
        float x = brand.X, y = brand.Y, side = brand.Width;
        using var shape = UiPaint.Round(brand, side * .297f);
        var saved = g.Save();
        try
        {
            g.SetClip(shape, CombineMode.Intersect);

            // 唯一的背景层：墨蓝雨云 → 潮湿石板蓝 → 浅青灰水汽。三处颜色停靠点都落在同一条斜向渐变上，不形成任何具体物体。
            using (var sky = new LinearGradientBrush(new RectangleF(x - 2f, y - 2f, side + 4f, side + 4f), Color.FromArgb(20, 41, 59), Color.FromArgb(65, 112, 124), 68f))
            {
                sky.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(20, 41, 59), Color.FromArgb(34, 67, 84), Color.FromArgb(65, 112, 124) },
                    Positions = new[] { 0f, .52f, 1f }
                };
                g.FillPath(sky, shape);
            }

            // 声音条：主版三根高低错落的圆头竖条，颜色改用当前的浅雾白，与蓝青底形成清晰对比。
            using var bar = new SolidBrush(Color.FromArgb(240, 226, 243, 237));
            float[] heights = { .32f, .58f, .43f };
            float[] centers = { .31f, .50f, .69f };
            for (int i = 0; i < 3; i++)
            {
                float bh = side * heights[i], bw = side * .105f;
                float bx = x + side * centers[i] - bw / 2f;
                float by = y + side * .5f - bh / 2f;
                using var p = UiPaint.Round(new RectangleF(bx, by, bw, bh), bw / 2f);
                g.FillPath(bar, p);
            }
        }
        finally
        {
            g.Restore(saved);
        }

        using var rim = new Pen(Color.FromArgb(72, 202, 231, 226), 1f);
        using var rimPath = UiPaint.Round(new RectangleF(x + .5f, y + .5f, side - 1f, side - 1f), side * .297f - .5f);
        g.DrawPath(rim, rimPath);
    }

    /// <summary>
    /// 左侧深青栏：纵向渐变底、右上柔光圆、右下三个装饰圆环、左上品牌、三行口号、设备区标题/说明、偏好标题、底部分隔线和版本。
    /// 这里的品牌标志由 PaintBrandMark 画成蓝青渐变方块与三根浅色圆头竖条，只负责外观、不读取 Assets/Lisrain.ico，也不是可点击按钮。
    /// 设备下拉、刷新、五个开关、日志/退出/卸载是真实子控件，会覆盖在本函数预先画好的同色区域上；改栏宽/坐标时 LayoutControls 要一起改。
    /// </summary>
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

        // 自绘品牌：雨夜蓝青渐变圆角方块内，以细雨和雾光铺出雨境，再叠三股与连线同形的静态波浪。
        // 这是窗口内美术标志。要换成图片，只需替换这里并在窗口 Dispose 释放缓存 Bitmap，与 EXE/托盘图标互不影响。
        var brand = new RectangleF(28f, 29f, 64f, 64f);
        PaintBrandMark(g, brand);
        // 文字标志：主字标 x=118,y=33；下方不再绘制旧的英文副标。
        DrawText(g, "Lisrain", _fBrand, Color.FromArgb(246, 250, 243), 118f, 33f);
        DrawText(g, "把手机的声音，", _fSlogan, Color.FromArgb(246, 249, 242), 29f, 110f);
        DrawText(g, "稳稳接到电脑上。", _fSlogan, Color.FromArgb(246, 249, 242), 29f, 146f);
        DrawText(g, "接管哪一台", _fRailLabel, Color.FromArgb(184, 211, 202), 28f, 195f);
        DrawText(g, "在手机上播放音乐或视频，Lisrain 会让电脑", _fRailHint, Color.FromArgb(174, 202, 194), 28f, 285f);
        DrawText(g, "成为它的扬声器。不需要时，随时交还。", _fRailHint, Color.FromArgb(174, 202, 194), 28f, 306f);
        int toggleTop = (int)RailToggleTop;
        DrawText(g, "偏好", _fRailLabel, Color.FromArgb(184, 211, 202), 28f, toggleTop - 30f);
        using (var sep = new Pen(Color.FromArgb(33, 168, 203, 190), 1f)) g.DrawLine(sep, 28f, h - 92f, 272f, h - 92f);
        DrawText(g, _version, _fTagline, Color.FromArgb(143, 188, 180), 28f, h - 30f);
    }

    /// <summary>
    /// 主区静态内容的完整绘制：左边 Paper 背景由 OnPaint 清好，此处按从上到下顺序画
    /// ①“此刻的声音”橙点眉题 ②右上状态胶囊（避让真实窗口按钮）③动态大标题与说明信（_detailOverride 可临时覆盖）
    /// ④按正文字行定位声波舞台 ⑤两卡（真实电平和输出目标）⑥更新条底板与状态文字。
    /// 坐标都来自固定设计稿；标题、正文区、舞台、卡片间距（86）与更新条计算需一起调整。
    /// </summary>
    private void PaintMain(Graphics g, float w, float h, float railW)
    {
        // 主列 x=338，宽=724；winStart 是两个真实窗口键的起点，胶囊放它左侧14px，因此不会压住最小化/关闭。
        float x = railW + 38f;
        float mainW = w - railW - 76f;
        float winStart = w - WindowButtonRight - WindowButtonWidth * 2f;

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
        PaintConnectionCapsule(g, stage);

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

    /// <summary>Lisrain 连线胶囊的背景配色：左右渐变、边线与柔光；连线本身复用右上状态胶囊的前景色。</summary>
    private readonly record struct CapsulePalette(Color Bg1, Color Bg2, Color Edge, Color Glow);

    /// <summary>
    /// LinkState 到设备连线胶囊背景的唯一映射；静默与等待偏青绿，正在播放偏薄荷和暖杏，
    /// 修复偏暖金，需要留意时转柔珊瑚。波浪线色统一取 SetChip 写入的 _chipDot，不再单独配多色。
    /// </summary>
    private static CapsulePalette CapsuleFor(LinkState state) => state switch
    {
        LinkState.Playing => new(Color.FromArgb(210, 242, 232), Color.FromArgb(255, 234, 211), Color.FromArgb(135, 191, 176), Color.FromArgb(98, 211, 190)),
        LinkState.Repairing => new(Color.FromArgb(251, 236, 208), Color.FromArgb(251, 225, 209), Color.FromArgb(226, 190, 147), Color.FromArgb(241, 187, 120)),
        LinkState.NeedsAttention => new(Color.FromArgb(253, 232, 216), Color.FromArgb(248, 219, 217), Color.FromArgb(229, 180, 157), Color.FromArgb(244, 156, 132)),
        LinkState.WaitingForSound => new(Color.FromArgb(214, 239, 232), Color.FromArgb(250, 237, 216), Color.FromArgb(150, 198, 185), Color.FromArgb(119, 207, 187)),
        _ => new(Color.FromArgb(229, 241, 235), Color.FromArgb(249, 237, 223), Color.FromArgb(187, 209, 198), Color.FromArgb(155, 204, 192))
    };

    /// <summary>
    /// 设备连线胶囊：大圆角渐变底上，左侧是以细线勾画的手机，右侧是笔记本电脑。
    /// 未接通时两者之间只画一条水平直线；进入 WaitingForSound/Playing/Repairing/NeedsAttention 后，
    /// _wireWave 从0平滑张开三股小振幅波浪，围着始终可见的直线由左向右传递并汇聚到两端。波浪起伏只取 _flowPhase 和 _flowEnergy，
    /// 是纯装饰动画，不读取真实音频采样。绘制的线色用 EnsureWirePens 缓存，Dispose 中统一释放。
    /// </summary>
    private void PaintConnectionCapsule(Graphics g, RectangleF rect)
    {
        var pal = CapsuleFor(_status.State);
        using var capsule = UiPaint.Round(rect, rect.Height / 2f);
        using (var bg = new LinearGradientBrush(new RectangleF(rect.X - 1f, rect.Y - 1f, rect.Width + 2f, rect.Height + 2f), pal.Bg1, pal.Bg2, 0f))
            g.FillPath(bg, capsule);

        // 柔光只画在胶囊内部：左侧偏青、右侧偏暖，clip 在路径内，不弄脏外面的 Paper 背景。
        var saved = g.Save();
        g.SetClip(capsule, CombineMode.Intersect);
        using (var leftGlow = new SolidBrush(Color.FromArgb(52, pal.Glow))) g.FillEllipse(leftGlow, rect.X - 38f, rect.Y - 72f, rect.Width * .60f, rect.Height + 144f);
        using (var rightGlow = new SolidBrush(Color.FromArgb(56, 255, 246, 224))) g.FillEllipse(rightGlow, rect.X + rect.Width * .50f, rect.Y - 60f, rect.Width * .56f, rect.Height + 120f);
        g.Restore(saved);
        using (var edge = new Pen(Color.FromArgb(180, pal.Edge), 1.2f))
        using (var edgePath = UiPaint.Round(new RectangleF(rect.X + .6f, rect.Y + .6f, rect.Width - 1.2f, rect.Height - 1.2f), (rect.Height - 1.2f) / 2f))
            g.DrawPath(edge, edgePath);

        float cy = rect.Y + rect.Height / 2f;
        float phoneX = rect.X + rect.Width * .155f;
        float laptopX = rect.Right - rect.Width * .155f;
        float startX = phoneX + 19.5f;
        float endX = laptopX - 28f;
        var wireColor = Color.FromArgb(255, 25, 83, 81);

        // 一条细直线始终留在中间作基准；接通后三股低幅波浪贴着它向前传递，而不是大幅上下散开。
        float wave = Math.Clamp(_wireWave, 0f, 1f);
        float expand = wave * wave * (3f - 2f * wave);
        float baseAlpha = 190f - 78f * expand;
        using (var basePen = new Pen(Color.FromArgb((int)baseAlpha, _chipDot), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(basePen, startX, cy, endX, cy);
        if (expand > .002f)
        {
            EnsureWirePens(_chipDot);
            float[] lane = { -1.1f, 0f, 1.1f };
            float[] phase = { 0f, .8f, 1.6f };
            float amplitude = 3.8f * (.55f + .45f * _flowEnergy) * expand;
            float laneGap = 2.3f;
            float span = endX - startX;
            const int samples = 33;
            for (int i = 0; i < _wirePens.Length; i++)
            {
                var points = new PointF[samples];
                for (int s = 0; s < samples; s++)
                {
                    float t = s / (float)(samples - 1);
                    float envelope = (float)Math.Pow(Math.Sin(Math.PI * t), .85);
                    float ripple = (float)Math.Sin(t * Math.PI * 4.4f - _flowPhase * 1.9f + phase[i]);
                    float y = cy + envelope * (ripple * amplitude + lane[i] * laneGap * expand);
                    points[s] = new PointF(startX + span * t, y);
                }
                using var wirePath = new GraphicsPath();
                wirePath.AddCurve(points, .5f);
                g.DrawPath(_wirePens[i], wirePath);
            }
        }

        // 左侧手机：圆角机身、内屏柔和色块、顶部听筒短线、底部一条小横线；全为矢量轮廓，不依赖图片资源。
        var phone = new RectangleF(phoneX - 16f, cy - 25f, 32f, 50f);
        using var phonePath = UiPaint.Round(phone, 9f);
        using (var phoneFill = new SolidBrush(Color.FromArgb(224, 255, 252, 243))) g.FillPath(phoneFill, phonePath);
        using (var iconPen = new Pen(wireColor, 3.05f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawPath(iconPen, phonePath);
        using (var screen = UiPaint.Round(new RectangleF(phoneX - 10.5f, cy - 18f, 21f, 30f), 4f))
        using (var screenBrush = new SolidBrush(Color.FromArgb(58, pal.Glow))) g.FillPath(screenBrush, screen);
        using (var detail = new Pen(wireColor, 2.25f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(detail, phoneX - 3.5f, phone.Y + 4.8f, phoneX + 3.5f, phone.Y + 4.8f);
            g.DrawLine(detail, phoneX - 3.5f, phone.Bottom - 4.8f, phoneX + 3.5f, phone.Bottom - 4.8f);
        }

        // 右侧笔记本电脑：圆角屏幕、内层淡色玻璃、下方一条圆头底座线；屏幕左边框恰是直线/波浪的汇聚终点。
        var screenRect = new RectangleF(laptopX - 25f, cy - 30f, 50f, 35f);
        using var lid = UiPaint.Round(screenRect, 6.5f);
        using (var lidFill = new SolidBrush(Color.FromArgb(224, 255, 252, 243))) g.FillPath(lidFill, lid);
        using (var laptopPen = new Pen(wireColor, 3.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawPath(laptopPen, lid);
            g.DrawLine(laptopPen, laptopX - 32f, cy + 11f, laptopX + 32f, cy + 11f);
        }
        using (var glass = UiPaint.Round(new RectangleF(laptopX - 19.5f, cy - 24.5f, 39f, 24f), 3f))
        using (var glassBrush = new SolidBrush(Color.FromArgb(48, pal.Glow))) g.FillPath(glassBrush, glass);
        using (var baseDetail = new Pen(wireColor, 2.15f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(baseDetail, laptopX - 8f, cy + 11f, laptopX + 8f, cy + 11f);
    }

    /// <summary>
    /// 缓存绕直线的三条同色圆头波浪画笔；只在状态颜色变化时释放重建，避免55ms一帧反复分配 GDI Pen。
    /// 颜色统一复用右上状态胶囊的圆点色，窗口 Dispose 负责最终释放。
    /// </summary>
    private void EnsureWirePens(Color color)
    {
        if (_wirePens.Length == 3 && _wireColor == color) return;
        foreach (var p in _wirePens) p.Dispose();
        _wirePens = new Pen[3];
        for (int i = 0; i < 3; i++)
            _wirePens[i] = new Pen(color, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        _wireColor = color;
    }

    /// <summary>
    /// 舞台下方两张信息卡和页脚。左卡为实时电平（宽=主区-右卡294-间距18，高139），右卡固定294×139：
    /// 左卡显示 _levelText、dBFS 数值（-60以下/无信号为横线）与24段电量条；亮段按 _meterLevel 阈值点亮并渐变绿。
    /// 右卡显示“最后去哪里”：圆角扬声器图标、输出/等待标题、三行以内说明。页脚固定距窗口底32，隐私锁与说明整体靠主区右下角对齐。
    /// 所有子块坐标在这里硬编码为逻辑像素；更换卡片尺寸时，左卡内文字/24段与右卡图标/文字都需重排。
    /// </summary>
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
        const string footerText = "只在本机处理 · 不录音、不上传";
        float footerTextW = g.MeasureString(footerText, _fFooter, 1000, StringFormat.GenericTypographic).Width;
        float footerX = x + mainW - 19f - footerTextW;
        using (var lockPen = new Pen(Color.FromArgb(104, 139, 131), 1.45f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            using var lockBody = UiPaint.Round(new RectangleF(footerX + 1f, footerY + 6.5f, 10f, 8f), 2.1f);
            g.FillPath(lockPen.Brush, lockBody);
            g.DrawArc(lockPen, footerX + 2.6f, footerY + 1.7f, 6.8f, 10f, 185, 170);
        }
        DrawText(g, footerText, _fFooter, Color.FromArgb(104, 139, 131), footerX + 19f, footerY + 1f);
    }

    /// <summary>
    /// 输出卡里的扬声器小图标：在44×44逻辑方框中用填充多边形画喇叭本体，两条圆弧画声波；大小随同卡片固定，改尺寸需同步坐标。
    /// </summary>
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

    /// <summary>自绘文字的基本单行画法：逻辑坐标左上角、GenericTypographic 无多余行距；空串直接跳过，不负责换行或省略。</summary>
    private static void DrawText(Graphics g, string? text, Font font, Color color, float x, float y)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var b = new SolidBrush(color);
        g.DrawString(text, font, b, x, y, StringFormat.GenericTypographic);
    }

    /// <summary>在给定逻辑矩形内垂直居中、不换行的文字画法，用于右上状态胶囊和舞台徽章；align 只控水平方向。</summary>
    private static void DrawTextCentered(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment align)
    {
        using var b = new SolidBrush(color);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, b, rect, sf);
    }

    /// <summary>在逻辑矩形内顶部对齐、不换行，仅按 align 左/中/右排列；用于舞台右下小标和主区右下口号。</summary>
    private static void DrawTextAligned(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment align)
    {
        using var b = new SolidBrush(color);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Near, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, b, rect, sf);
    }

    /// <summary>
    /// 窗口生命周期结束时的资源清单：停并释放动画计时器、释放三条复用波浪笔、注销服务/更新器事件，再释放全部持有的字体
    /// （包括 UpdateOutputCard 动态重建的 _fOutputTitle）。真实子控件由 WinForms Controls 正常释放；窗口不拥有 _service/_updater。
    /// 后续重设计新增 Bitmap、Brush、Path 缓存时也应加到这里，避免改图标或换肤后泄漏 GDI 句柄。
    /// </summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animTimer.Stop();
            _animTimer.Dispose();
            foreach (var p in _wirePens) { try { p.Dispose(); } catch { } }
            _service.DevicesChanged -= OnDevicesChanged;
            _service.StatusChanged -= OnStatusChanged;
            _updater.StatusChanged -= OnUpdateStatusChanged;
            Font[] fonts = { _fBrand, _fSlogan, _fRailLabel, _fRailHint, _fHeadline, _fDetail, _fEyebrow, _fChip, _fCardCaption, _fLevel, _fDb, _fUnit, _fOutputCaption, _fFooter, _fUpdateText, _fTagline, _fOutputTitle };
            foreach (var f in fonts) { try { f.Dispose(); } catch { } }
        }
        base.Dispose(disposing);
    }
}
