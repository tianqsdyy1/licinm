using System.Threading;
using System.Windows.Forms;
using licinm.Models;
using licinm.Services;
using LinkState = licinm.Models.LinkState;

namespace licinm;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
#if LICINM_TESTING
        if (args.Length == 1 && args[0] == "--test-launch-uninstall")
            return Uninstaller.TryLaunch(out _) ? 0 : 4;
#endif
        int? uninstallExit = Uninstaller.RunIfRequested(args);
        if (uninstallExit.HasValue) return uninstallExit.Value;
        int? helperExit = UpdateInstaller.RunApplyIfRequested(args);
        if (helperExit.HasValue) return helperExit.Value;
        using var startupTrim = WorkingSetTrim.BeginStartupGuard();
        ApplicationConfiguration.Initialize();
        using var context = new LicinmContext(args);
        if (context.ShouldRun) Application.Run(context);
        return 0;
    }
}

public sealed class LicinmContext : ApplicationContext
{
#if LICINM_TESTING
    private const string InstanceMutexName = @"Local\licinm.AudioBridge.SingleInstance.test";
    private const string ShowEventName = @"Local\licinm.AudioBridge.Show.test";
#else
    private const string InstanceMutexName = @"Local\licinm.AudioBridge.SingleInstance.v1";
    private const string ShowEventName = @"Local\licinm.AudioBridge.Show.v1";
#endif

    private readonly Control _uiAnchor;
    private readonly SynchronizationContext _uiContext;
    private PlaybackService? _service;
    private AppSettings _settings = new();
    private MainWindow? _window;
    private TrayIcon? _tray;
    private UpdateService? _updater;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showRegistration;
    private bool _ownsMutex;
    private bool _exiting;
    private LinkState? _lastNotifiedState;

    public bool ShouldRun { get; }

    public LicinmContext(string[] args)
    {
        bool startHidden = args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        _uiAnchor = new Control();
        _ = _uiAnchor.Handle;
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(_uiContext);
        try
        {
            _instanceMutex = new Mutex(true, InstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                SignalExistingInstance();
                _instanceMutex.Dispose();
                _instanceMutex = null;
                return;
            }
            _ownsMutex = true;
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            _showRegistration = ThreadPool.RegisterWaitForSingleObject(_showEvent, OnShowSignal, null, Timeout.Infinite, false);
        }
        catch (Exception ex)
        {
            Log.Write("Single-instance setup was skipped: " + ex.Message);
        }

        try
        {
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Unhandled domain exception: " + e.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("Unobserved task exception: " + e.Exception); e.SetObserved(); };
            _settings = SettingsStore.Load();
            _service = new PlaybackService(_uiContext) { AutoRepairSilence = _settings.AutoRepairSilence };
            _updater = new UpdateService(_settings);
            _window = new MainWindow(_service, _settings, _updater);
            _tray = new TrayIcon();
            _window.HideToTrayRequested += OnHideToTrayNotice;
            _window.ExitRequested += BeginExit;
            _service.StatusChanged += OnPlaybackStatusChanged;
            _service.DevicesChanged += OnPlaybackDevicesChanged;
            _updater.StatusChanged += OnUpdateStatusChanged;
            _updater.RestartRequested += OnUpdateRestartRequested;
            _tray.ShowRequested += () => PostToUi(ShowMainWindow);
            _tray.ToggleRequested += () => PostToUi(() => _ = ToggleFromTrayAsync());
            _tray.LogRequested += () => PostToUi(OpenLogsFromTray);
            _tray.UninstallRequested += () => PostToUi(ConfirmUninstall);
            _tray.ExitRequested += () => PostToUi(BeginExit);
            ShouldRun = true;
            Log.Write(startHidden ? "Started quietly in the tray." : "Started with the main window.");
            UpdateTrayState(_service.Current);
            _updater.Start();
            _ = InitializeAsync(startHidden);
        }
        catch (Exception ex)
        {
            Log.Write("Fatal startup error: " + ex);
            MessageBox.Show("licinm 没有成功启动。\n\n" + ex.Message + "\n\n运行日志：" + Log.FilePath, "licinm", MessageBoxButtons.OK, MessageBoxIcon.Error);
            BeginExit();
        }
    }

