using System.Drawing;
using licinm.Models;

namespace licinm.Services;

public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _toggleItem;
    private Icon? _icon;
    private bool _disposed;

    public TrayIcon()
    {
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

        _menu = new ContextMenuStrip
        {
            Font = new Font("Microsoft YaHei UI", 9.5f),
            ShowImageMargin = false,
            Padding = new Padding(3, 4, 3, 4)
        };

        var showItem = new ToolStripMenuItem("打开 licinm") { Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
        showItem.Click += (_, _) => ShowRequested?.Invoke();
        _toggleItem = new ToolStripMenuItem("接管手机音频");
        _toggleItem.Click += (_, _) => ToggleRequested?.Invoke();
        var logItem = new ToolStripMenuItem("打开运行日志");
        logItem.Click += (_, _) => LogRequested?.Invoke();
        var uninstallItem = new ToolStripMenuItem("卸载 licinm…");
        uninstallItem.Click += (_, _) => UninstallRequested?.Invoke();
        var exitItem = new ToolStripMenuItem("退出 licinm");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _menu.Items.Add(showItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_toggleItem);
        _menu.Items.Add(logItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(uninstallItem);
        _menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon ?? SystemIcons.Application,
            Text = "licinm",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();
        _notifyIcon.BalloonTipClicked += (_, _) => ShowRequested?.Invoke();
        _notifyIcon.BalloonTipClosed += (_, _) => { };
    }

    public event Action? ShowRequested;
    public event Action? ToggleRequested;
    public event Action? LogRequested;
    public event Action? UninstallRequested;
    public event Action? ExitRequested;

    public void UpdateStatus(LinkStatus status, bool canTakeOver, bool manualHandbackLocked)
    {
        if (_disposed) return;
        _toggleItem.Text = status.Engaged ? "交还手机声音" : "接管手机音频";
        _toggleItem.Enabled = status.Engaged || canTakeOver;
        string tip = manualHandbackLocked && !status.Engaged ? "licinm · 已交还 · 等你再次接管" : "licinm · " + status.Headline;
        if (tip.Length > 62) tip = tip[..61] + "…";
        _notifyIcon.Text = tip;
    }

    public void ShowNotice(string title, string text)
    {
        if (_disposed) return;
        try
        {
            _notifyIcon.ShowBalloonTip(2600, title, text, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log.Write("Tray notice failed: " + ex.Message);
        }
    }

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
