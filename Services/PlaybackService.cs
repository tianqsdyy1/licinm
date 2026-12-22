using System.Runtime.InteropServices;
using System.Windows.Threading;
using licinm.Models;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using LinkState = licinm.Models.LinkState;

namespace licinm.Services;

public sealed class PlaybackService : IDisposable
{
    private const int MaxRecoveryAttempts = 6;
    private const int MaxSilenceRepairs = 2;
    private const double PostAudioSilenceSeconds = 20.0;
    private const float AudibleThreshold = 0.0004f;
    private const double ClosedDebounceSeconds = 1.2;
    private const double StableSessionSeconds = 60;
    private const int MuteRepairMilliseconds = 650;
    private static readonly int[] RetryDelaysSeconds = [2, 4, 8, 15, 30, 45];

    private readonly Dispatcher _dispatcher;
    private readonly AudioEndpointObserver _audio = new();
    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _retryTimer;
    private readonly DispatcherTimer _watcherTimer;
    private readonly DispatcherTimer _returnTimer;
    private readonly ReturnWatchPolicy _returnWatch = new();
    private readonly Dictionary<string, DeviceItem> _deviceMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DeviceItem> _devices = [];

    private DeviceWatcher? _watcher;
    private AudioPlaybackConnection? _connection;
    private bool _disposed;
    private bool _engaged;
    private bool _waitingForReturn;
    private bool _manualHandbackLocked;
    private int _epoch;
    private string? _targetId;
    private string? _targetName;

    private LinkState _state = LinkState.Released;
    private string _headline = "把手机的声音，接到电脑";
    private string _detail = "需要时点一下「接管手机音频」。licinm 不会在后台偷偷占用你的手机声音。";
    private float _peak;
    private float _smoothedPeak;
    private bool _transportOpen;
    private bool _loopbackMuted;
    private string? _outputName;

    private DateTime? _openedAt;
    private DateTime? _lastAudibleAt;
    private DateTime? _lastRepairAttemptAt;
    private DateTime? _closedDetectedAt;
    private DateTime? _retryAt;
    private bool _hadAudio;
    private bool _repairInProgress;
    private bool _weMuted;
    private int _consecutiveRecoveryFailures;
    private int _shortSessionCloses;
    private int _silenceRepairCount;

