using System.Drawing;
using licinm.Models;

namespace licinm.Services;

/// <summary>
/// 系统托盘图标与右键菜单。只负责显示和把点击翻译成事件，实际操作（打开窗口、接管/交还、退出）由 App.xaml.cs 在 UI 线程处理。
/// 图标不是另存一套图片：从当前 Lisrain.exe 内嵌的 ApplicationIcon 提取（Assets/Lisrain.ico），提取失败退回系统通用图标；
/// 右键菜单是原生 WinForms ContextMenuStrip，保持系统主题，不像主窗口和下拉设备列表那样由 GDI+ 全面自绘。
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _toggleItem;
    private Icon? _icon;
    private bool _disposed;

    public TrayIcon()
    {
        // 取 EXE 内嵌图标并 Clone 成独立实例，由本类在 Dispose 时释放；提取失败则使用系统应用图标。
        _icon = null;
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var extracted = Icon.ExtractAssociatedIcon(path);
                if (extracted != null) _icon = (Icon)extracted.Clone();
            }
        }
        catch (Exception ex)
        {
            Log.Write("Tray icon extraction failed: " + ex.Message);
        }

        // 托盘菜单：打开（粗体默认项）、接管/交还切换、打开日志、退出；窗口侧栏是品牌显示和卸载入口。
        _menu = new ContextMenuStrip
        {
            Font = new Font("Microsoft YaHei UI", 9.5f),
            ShowImageMargin = false,
            Padding = new Padding(3, 4, 3, 4)
        };

        var showItem = new ToolStripMenuItem("打开 Lisrain") { Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
        showItem.Click += (_, _) => ShowRequested?.Invoke();
        _toggleItem = new ToolStripMenuItem("接管手机音频");
        _toggleItem.Click += (_, _) => ToggleRequested?.Invoke();
        var logItem = new ToolStripMenuItem("打开运行日志");
        logItem.Click += (_, _) => LogRequested?.Invoke();
        var exitItem = new ToolStripMenuItem("退出 Lisrain");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _menu.Items.Add(showItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_toggleItem);
        _menu.Items.Add(logItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon ?? SystemIcons.Application,
            Text = "Lisrain",
            ContextMenuStrip = _menu,
            Visible = true
        };
        // 托盘左键双击等同“打开 Lisrain”；单击不重写窗口，主窗口是否显示/隐藏及接管动作都由 App 决定。
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    // App 订阅这些事件后 PostToUi，把托盘线程/消息回调统一排队到 UI 线程；这里不直接改窗体或播放服务。
    public event Action? ShowRequested;
    public event Action? ToggleRequested;
    public event Action? LogRequested;
    public event Action? ExitRequested;

    /// <summary>
    /// 刷新托盘悬停文字和切换项：不弹气泡、不写系统通知。工具提示先看“亲手交还锁”再取状态 Headline，
    /// NotifyIcon.Text 上限63字符左右，这里超过62就截为61字符加省略号；真正状态详情仍在主窗口显示。
    /// 菜单“接管/交还”是否可用由 status.Engaged || canTakeOver 决定。
    /// </summary>
    public void UpdateStatus(LinkStatus status, bool canTakeOver, bool manualHandbackLocked)
    {
        if (_disposed) return;
        _toggleItem.Text = status.Engaged ? "交还手机声音" : "接管手机音频";
        _toggleItem.Enabled = status.Engaged || canTakeOver;
        string tip = manualHandbackLocked && !status.Engaged ? "Lisrain · 已交还 · 等你再次接管" : "Lisrain · " + status.Headline;
        if (tip.Length > 62) tip = tip[..61] + "…";
        _notifyIcon.Text = tip;
    }

    // 先隐藏再释放 NotifyIcon 避免残留幽灵托盘图标，然后依次释放菜单与自有 Icon；重复 Dispose 安全。
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _notifyIcon.Visible = false; } catch { }
        try { _notifyIcon.Dispose(); } catch { }
        try { _menu.Dispose(); } catch { }
        try { _icon?.Dispose(); } catch { }
    }
}