    private async Task InitializeAsync(bool startHidden)
    {
        try
        {
            if (_window == null) return;
            if (startHidden)
            {
                await _window.EnsureInitializedAsync();
            }
            else
            {
                ShowMainWindow();
            }
            _ = MaintainFootprintAsync();
        }
        catch (Exception ex)
        {
            Log.Write("Fatal startup error: " + ex);
            BeginExit();
        }
    }

    private async Task MaintainFootprintAsync()
    {
        try
        {
            await Task.Yield();
            while (!_exiting)
            {
                bool trimmed = WorkingSetTrim.TrimNow();
                if (!_footprintLogged)
                {
                    _footprintLogged = true;
                    Log.Write(trimmed ? "Working-set maintenance active." : "Working-set maintenance unavailable.");
                }
                await Task.Delay(3000);
            }
        }
        catch (Exception ex)
        {
            Log.Write("Working-set maintenance stopped: " + ex.Message);
        }
    }

    private bool _footprintLogged;

    private void PostToUi(Action action)
    {
        if (_exiting) return;
        try
        {
            _uiContext.Post(_ =>
            {
                if (_exiting) return;
                try { action(); }
                catch (Exception ex) { HandleUiException(ex); }
            }, null);
        }
        catch (Exception ex)
        {
            Log.Write("UI dispatch failed: " + ex.Message);
        }
    }

