using System.Windows;
using System.Windows.Threading;
using licinm.Models;
using licinm.Services;
using LinkState = licinm.Models.LinkState;

namespace licinm;

public partial class App : System.Windows.Application
{
    private const string InstanceMutexName = @"Local\licinm.AudioBridge.SingleInstance.v1";
    private const string ShowEventName = @"Local\licinm.AudioBridge.Show.v1";

    private Dispatcher _dispatcher = null!;
    private PlaybackService? _service;
    private AppSettings _settings = new();
    private MainWindow? _window;
    private TrayIcon? _tray;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showRegistration;
    private bool _ownsMutex;
    private bool _exiting;
    private LinkState? _lastNotifiedState;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool startHidden = e.Args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        try
        {
            _instanceMutex = new Mutex(true, InstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                SignalExistingInstance();
                _instanceMutex.Dispose();
                _instanceMutex = null;
                Shutdown();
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
            _dispatcher = Dispatcher;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Write("Unhandled domain exception: " + args.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (_, args) => { Log.Write("Unobserved task exception: " + args.Exception); args.SetObserved(); };

            _settings = SettingsStore.Load();
            _service = new PlaybackService(_dispatcher) { AutoRepairSilence = _settings.AutoRepairSilence };
            _window = new MainWindow(_service, _settings);
            _tray = new TrayIcon();

            _window.HideToTrayRequested += OnHideToTrayNotice;
            _window.ExitRequested += BeginExit;
            _service.StatusChanged += OnPlaybackStatusChanged;
            _service.DevicesChanged += OnPlaybackDevicesChanged;

            _tray.ShowRequested += () => _dispatcher.BeginInvoke(ShowMainWindow);
            _tray.ToggleRequested += () => _dispatcher.BeginInvoke(async () => await ToggleFromTrayAsync());
            _tray.LogRequested += () => _dispatcher.BeginInvoke(OpenLogsFromTray);
            _tray.ExitRequested += () => _dispatcher.BeginInvoke(BeginExit);

            Log.Write(startHidden ? "Started quietly in the tray." : "Started with the main window.");
            UpdateTrayState(_service.Current);
            if (startHidden)
            {
                await _window.EnsureInitializedAsync();
            }
            else
            {
                _window.Show();
                _window.Activate();
            }
        }
        catch (Exception ex)
        {
            Log.Write("Fatal startup error: " + ex);
            System.Windows.MessageBox.Show("licinm 没有成功启动。\n\n" + ex.Message + "\n\n运行日志：" + Log.FilePath, "licinm", MessageBoxButton.OK, MessageBoxImage.Error);
            BeginExit();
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
        if (timedOut || _exiting) return;
        try
        {
            _dispatcher.BeginInvoke(ShowMainWindow);
        }
        catch (Exception ex)
        {
            Log.Write("Show signal failed: " + ex.Message);
        }
    }

    private void ShowMainWindow()
    {
        if (_exiting || _window == null) return;
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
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

    private void OnHideToTrayNotice()
    {
        if (_exiting || _tray == null) return;
        _tray.ShowNotice("licinm 还在听候", "声音通道按当前状态继续工作。双击托盘里的 licinm，就能随时打开。");
    }

    private void OnPlaybackDevicesChanged()
    {
        if (_exiting || _service == null) return;
        _dispatcher.BeginInvoke(() => UpdateTrayState(_service.Current));
    }

    private void OnPlaybackStatusChanged(LinkStatus status)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return;
        _dispatcher.BeginInvoke(() => HandlePlaybackStatus(status));
    }

    private void HandlePlaybackStatus(LinkStatus status)
    {
        if (_exiting) return;
        UpdateTrayState(status);
        if (_window == null || _window.IsVisible || _lastNotifiedState == status.State)
        {
            _lastNotifiedState = status.State;
            return;
        }
        if (status.State == LinkState.NeedsAttention)
        {
            string title = status.LoopbackMuted ? "电脑端的 licinm 被静音了" : "licinm 在等你听一眼";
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
        bool available = _service.Engaged || _service.Devices.Count > 0 || _service.Current.Engaged;
        _tray.UpdateStatus(status, available, _service.ManualHandbackLocked);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Write("Unhandled UI exception: " + e.Exception);
        e.Handled = true;
        if (_exiting) return;
        try
        {
            ShowMainWindow();
            System.Windows.MessageBox.Show(_window, "刚才遇到了一点意外，但 licinm 仍会尽量保持运行。\n\n已记录详细信息到运行日志。", "licinm", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch
        {
            // Keep the dispatcher alive even if the recovery UI itself fails.
        }
    }

    private async void BeginExit()
    {
        if (_exiting) return;
        _exiting = true;
        Log.Write("Exit requested.");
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
        await Task.Yield();
        Shutdown();
    }
}