    public PlaybackService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _tickTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(200) };
        _tickTimer.Tick += OnTick;
        _retryTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _retryTimer.Tick += OnRetryTick;
        _watcherTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromSeconds(2) };
        _watcherTimer.Tick += OnWatcherRestartTick;
        _returnTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _returnTimer.Tick += OnReturnWatchTick;
        Current = new LinkStatus(_state, _headline, _detail, 0, false, false, false, null, DateTimeOffset.Now);
        StartWatcher();
        Log.Write("licinm playback service created.");
    }

    public event Action? DevicesChanged;
    public event Action<LinkStatus>? StatusChanged;
    public IReadOnlyList<DeviceItem> Devices => _devices;
    public LinkStatus Current { get; private set; }
    public bool Engaged => _engaged;
    public bool WaitingForReturn => _waitingForReturn;
    public bool ManualHandbackLocked => _manualHandbackLocked;
    public bool AutoRepairSilence { get; set; } = true;
    public string? TargetId => _targetId;
    public string? TargetName => _targetName;

    private void StartWatcher()
    {
        try
        {
            var watcher = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector());
            watcher.Added += OnDeviceAdded;
            watcher.Updated += OnDeviceUpdated;
            watcher.Removed += OnDeviceRemoved;
            watcher.Stopped += OnWatcherStopped;
            _watcher = watcher;
            watcher.Start();
            Log.Write("Bluetooth audio receiver watcher started.");
        }
        catch (Exception ex)
        {
            Log.Write("Watcher start failed: " + ex);
            ScheduleWatcherRestart();
        }
    }

    private void OnDeviceAdded(DeviceWatcher sender, DeviceInformation device)
    {
        var id = device.Id;
        var name = string.IsNullOrWhiteSpace(device.Name) ? "未命名蓝牙设备" : device.Name;
        Enqueue(() =>
        {
            if (_disposed || id == null) return;
            UpsertDevice(id, name);
        });
    }

    private void OnDeviceUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        var id = update.Id;
        Enqueue(() =>
        {
            if (_disposed || id == null) return;
            if (_deviceMap.TryGetValue(id, out var existing))
            {
                _devices.Remove(existing);
                _devices.Add(existing);
                DevicesChanged?.Invoke();
            }
        });
    }

    private void OnDeviceRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        var id = update.Id;
        Enqueue(() =>
        {
            if (_disposed || id == null) return;
            if (_deviceMap.Remove(id, out var removed))
            {
                _devices.Remove(removed);
                Log.Write($"Receiver removed from roster: {removed.Name}");
                DevicesChanged?.Invoke();
            }
            if (_engaged && string.Equals(id, _targetId, StringComparison.OrdinalIgnoreCase) && _connection != null && _openedAt.HasValue)
                HandleUnexpectedClose("system reported the phone receiver was removed", "手机已离开蓝牙范围");
        });
    }

    private void OnWatcherStopped(DeviceWatcher sender, object args)
    {
        if (_disposed) return;
        Log.Write("Receiver watcher stopped unexpectedly.");
        Enqueue(ScheduleWatcherRestart);
    }

    private void ScheduleWatcherRestart()
    {
        if (_disposed) return;
        _watcherTimer.Stop();
        _watcherTimer.Start();
    }

    private void OnWatcherRestartTick(object? sender, EventArgs e)
    {
        _watcherTimer.Stop();
        if (_disposed) return;
        var old = _watcher;
        if (old != null)
        {
            try { old.Added -= OnDeviceAdded; old.Updated -= OnDeviceUpdated; old.Removed -= OnDeviceRemoved; old.Stopped -= OnWatcherStopped; } catch { }
            _watcher = null;
        }
        StartWatcher();
        _ = RefreshDevicesAsync();
    }

    private void UpsertDevice(string id, string name)
    {
        if (_deviceMap.TryGetValue(id, out var existing))
        {
            if (existing.Name == name) return;
            _devices.Remove(existing);
        }
        var item = new DeviceItem(id, name);
        _deviceMap[id] = item;
        _devices.Add(item);
        _devices.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        Log.Write($"Audio receiver available: {name}");
        DevicesChanged?.Invoke();
    }

    public async Task RefreshDevicesAsync()
    {
        if (_disposed) return;
        try
        {
            var found = await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector());
            if (_disposed) return;
            var fresh = found
                .Where(d => !string.IsNullOrEmpty(d.Id))
                .Select(d => new DeviceItem(d.Id, string.IsNullOrWhiteSpace(d.Name) ? "未命名蓝牙设备" : d.Name))
                .GroupBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            _deviceMap.Clear();
            _devices.Clear();
            foreach (var item in fresh)
            {
                _deviceMap[item.Id] = item;
                _devices.Add(item);
            }
            Log.Write($"Receiver roster refreshed: {_devices.Count} available.");
            DevicesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Write("Receiver refresh failed: " + ex.Message);
        }
    }

    private void Enqueue(Action action)
    {
        if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return;
        try
        {
            _dispatcher.InvokeAsync(action);
        }
        catch (Exception ex)
        {
            Log.Write("UI dispatch failed: " + ex.Message);
        }
    }

    public async Task TakeOverAsync(DeviceItem device, bool userRequested = true)
    {
        if (_disposed || string.IsNullOrWhiteSpace(device.Id)) return;
        if (!userRequested && _manualHandbackLocked)
        {
            Log.Write("Automatic takeover ignored: manual handback lock is active until the user clicks takeover.");
            return;
        }
        if (userRequested && _manualHandbackLocked)
        {
            _manualHandbackLocked = false;
            Log.Write("Manual handback lock cleared by explicit user takeover.");
        }
        _epoch++;
        int epoch = _epoch;
        DisarmReturnWatch();
        RestoreMuteIfNeeded();
        _repairInProgress = false;
        _retryTimer.Stop();
        _retryAt = null;
        DisposeConnection();
        _engaged = true;
        _tickTimer.Start();
        _targetId = device.Id;
        _targetName = device.Name;
        _consecutiveRecoveryFailures = 0;
        _shortSessionCloses = 0;
        _silenceRepairCount = 0;
        _lastRepairAttemptAt = null;
        _closedDetectedAt = null;
        ResetObservation();
        Log.Write($"User requested takeover: {device.Name}");
        await OpenCycleAsync(epoch, false);
    }

    public async Task ReconnectNowAsync(string reason)
    {
        if (_disposed || !_engaged || string.IsNullOrWhiteSpace(_targetId)) return;
        int epoch = ++_epoch;
        RestoreMuteIfNeeded();
        _repairInProgress = false;
        _retryTimer.Stop();
        _retryAt = null;
        DisposeConnection();
        _consecutiveRecoveryFailures = 0;
        _shortSessionCloses = 0;
        _silenceRepairCount = 0;
        _lastRepairAttemptAt = null;
        _closedDetectedAt = null;
        ResetObservation();
        Log.Write("Manual reconnect requested: " + reason);
        await OpenCycleAsync(epoch, true);
    }

    private async Task OpenCycleAsync(int epoch, bool isRetry)
    {
        if (_disposed || !_engaged || _manualHandbackLocked || epoch != _epoch || string.IsNullOrWhiteSpace(_targetId)) return;
        _retryTimer.Stop();
        _retryAt = null;
        RestoreMuteIfNeeded();
        DisposeConnection();
        _closedDetectedAt = null;
        _openedAt = null;
        _hadAudio = false;
        _lastAudibleAt = null;
        _peak = 0;
        _smoothedPeak = 0;

        var name = _targetName ?? "手机";
        if (isRetry)
            SetState(LinkState.Connecting, "正在重新接上手机…", $"正在尝试与「{name}」重新建立音频通道。");
        else
            SetState(LinkState.Connecting, $"正在接管「{name}」的音频…", "正在唤醒电脑的蓝牙音频接收通道，请稍候。");

        AudioPlaybackConnection? connection = null;
        try
        {
            connection = AudioPlaybackConnection.TryCreateFromId(_targetId);
            if (connection == null)
            {
                Log.Write("TryCreateFromId returned null.");
                HandleOpenFailure(epoch, "Windows 没有为这台手机提供可用的音频接收通道。请确认手机已配对、蓝牙已打开，然后重试。");
                return;
            }

            _connection = connection;
            connection.StateChanged += OnConnectionStateChanged;
            Log.Write($"Creating receiver for {name}: StartAsync...");
            await connection.StartAsync();
            if (IsStale(epoch, connection))
            {
                DisposeStale(connection);
                return;
            }
            Log.Write($"StartAsync completed. State={connection.State}. Calling OpenAsync...");

            var result = await connection.OpenAsync();
            if (IsStale(epoch, connection))
            {
                DisposeStale(connection);
                return;
            }

            var status = result.Status;
            Log.Write($"OpenAsync returned {status}; State={connection.State}.");
            if (status == AudioPlaybackConnectionOpenResultStatus.Success || status.ToString().Equals("AlreadyOpen", StringComparison.OrdinalIgnoreCase))
            {
                _openedAt = DateTime.UtcNow;
                _lastAudibleAt = null;
                _lastRepairAttemptAt = null;
                _closedDetectedAt = null;
                _hadAudio = false;
                _silenceRepairCount = 0;
                _peak = 0;
                _smoothedPeak = 0;
                _closedDetectedAt = null;
                SetState(LinkState.WaitingForSound, "已接通，等待声音", "音频通道已经打开。在手机上播放声音，licinm 会把声音送到电脑。");
            }
            else
            {
                HandleOpenFailure(epoch, FriendlyOpenFailure(status));
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Open cycle exception ({ex.GetType().Name}, 0x{ex.HResult:X8}): {ex.Message}");
            if (epoch == _epoch && !_disposed) HandleOpenFailure(epoch, FriendlyException(ex));
            else if (connection != null && !ReferenceEquals(connection, _connection)) DisposeStale(connection);
        }
    }

    private bool IsStale(int epoch, AudioPlaybackConnection connection) =>
        _disposed || !_engaged || _manualHandbackLocked || epoch != _epoch || !ReferenceEquals(connection, _connection);

    private static string FriendlyOpenFailure(AudioPlaybackConnectionOpenResultStatus status)
    {
        return status.ToString() switch
        {
            "DeniedBySystem" or "AccessDenied" => "系统没有允许这次连接。请检查蓝牙设置，或稍后重试。",
            "RequestTimedOut" or "Timeout" => "手机没有及时响应连接请求，可能暂时不在身边或蓝牙正在切换。",
            "UnknownFailure" => "Windows 返回了未知错误，蓝牙链路可能还没有准备好。",
            _ => $"Windows 返回了 {status}，这次连接没有成功。"
        };
    }

    private static string FriendlyException(Exception ex)
    {
        if (ex is UnauthorizedAccessException) return "系统权限不允许使用蓝牙音频接收通道。";
        if (ex is COMException com)
        {
            return com.HResult switch
            {
                unchecked((int)0x80070005) => "系统权限不允许使用蓝牙音频接收通道。",
                unchecked((int)0x8007001F) => "蓝牙设备暂时没有正常工作，请稍后重试。",
                unchecked((int)0x80070002) => "系统找不到这台手机的接收通道，请确认它仍然在线。",
                _ => "蓝牙链路暂时没有准备好，可以稍后再试。"
            };
        }
        return "这次连接没有成功，蓝牙可能正在切换。";
    }

    private void HandleOpenFailure(int epoch, string friendlyMessage)
    {
        if (_disposed || !_engaged || _manualHandbackLocked || epoch != _epoch) return;
        RestoreMuteIfNeeded();
        DisposeConnection();
        ResetObservation();
        _closedDetectedAt = null;
        _consecutiveRecoveryFailures++;
        Log.Write($"Open failure #{_consecutiveRecoveryFailures}: {friendlyMessage}");

        if (_consecutiveRecoveryFailures > MaxRecoveryAttempts)
        {
            EnterCooldown("暂时没接通，先替你守着", "手机可能暂时不在身边。licinm 已停止连续重试，让手机声音留在手机上；当你回到电脑前使用鼠标或键盘时，会自动再试。");
            return;
        }

        int delay = RetryDelaysSeconds[Math.Clamp(_consecutiveRecoveryFailures - 1, 0, RetryDelaysSeconds.Length - 1)];
        _retryAt = DateTime.UtcNow.AddSeconds(delay);
        _retryTimer.Stop();
        _retryTimer.Interval = TimeSpan.FromSeconds(delay);
        _retryTimer.Start();
        SetState(LinkState.Reconnecting, "暂时没有接通手机", $"{friendlyMessage} 约 {delay} 秒后自动再试（{_consecutiveRecoveryFailures}/{MaxRecoveryAttempts}）。");
    }

    private void HandleUnexpectedClose(string reason, string headline)
    {
        if (_disposed || !_engaged || _manualHandbackLocked) return;
        var now = DateTime.UtcNow;
        double lifetime = _openedAt.HasValue ? (now - _openedAt.Value).TotalSeconds : 0;
        Log.Write($"Unexpected transport loss ({reason}); lifetime={lifetime:F1}s.");
        _epoch++;
        RestoreMuteIfNeeded();
        _repairInProgress = false;
        DisposeConnection();
        _closedDetectedAt = null;
        _shortSessionCloses = lifetime < StableSessionSeconds ? _shortSessionCloses + 1 : 0;
        _consecutiveRecoveryFailures++;
        ResetObservation();

        if (_shortSessionCloses >= 3)
        {
            EnterCooldown("你似乎暂时离开了电脑", "连接连续几次刚接上就断开，licinm 先不追着手机抢声音。等你回来使用鼠标或键盘时，会自动再试着接上。");
            return;
        }
        if (_consecutiveRecoveryFailures > MaxRecoveryAttempts)
        {
            EnterCooldown("手机暂时不在身边，先替你守着", "几次尝试都没有接通，licinm 已停止连续重试，让手机声音留在手机上。你回到电脑前使用鼠标或键盘时，会自动再试。");
            return;
        }

        int delay = RetryDelaysSeconds[Math.Clamp(_consecutiveRecoveryFailures - 1, 0, RetryDelaysSeconds.Length - 1)];
        _retryAt = now.AddSeconds(delay);
        _retryTimer.Stop();
        _retryTimer.Interval = TimeSpan.FromSeconds(delay);
        _retryTimer.Start();
        SetState(LinkState.Reconnecting, headline, $"连接断开了，约 {delay} 秒后会自动再试（{_consecutiveRecoveryFailures}/{MaxRecoveryAttempts}）。如果正在离开电脑，不用管：达到上限后 licinm 会主动停手。");
    }

    private void OnRetryTick(object? sender, EventArgs e)
    {
        _retryTimer.Stop();
        _retryAt = null;
        if (_disposed || !_engaged || _manualHandbackLocked) return;
        _ = OpenCycleAsync(_epoch, true);
    }

    private void EnterCooldown(string headline, string detail)
    {
        if (_disposed || _manualHandbackLocked) return;
        _epoch++;
        _engaged = false;
        _tickTimer.Stop();
        _retryTimer.Stop();
        _retryAt = null;
        RestoreMuteIfNeeded();
        _repairInProgress = false;
        DisposeConnection();
        ResetObservation();
        Log.Write("Auto recovery paused; receiver released. Arming return watch for the next user activity after an idle gap.");
        SetState(LinkState.Cooldown, headline, detail);
        ArmReturnWatch();
    }

    private void ArmReturnWatch()
    {
        _returnWatch.Disarm();
        _waitingForReturn = false;
        if (_disposed) return;
        if (_manualHandbackLocked)
        {
            Log.Write("Return watch not armed: manual handback lock is active.");
            return;
        }
        if (!UserActivityWatch.TryRead(out var snapshot))
        {
            Log.Write("Return watch unavailable: user activity could not be read.");
            return;
        }
        _returnWatch.Arm(snapshot);
        _waitingForReturn = true;
        _returnTimer.Stop();
        _returnTimer.Start();
        Log.Write($"Return watch armed (input idle {snapshot.Idle.TotalSeconds:F1}s).");
    }

    private void DisarmReturnWatch()
    {
        _returnTimer.Stop();
        _waitingForReturn = false;
        _returnWatch.Disarm();
    }

    private void OnReturnWatchTick(object? sender, EventArgs e)
    {
        if (_disposed || _manualHandbackLocked || !_waitingForReturn || _engaged)
        {
            if (!_disposed && _manualHandbackLocked) Log.Write("Return watch stopped: manual handback lock is active.");
            DisarmReturnWatch();
            return;
        }
        if (!UserActivityWatch.TryRead(out var snapshot))
        {
            Log.Write("Return watch stopped: user activity could not be read.");
            DisarmReturnWatch();
            return;
        }
        if (!_returnWatch.Observe(snapshot)) return;

        _returnTimer.Stop();
        _waitingForReturn = false;
        _returnWatch.Disarm();
        Log.Write($"User returned to the computer after an idle period (idle now {snapshot.Idle.TotalSeconds:F1}s); re-arming phone recovery.");
        _ = ResumeForReturnAsync();
    }

    private async Task ResumeForReturnAsync()
    {
        if (_disposed || _engaged) return;
        if (_manualHandbackLocked)
        {
            Log.Write("Recovery cancelled: manual handback lock is active until the user clicks takeover.");
            return;
        }
        int epoch = ++_epoch;
        RestoreMuteIfNeeded();
        _repairInProgress = false;
        _retryTimer.Stop();
        _retryAt = null;
        DisposeConnection();
        ResetObservation();
        _engaged = true;
        _tickTimer.Start();
        _consecutiveRecoveryFailures = 0;
        _shortSessionCloses = 0;
        _silenceRepairCount = 0;
        _lastRepairAttemptAt = null;
        Log.Write("Recovery armed again for the returning user.");
        await OpenCycleAsync(epoch, true);
    }

    private void OnConnectionStateChanged(AudioPlaybackConnection sender, object args)
    {
        var epoch = _epoch;
        Enqueue(() =>
        {
            if (_disposed || !_engaged || epoch != _epoch || !ReferenceEquals(sender, _connection) || !_openedAt.HasValue) return;
            AudioPlaybackConnectionState state;
            try { state = sender.State; } catch (Exception ex) { Log.Write("StateChanged read failed: " + ex.Message); return; }
            Log.Write($"Transport StateChanged -> {state}.");
            if (state == AudioPlaybackConnectionState.Opened)
            {
                if (_closedDetectedAt.HasValue)
                {
                    Log.Write("Transport recovered before the disconnect debounce elapsed; keeping the same session.");
                    _closedDetectedAt = null;
                }
            }
            else if (_closedDetectedAt == null)
            {
                _closedDetectedAt = DateTime.UtcNow;
            }
            Publish();
        });
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_disposed || !_engaged || _connection == null || !_openedAt.HasValue)
        {
            if (!_engaged)
            {
                _smoothedPeak *= 0.8f;
                if (_smoothedPeak < 0.00002f) _smoothedPeak = 0;
            }
            return;
        }

        var now = DateTime.UtcNow;
        var connection = _connection;
        AudioPlaybackConnectionState transport;
        try { transport = connection.State; }
        catch (Exception ex)
        {
            Log.Write("Transport state read failed: " + ex.Message + "; treating it as lost.");
            HandleUnexpectedClose("transport state unavailable", "手机连接断开了");
            return;
        }

        if (transport != AudioPlaybackConnectionState.Opened)
        {
            if (_closedDetectedAt == null)
            {
                _closedDetectedAt = now;
                Log.Write("Transport reports Closed; waiting for the debounce window.");
            }
            else if ((now - _closedDetectedAt.Value).TotalSeconds >= ClosedDebounceSeconds)
            {
                HandleUnexpectedClose("transport stayed closed past debounce", "手机连接断开了");
                return;
            }
        }
        else if (_closedDetectedAt.HasValue)
        {
            Log.Write("Transport is Opened again before debounce expired.");
            _closedDetectedAt = null;
        }

        var observation = _audio.Observe(_targetName);
        _loopbackMuted = observation.LoopbackFound && observation.LoopbackMuted;
        _outputName = observation.OutputName;
        _peak = observation.EndpointActive ? observation.Peak : 0;
        _smoothedPeak = Math.Max(_peak, _smoothedPeak * 0.84f);
        if (_smoothedPeak < 0.00002f) _smoothedPeak = 0;

        if (_repairInProgress)
        {
            Publish();
            return;
        }

        if (_consecutiveRecoveryFailures > 0 && (now - _openedAt.Value).TotalSeconds >= StableSessionSeconds)
        {
            Log.Write("Session stayed connected for a stable minute; recovery budget reset.");
            _consecutiveRecoveryFailures = 0;
            _shortSessionCloses = 0;
        }

        if (_loopbackMuted)
        {
            SetState(LinkState.NeedsAttention, "电脑端这一路被静音了", "声音正在到达电脑，但这一路在音量合成器里被静音。取消静音即可恢复；licinm 不会改动你手动设置的静音。");
            return;
        }

        bool audible = _peak >= AudibleThreshold;
        if (audible)
        {
            _lastAudibleAt = now;
            if (!_hadAudio)
            {
                _hadAudio = true;
                Log.Write($"Actual output detected after {(now - _openedAt.Value).TotalSeconds:F2}s, peak={_peak:F4}.");
            }
            else if (_silenceRepairCount > 0 || _lastRepairAttemptAt.HasValue)
            {
                Log.Write($"Actual output resumed after a silent period, peak={_peak:F4}.");
            }
            _silenceRepairCount = 0;
            _lastRepairAttemptAt = null;
            string output = string.IsNullOrWhiteSpace(_outputName) ? "电脑当前的默认播放设备" : _outputName!;
            SetState(LinkState.Playing, "声音正在流过", $"「{output}」正在输出声音。");
            Publish();
            return;
        }

        if (_state == LinkState.Playing && _lastAudibleAt.HasValue && (now - _lastAudibleAt.Value).TotalSeconds > 1.6)
        {
            SetState(LinkState.WaitingForSound, "已连接，等待声音", "音频通道仍然打开；手机暂停播放时，这里会保持安静。");
        }

        if (_state == LinkState.WaitingForSound && _lastRepairAttemptAt.HasValue
            && (now - _lastRepairAttemptAt.Value).TotalSeconds >= 1.6)
        {
            if (_hadAudio)
                SetState(LinkState.WaitingForSound, "已连接，等待声音", "音频通道仍然打开；手机暂停播放时，这里会保持安静。");
            else
                SetState(LinkState.WaitingForSound, "已接通，等待声音", "音频通道已经打开。在手机上播放声音，licinm 会把声音送到电脑。");
        }

        // A phone routed to its own speaker can leave the receiver open with no output at all.
        // Nudge a new channel sooner; after real playback started, allow a longer pause before
        // checking whether sound is still reaching this computer.
        if (AutoRepairSilence && _silenceRepairCount < MaxSilenceRepairs
            && observation.EndpointActive && observation.LoopbackActive)
        {
            var silenceBase = _hadAudio && _lastAudibleAt.HasValue ? _lastAudibleAt.Value : _openedAt.Value;
            if (_lastRepairAttemptAt.HasValue && _lastRepairAttemptAt.Value > silenceBase) silenceBase = _lastRepairAttemptAt.Value;
            double silentFor = (now - silenceBase).TotalSeconds;
            double waitBeforeWake = _hadAudio && _silenceRepairCount == 0 ? PostAudioSilenceSeconds : 6.0;
            if (silentFor >= waitBeforeWake)
            {
                Log.Write($"Receiver is active but has produced no actual output for {silentFor:F1}s; wake-up #{_silenceRepairCount + 1}.");
                _ = ToggleMuteRepairAsync(_epoch, true);
                return;
            }
        }

        if (AutoRepairSilence && _silenceRepairCount >= MaxSilenceRepairs
            && observation.EndpointActive && observation.LoopbackActive && _lastRepairAttemptAt.HasValue
            && (now - _lastRepairAttemptAt.Value).TotalSeconds >= 3.0)
        {
            SetState(LinkState.NeedsAttention, "蓝牙连着，但耳机里还没有声音", "Windows 报告接收通道已打开，实际输出却一直静音。手机可能已暂停播放，或仍在使用自己的扬声器。若手机正在播放，请把声音切回蓝牙；仍未恢复再点「重新连接」。");
            return;
        }
        Publish();
    }

    public async Task<bool> RepairSilenceAsync()
    {
        if (_disposed || !_engaged || _repairInProgress || _connection == null || !_openedAt.HasValue) return false;
        var observation = _audio.Observe(_targetName);
        if (observation.LoopbackFound && observation.LoopbackMuted)
        {
            _loopbackMuted = true;
            _outputName = observation.OutputName;
            SetState(LinkState.NeedsAttention, "电脑端这一路被静音了", "声音正在到达电脑，但这一路被静音。请在 Windows 音量合成器里取消静音；licinm 不会改动你手动设置的静音。");
            return false;
        }
        if (!observation.LoopbackFound)
        {
            Log.Write("Silence repair found no loopback session; performing a full reconnect instead.");
            await ReconnectNowAsync("修复无声时未找到电脑端音频通道");
            return true;
        }
        return await ToggleMuteRepairAsync(_epoch, false);
    }

    private async Task<bool> ToggleMuteRepairAsync(int epoch, bool automatic)
    {
        if (_disposed || !_engaged || _repairInProgress || epoch != _epoch) return false;
        if (!_audio.TrySetLoopbackMute(_targetName, true))
        {
            Log.Write("Silence repair could not reach the A2DP loopback session.");
            if (automatic)
            {
                _lastRepairAttemptAt = DateTime.UtcNow;
                _silenceRepairCount = MaxSilenceRepairs;
            }
            return false;
        }
        _weMuted = true;
        _repairInProgress = true;
        _lastRepairAttemptAt = DateTime.UtcNow;
        Log.Write($"Loopback muted for wake-up ({(automatic ? "automatic" : "manual")}); will restore in {MuteRepairMilliseconds} ms.");
        SetState(LinkState.Repairing,
            automatic ? "正在检查音频通道…" : "正在修复无声…",
            automatic
                ? "licinm 会短暂唤醒这一路接收通道，不改系统音量，也不切换播放设备。"
                : "手机会短暂静音约 0.65 秒，licinm 随即恢复这一路输出，不改音量、不换设备。");

        try
        {
            await Task.Delay(MuteRepairMilliseconds);
        }
        finally
        {
            if (_weMuted) RestoreMuteIfNeeded();
            _repairInProgress = false;
        }

        if (_disposed || !_engaged || epoch != _epoch || !_openedAt.HasValue) return true;
        _lastRepairAttemptAt = DateTime.UtcNow;
        _silenceRepairCount++;
        Log.Write($"Loopback unmuted after wake-up #{_silenceRepairCount}; listening again.");
        SetState(LinkState.WaitingForSound, "正在重新听取声音…", "已重新唤醒这一路音频，正在确认声音是否恢复。");
        return true;
    }

    private void RestoreMuteIfNeeded()
    {
        if (!_weMuted) return;
        _weMuted = false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (_audio.TrySetLoopbackMute(_targetName, false))
            {
                Log.Write("Loopback mute restored.");
                return;
            }
            Thread.Sleep(25);
        }
        Log.Write("Warning: could not explicitly restore loopback mute; the session may already have ended.");
    }

    public void Release(string reason)
    {
        if (_disposed) return;
        _manualHandbackLocked = true;
        Log.Write("Manual handback lock engaged: automatic takeovers are disabled for this process until an explicit takeover or restart.");
        ReleaseCore(reason, true);
    }

    private void ReleaseCore(string reason, bool manualHandback = false)
    {
        _epoch++;
        _engaged = false;
        _tickTimer.Stop();
        _retryTimer.Stop();
        _retryAt = null;
        DisarmReturnWatch();
        RestoreMuteIfNeeded();
        _repairInProgress = false;
        DisposeConnection();
        ResetObservation();
        Log.Write("Handed audio back to the phone: " + reason);
        if (manualHandback)
            SetState(LinkState.Released, "把手机的声音，交还给你", "已亲手交还。本次运行不会再自动接管，即使离开后回来；需要时请再点「接管手机音频」。");
        else
            SetState(LinkState.Released, "把手机的声音，交还给你", "licinm 已经断开电脑接收。需要时，再点一下「接管手机音频」。");
    }

    private void ResetObservation()
    {
        _openedAt = null;
        _lastAudibleAt = null;
        _closedDetectedAt = null;
        _hadAudio = false;
        _peak = 0;
        _smoothedPeak = 0;
        _loopbackMuted = false;
        _outputName = null;
    }

    private void SetState(LinkState state, string headline, string detail)
    {
        bool changed = _state != state || _headline != headline || _detail != detail;
        _state = state;
        _headline = headline;
        _detail = detail;
        if (changed) Log.Write($"STATE {state}: {headline} | {detail}");
        Publish();
    }

    private void Publish()
    {
        bool open = false;
        if (_connection != null && _openedAt.HasValue)
        {
            try { open = _connection.State == AudioPlaybackConnectionState.Opened; } catch { }
        }
        _transportOpen = open;
        Current = new LinkStatus(_state, _headline, _detail, _smoothedPeak, _engaged, open, _loopbackMuted, _outputName, DateTimeOffset.Now);
        StatusChanged?.Invoke(Current);
    }

    private void DisposeConnection()
    {
        var connection = _connection;
        _connection = null;
        if (connection == null) return;
        try { connection.StateChanged -= OnConnectionStateChanged; } catch { }
        try { connection.Dispose(); } catch (Exception ex) { Log.Write("Dispose warning: " + ex.Message); }
    }

    private void DisposeStale(AudioPlaybackConnection connection)
    {
        try { connection.StateChanged -= OnConnectionStateChanged; } catch { }
        try { connection.Dispose(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        ReleaseCore("程序退出");
        _disposed = true;
        _tickTimer.Stop();
        _retryTimer.Stop();
        _watcherTimer.Stop();
        _returnTimer.Stop();
        var watcher = _watcher;
        _watcher = null;
        if (watcher != null)
        {
            try { watcher.Added -= OnDeviceAdded; watcher.Updated -= OnDeviceUpdated; watcher.Removed -= OnDeviceRemoved; watcher.Stopped -= OnWatcherStopped; } catch { }
            try { watcher.Stop(); } catch { }
        }
        _audio.Dispose();
        Log.Write("licinm playback service disposed.");
    }
}