    private static void SignalExistingInstance()
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            try
            {
                using var handle = EventWaitHandle.OpenExisting(ShowEventName);
                handle.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(60);
            }
            catch (Exception ex)
            {
                Log.Write("Could not reach the running instance: " + ex.Message);
                return;
            }
        }
    }

    private void OnShowSignal(object? state, bool timedOut)
    {
        if (timedOut) return;
        PostToUi(ShowMainWindow);
    }

    private void ShowMainWindow()
    {
        if (_exiting || _window == null) return;
        _window.ShowMainWindow();
    }

    private async Task ToggleFromTrayAsync()
    {
        if (_exiting || _service == null || _window == null) return;
        try
        {
            if (_service.Engaged)
            {
                Log.Write("Tray requested returning audio to the phone.");
                _service.Release("用户从托盘交还手机声音");
                return;
            }
            if (_service.Devices.Count == 0) await _service.RefreshDevicesAsync();
            if (_service.Devices.Count == 0)
            {
                ShowMainWindow();
                _tray?.ShowNotice("还没有可接管的手机", "请确认手机蓝牙已打开，并且已经和这台电脑配对过。");
                return;
            }
            var pick = _service.Devices.FirstOrDefault(d => string.Equals(d.Id, _settings.LastDeviceId, StringComparison.OrdinalIgnoreCase)) ?? _service.Devices[0];
            Log.Write("Tray requested takeover for " + pick.Name + ".");
            await _window.BeginTakeOverAsync(pick);
        }
        catch (Exception ex)
        {
            Log.Write("Tray toggle failed: " + ex);
        }
    }

    private void OpenLogsFromTray()
    {
        try { Log.OpenFolder(); }
        catch (Exception ex)
        {
            Log.Write("Open log folder failed: " + ex.Message);
            ShowMainWindow();
        }
    }

    /// <summary>卸载会删除程序、设置和日志，必须先得到用户的明确确认，再启动独立的清理助手。</summary>
    private void ConfirmUninstall()
    {
        if (_exiting) return;
        var answer = MessageBox.Show(
            "卸载 licinm 前请确认：\n\n" +
            "• 程序会先交还正在接管的手机声音，然后彻底退出。\n" +
            "• 会删除当前这个 licinm.exe，以及旁边的 licinm.exe.sha256、更新备份残留。\n" +
            "• 会移除「随电脑启动」登记。\n" +
            "• 会删除本机的设置、已记住的设备、诊断日志和更新缓存，删除后无法恢复。\n\n" +
            "如果只是想升级或暂时退出，请点「否」。",
            "卸载 licinm — 无法撤销", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        if (!Uninstaller.TryLaunch(out string error))
        {
            Log.Write("Uninstall could not start: " + error);
            MessageBox.Show("无法开始自动卸载：\n\n" + error, "licinm 卸载", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Log.Write("Uninstall: cleanup helper launched; exiting the current process.");
        BeginExit();
    }

    private void OnHideToTrayNotice()
    {
        if (_exiting || _tray == null) return;
        _tray.ShowNotice("licinm 还在听候", "声音通道按当前状态继续工作。双击托盘里的 licinm，就能随时打开。");
    }

    private void OnPlaybackDevicesChanged()
    {
        if (_exiting || _service == null) return;
        var status = _service.Current;
        PostToUi(() => UpdateTrayState(status));
    }

    private void OnPlaybackStatusChanged(LinkStatus status)
    {
        if (_exiting) return;
        PostToUi(() => HandlePlaybackStatus(status));
    }

    private void HandlePlaybackStatus(LinkStatus status)
    {
        UpdateTrayState(status);
        if (_window == null || _window.Visible || _lastNotifiedState == status.State)
        {
            _lastNotifiedState = status.State;
            return;
        }
        if (status.State == LinkState.NeedsAttention)
        {
            string title = status.LoopbackMuted ? "电脑端的 licinm 被静音了" : "连上了，但耳机里还没有声音";
            _tray?.ShowNotice(title, status.Detail);
        }
        else if (status.State == LinkState.Cooldown)
        {
            _tray?.ShowNotice("licinm 先替你守着", status.Detail);
        }
        _lastNotifiedState = status.State;
    }

    private void UpdateTrayState(LinkStatus status)
    {
        if (_tray == null || _service == null) return;
        bool available = _service.Engaged || _service.Devices.Count > 0 || status.Engaged;
        _tray.UpdateStatus(status, available, _service.ManualHandbackLocked);
    }

    private void OnUpdateStatusChanged(UpdateStatus status)
    {
        if (_exiting) return;
        PostToUi(() => HandleUpdateStatus(status));
    }

    private void HandleUpdateStatus(UpdateStatus status)
    {
        if (_exiting || _window == null) return;
        if (!_window.Visible && status.Phase == UpdatePhase.Available && !_settings.AutoUpdate)
            _tray?.ShowNotice("发现 licinm 新版本", status.Message + "。打开托盘里的 licinm 即可安装。");
    }

    private void OnUpdateRestartRequested(string downloadedExe)
    {
        if (_exiting) return;
        PostToUi(() =>
        {
            if (_exiting || _window == null) return;
            bool restartHidden = !_window.Visible || _window.WindowState == FormWindowState.Minimized;
            if (!UpdateInstaller.TryLaunch(downloadedExe, restartHidden, out string error))
            {
                _updater?.ReportRestartFailure(error);
                return;
            }
            Log.Write("Updater: exiting the current version to finish the update.");
            _settings.LastUpdateCheckUtc = DateTimeOffset.UtcNow;
            SettingsStore.Save(_settings);
            BeginExit();
        });
    }

    private void HandleUiException(Exception ex)
    {
        Log.Write("Unhandled UI exception: " + ex);
        if (_exiting) return;
        try
        {
            ShowMainWindow();
            MessageBox.Show(_window!, "刚才遇到了一点意外，但 licinm 仍会尽量保持运行。\n\n已记录详细信息到运行日志。", "licinm", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch { }
    }

    private void OnThreadException(object sender, ThreadExceptionEventArgs e) => HandleUiException(e.Exception);

    private void BeginExit()
    {
        if (_exiting) return;
        _exiting = true;
        Log.Write("Exit requested.");
        if (_updater != null)
        {
            _updater.StatusChanged -= OnUpdateStatusChanged;
            _updater.RestartRequested -= OnUpdateRestartRequested;
            try { _updater.Dispose(); } catch { }
        }
        _updater = null;
        try { _tray?.Dispose(); } catch { }
        _tray = null;
        try
        {
            if (_window != null)
            {
                _window.AllowClose();
                _window.Hide();
            }
        }
        catch { }
        try
        {
            if (_service != null)
            {
                _service.StatusChanged -= OnPlaybackStatusChanged;
                _service.DevicesChanged -= OnPlaybackDevicesChanged;
                _service.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Write("Shutdown cleanup warning: " + ex.Message);
        }
        try { _showRegistration?.Unregister(null); } catch { }
        try { _showEvent?.Dispose(); } catch { }
        _showEvent = null;
        if (_ownsMutex && _instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
        }
        try { _instanceMutex?.Dispose(); } catch { }
        _instanceMutex = null;
        _ownsMutex = false;
        Log.Write("licinm stopped.");
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _window?.Dispose(); } catch { }
            try { _uiAnchor.Dispose(); } catch { }
        }
        base.Dispose(disposing);
    }
}
