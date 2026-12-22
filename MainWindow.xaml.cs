using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using licinm.Models;
using licinm.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using LinkState = licinm.Models.LinkState;

namespace licinm;

public partial class MainWindow : Window
{
    private readonly PlaybackService _service;
    private readonly AppSettings _settings;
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

    public MainWindow(PlaybackService service, AppSettings settings)
    {
        _service = service;
        _settings = settings;
        InitializeComponent();
        FooterVersion.Text = "licinm  ·  v" + typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        _status = _service.Current;
        FitToWorkArea();
        ApplyResponsiveLayout(Width);
        OutputTitle.SizeChanged += (_, _) => FitOutputTitle(OutputTitle.Text);

        _service.DevicesChanged += OnDevicesChanged;
        _service.StatusChanged += OnStatusChanged;
        IsVisibleChanged += (_, _) => UpdateAnimationState();
        StateChanged += (_, _) => UpdateAnimationState();

        _settingsReady = false;
        AutoRepairToggle.IsChecked = _settings.AutoRepairSilence;
        AutoTakeToggle.IsChecked = _settings.AutoTakeOverOnStartup;
        bool startupRegistered = StartupRegistration.IsEnabled();
        StartupToggle.IsChecked = startupRegistered;
        _settings.StartWithWindows = startupRegistered;
        _settingsReady = true;

        UpdateDeviceRoster();
        ApplyStatus(_status);
    }

    public event Action? HideToTrayRequested;
    public event Action? ExitRequested;

    public void AllowClose() => _allowClose = true;

    public async Task<bool> BeginTakeOverAsync(DeviceItem device, bool userRequested = true)
    {
        if (device == null || string.IsNullOrWhiteSpace(device.Id)) return false;
        _settings.LastDeviceId = device.Id;
        _settings.LastDeviceName = device.Name;
        SettingsStore.Save(_settings);
        await _service.TakeOverAsync(device, userRequested);
        return true;
    }

    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(1100, area.Width - 24));
        Height = Math.Max(MinHeight, Math.Min(780, area.Height - 24));
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e) => ApplyResponsiveLayout(e.NewSize.Width);

    private void ApplyResponsiveLayout(double width)
    {
        bool wide = width >= 920;
        bool compact = !wide;
        bool midHeader = width >= 700;
        bool veryNarrow = width < 460;
        bool stackCards = width < 760;

        if (PageRoot.ColumnDefinitions.Count < 2) return;
        if (wide)
        {
            PageRoot.ColumnDefinitions[0].Width = new GridLength(300);
            PageRoot.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        }
        else if (midHeader)
        {
            PageRoot.ColumnDefinitions[0].Width = new GridLength(240);
            PageRoot.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        }
        else
        {
            PageRoot.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            PageRoot.ColumnDefinitions[1].Width = new GridLength(0);
        }

        RailBackdrop.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        CompactHeaderBackdrop.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        CompactFooterBackdrop.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        SloganBlock.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        HeaderEyebrow.Visibility = veryNarrow ? Visibility.Collapsed : Visibility.Visible;
        FooterTagline.Visibility = veryNarrow && width < 440 ? Visibility.Collapsed : Visibility.Visible;

        if (wide)
        {
            Place(BrandBlock, 0, 0, 1, 1);
            BrandBlock.Margin = new Thickness(28, 29, 26, 0);
            BrandBlock.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
            BrandBlock.Width = double.NaN;

            Place(SloganBlock, 1, 0, 1, 1);
            SloganBlock.Margin = new Thickness(28, 23, 26, 0);

            Place(DeviceBlock, 2, 0, 1, 1);
            DeviceBlock.Margin = new Thickness(28, 28, 26, 0);
            DeviceBlock.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
            DeviceBlock.Width = double.NaN;

            Place(PrefsBlock, 5, 0, 1, 1);
            PrefsBlock.Margin = new Thickness(28, 0, 26, 21);
            SetPreferenceDensity(true, false);

            Place(MainCanvas, 0, 1, 6, 1);
            MainCanvas.Margin = new Thickness(38, 23, 38, 19);

            HeadlineText.FontSize = 34;
            HeadlineText.LineHeight = 44;
            DetailText.FontSize = 14;
            DetailText.LineHeight = 23;
            DetailText.Margin = new Thickness(1, 7, 2, 0);
            DeviceHint.FontSize = 12.5;
            DeviceHint.LineHeight = 21;
            OutputCaption.FontSize = 12;
            OutputCaption.LineHeight = 19;

            StageHost.Height = 200;
            StageHost.Margin = new Thickness(0, 17, 0, 0);
            StageBadge.Margin = new Thickness(20, 17, 0, 0);
            StageCaption.Margin = new Thickness(0, 0, 21, 15);

            ActionPanel.Margin = new Thickness(0, 19, 0, 0);
            SetActionSizes(false);
            InfoCards.Margin = new Thickness(0, 20, 0, 0);
            FooterBar.Margin = new Thickness(1, 0, 1, 0);
            PrivacyText.FontSize = 11.5;
        }
        else
        {
            double mainMarginH = midHeader ? 32 : 22;
            double mainMarginR = midHeader ? 32 : 18;
            Place(BrandBlock, 0, 0, 1, 1);
            BrandBlock.Margin = midHeader ? new Thickness(28, 27, 12, 0) : new Thickness(24, 22, 24, 0);
            BrandBlock.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            BrandBlock.Width = double.NaN;

            if (midHeader)
            {
                Place(DeviceBlock, 0, 1, 1, 1);
                DeviceBlock.Margin = new Thickness(8, 22, 28, 12);
                DeviceBlock.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
                DeviceBlock.Width = 360;
            }
            else
            {
                Place(DeviceBlock, 1, 0, 1, 1);
                DeviceBlock.Margin = new Thickness(24, 14, 24, 12);
                DeviceBlock.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
                DeviceBlock.Width = double.NaN;
            }

            Place(PrefsBlock, 5, 0, 1, 2);
            PrefsBlock.Margin = midHeader ? new Thickness(32, 22, 32, 20) : new Thickness(24, 20, 22, 18);
            SetPreferenceDensity(false, width < 540);

            Place(MainCanvas, 2, 0, 1, 2);
            MainCanvas.Margin = new Thickness(mainMarginH, midHeader ? 24 : 18, mainMarginR, midHeader ? 18 : 14);

            HeadlineText.FontSize = midHeader ? 32 : 28;
            HeadlineText.LineHeight = midHeader ? 42 : 36;
            DetailText.FontSize = midHeader ? 14 : 13.5;
            DetailText.LineHeight = midHeader ? 22 : 21;
            DetailText.Margin = new Thickness(1, 6, 2, 0);
            DeviceHint.FontSize = width < 560 ? 11.5 : 12.5;
            DeviceHint.LineHeight = width < 560 ? 19 : 21;
            OutputCaption.FontSize = width < 400 ? 11.4 : 12;
            OutputCaption.LineHeight = width < 400 ? 18 : 19;

            StageHost.Height = midHeader ? 168 : 140;
            StageHost.Margin = new Thickness(0, midHeader ? 13 : 11, 0, 0);
            StageBadge.Margin = midHeader ? new Thickness(20, 16, 0, 0) : new Thickness(15, 13, 0, 0);
            StageCaption.Margin = midHeader ? new Thickness(0, 0, 21, 14) : new Thickness(0, 0, 15, 11);

            ActionPanel.Margin = new Thickness(0, midHeader ? 16 : 13, 0, 0);
            SetActionSizes(veryNarrow);
            InfoCards.Margin = new Thickness(0, midHeader ? 17 : 14, 0, 0);
            FooterBar.Margin = new Thickness(1, midHeader ? 21 : 18, 1, 0);
            PrivacyText.FontSize = 11;
        }

        if (stackCards)
        {
            InfoCards.ColumnDefinitions.Clear();
            InfoCards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            InfoCards.RowDefinitions.Clear();
            InfoCards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            InfoCards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            InfoCards.Height = double.NaN;
            LeftCard.MinHeight = 150;
            RightCard.MinHeight = 138;
            Place(LeftCard, 0, 0, 1, 1);
            LeftCard.Margin = new Thickness(0);
            Place(RightCard, 1, 0, 1, 1);
            RightCard.Margin = new Thickness(0, 10, 0, 0);
        }
        else
        {
            InfoCards.ColumnDefinitions.Clear();
            InfoCards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.16, GridUnitType.Star) });
            InfoCards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.84, GridUnitType.Star) });
            InfoCards.RowDefinitions.Clear();
            InfoCards.Height = 150;
            LeftCard.MinHeight = 0;
            RightCard.MinHeight = 0;
            Place(LeftCard, 0, 0, 1, 1);
            LeftCard.Margin = new Thickness(0, 0, 7, 0);
            Place(RightCard, 0, 1, 1, 1);
            RightCard.Margin = new Thickness(7, 0, 0, 0);
        }
        FitOutputTitle(OutputTitle.Text);
    }

    private static void Place(UIElement element, int row, int column, int rowSpan, int columnSpan)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetRowSpan(element, rowSpan);
        Grid.SetColumnSpan(element, columnSpan);
    }

    private void SetPreferenceDensity(bool wide, bool tighten)
    {
        Visibility sub = tighten ? Visibility.Collapsed : Visibility.Visible;
        AutoRepairSub.Visibility = sub;
        AutoTakeSub.Visibility = sub;
        StartupSub.Visibility = sub;
        PrefsTitle.Margin = wide ? new Thickness(1, 0, 0, 10) : tighten ? new Thickness(1, 0, 0, 8) : new Thickness(1, 0, 0, 11);
        AutoRepairRow.Margin = wide ? new Thickness(1, 0, 0, 13) : tighten ? new Thickness(1, 0, 0, 10) : new Thickness(1, 0, 0, 13);
        AutoTakeRow.Margin = wide ? new Thickness(1, 0, 0, 13) : tighten ? new Thickness(1, 0, 0, 10) : new Thickness(1, 0, 0, 12);
        PrefsDivider.Margin = wide ? new Thickness(1, 18, 1, 8) : tighten ? new Thickness(1, 15, 1, 6) : new Thickness(1, 18, 1, 8);
    }

    private void SetActionSizes(bool squeeze)
    {
        PrimaryButton.Height = squeeze ? 52 : 56;
        PrimaryButton.MinWidth = squeeze ? 174 : 202;
        PrimaryButton.Padding = squeeze ? new Thickness(18, 0, 18, 0) : new Thickness(28, 0, 28, 0);
        SecondaryButton.Height = squeeze ? 52 : 56;
        SecondaryButton.MinWidth = squeeze ? 136 : 154;
        SecondaryButton.Padding = squeeze ? new Thickness(16, 0, 16, 0) : new Thickness(24, 0, 24, 0);
        SecondaryButton.Margin = squeeze ? new Thickness(10, 0, 0, 0) : new Thickness(12, 0, 0, 0);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            int preference = 2;
            _ = DwmSetWindowAttribute(handle, 33, ref preference, sizeof(int));
        }
        catch
        {
            // Older Windows builds simply keep square corners.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        UpdateAnimationState();
        _ = EnsureInitializedAsync();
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
                    DetailText.Text = $"上次接管的{name}暂时不在附近。请确认手机蓝牙已打开，或从左侧选一台在线设备。";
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
        var item = _service.Devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;
        _suppressSelectionForRoster(item);
    }

    private void _suppressSelectionForRoster(DeviceItem item)
    {
        // The roster reference is the same instance that ItemsSource contains.
        var current = DeviceCombo.SelectedItem as DeviceItem;
        if (ReferenceEquals(current, item)) return;
        _rosterReady = true;
        DeviceCombo.SelectedItem = item;
        if (!ReferenceEquals(DeviceCombo.SelectedItem, item))
        {
            var items = _service.Devices.ToList();
            DeviceCombo.ItemsSource = items;
            DeviceCombo.SelectedItem = items.FirstOrDefault(d => string.Equals(d.Id, item.Id, StringComparison.OrdinalIgnoreCase));
        }
    }

    private async void OnRefreshDevicesClick(object sender, RoutedEventArgs e) => await RefreshDevicesAsync(true);

    private async Task RefreshDevicesAsync(bool manual)
    {
        if (_refreshing) return;
        _refreshing = true;
        RefreshGlyph.Opacity = 0.45;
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
            RefreshGlyph.Opacity = 1;
            UpdateDeviceRoster();
            UpdateActions(_status);
        }
    }

    private void OnDevicesChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnDevicesChanged());
            return;
        }
        if (_refreshing && _service.Devices.Count == 0 && !_rosterReady) return;
        UpdateDeviceRoster();
        UpdateActions(_status);
    }

    private void UpdateDeviceRoster()
    {
        var items = _service.Devices.ToList();
        var previous = DeviceCombo.SelectedItem as DeviceItem;
        string? desired = _service.Engaged ? _service.TargetId : previous?.Id ?? _settings.LastDeviceId;
        _suppressSelection = true;
        DeviceCombo.ItemsSource = items;
        DeviceItem? pick = null;
        if (!string.IsNullOrEmpty(desired))
            pick = items.FirstOrDefault(d => string.Equals(d.Id, desired, StringComparison.OrdinalIgnoreCase));
        if (pick == null && !_service.Engaged)
            pick = items.FirstOrDefault(d => string.Equals(d.Id, _settings.LastDeviceId, StringComparison.OrdinalIgnoreCase)) ?? items.FirstOrDefault();
        DeviceCombo.SelectedItem = pick;
        _suppressSelection = false;
        ApplyRosterPresentation(pick, items.Count);
    }

    private bool _suppressSelection;

    private void ApplyRosterPresentation(DeviceItem? pick, int count)
    {
        if (!_rosterReady && !_service.Engaged)
        {
            DevicePlaceholder.Text = "正在寻找附近的手机…";
            DevicePlaceholder.Visibility = Visibility.Visible;
        }
        else if (_service.Engaged && pick == null && !string.IsNullOrWhiteSpace(_service.TargetName))
        {
            DevicePlaceholder.Text = $"{_service.TargetName} · 暂时离线";
            DevicePlaceholder.Visibility = Visibility.Visible;
        }
        else if (count == 0)
        {
            DevicePlaceholder.Text = _service.Engaged ? "手机暂时不在身边" : "未发现可接管的蓝牙手机";
            DevicePlaceholder.Visibility = Visibility.Visible;
        }
        else if (pick == null)
        {
            DevicePlaceholder.Text = "选择一台手机";
            DevicePlaceholder.Visibility = Visibility.Visible;
        }
        else DevicePlaceholder.Visibility = Visibility.Collapsed;
        DeviceCombo.IsEnabled = count > 0 && !_service.Engaged;
    }

    private void OnDeviceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        var pick = DeviceCombo.SelectedItem as DeviceItem;
        if (!_rosterReady) return;
        ApplyRosterPresentation(pick, _service.Devices.Count);
        UpdateActions(_status);
    }

    private void OnPreferenceChanged(object sender, RoutedEventArgs e)
    {
        if (!_settingsReady) return;
        try
        {
            if (ReferenceEquals(sender, AutoRepairToggle))
            {
                _settings.AutoRepairSilence = AutoRepairToggle.IsChecked == true;
                _service.AutoRepairSilence = _settings.AutoRepairSilence;
            }
            else if (ReferenceEquals(sender, AutoTakeToggle))
            {
                _settings.AutoTakeOverOnStartup = AutoTakeToggle.IsChecked == true;
            }
            else if (ReferenceEquals(sender, StartupToggle))
            {
                bool wanted = StartupToggle.IsChecked == true;
                if (!StartupRegistration.TrySetEnabled(wanted, out string startupError))
                {
                    _settingsReady = false;
                    _settings.StartWithWindows = StartupRegistration.IsEnabled();
                    StartupToggle.IsChecked = _settings.StartWithWindows;
                    _settingsReady = true;
                    System.Windows.MessageBox.Show(this,
                        "Windows 没有接受开机启动设置。\n\n" + startupError,
                        "licinm", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else _settings.StartWithWindows = wanted;
            }
            SettingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            Log.Write("Preference change failed: " + ex);
        }
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Log.OpenFolder();
        }
        catch (Exception ex)
        {
            Log.Write("Could not open log folder: " + ex.Message);
            System.Windows.MessageBox.Show(this, "没有成功打开日志文件夹。\n" + Log.FilePath, "licinm", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        if (RuntimePermissions.IsLowIntegrity)
        {
            if (!_restrictedNoticeShown)
            {
                _restrictedNoticeShown = true;
                System.Windows.MessageBox.Show(this,
                    "licinm 正在受限权限下运行，Windows 不允许它添加托盘图标。\n\n这次关闭只会把窗口最小化到任务栏。请退出后，把新版发布包完整解压到一个普通文件夹，再运行 licinm.exe。",
                    "licinm", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            WindowState = WindowState.Minimized;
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

    private void UpdateAnimationState()
    {
        bool active = IsVisible && WindowState != WindowState.Minimized;
        FlowStage.SetActive(active);
        Meter.SetActive(active);
    }

    private async void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (_service.Engaged)
        {
            Log.Write("User returned audio to the phone from the main button.");
            _service.Release("用户点击交还手机声音");
            return;
        }
        var device = DeviceCombo.SelectedItem as DeviceItem;
        if (device == null)
        {
            Log.Write("Takeover clicked with no device selected.");
            return;
        }
        await BeginTakeOverAsync(device);
    }

    private async void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        if (_secondaryRunning) return;
        if (!_service.Engaged)
        {
            await RefreshDevicesAsync(true);
            return;
        }
        _secondaryRunning = true;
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
            ApplyStatus(_status);
        }
    }

    private void OnStatusChanged(LinkStatus status)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ApplyStatus(status));
            return;
        }
        ApplyStatus(status);
    }

    private void ApplyStatus(LinkStatus s)
    {
        _status = s;
        HeadlineText.Text = s.Headline;
        DetailText.Text = s.Detail;
        FlowStage.UpdateStatus(s);
        Meter.UpdatePeak(s.Peak);
        UpdateLevelCard(s);

        bool engagementChanged = _lastEngaged != s.Engaged;
        if (_lastState != s.State)
        {
            UpdateChip(s);
            UpdateStageLabel(s);
            _lastState = s.State;
        }
        if (engagementChanged)
        {
            _lastEngaged = s.Engaged;
            if (_rosterReady || s.Engaged) UpdateDeviceRoster();
        }
        UpdateOutputCard(s);
        UpdateActions(s);
    }

    private void UpdateChip(LinkStatus s)
    {
        (Color bg, Color fg, Color dot, string text) = s.State switch
        {
            LinkState.Released => (Color.FromRgb(0xE4, 0xEF, 0xEA), Color.FromRgb(0x38, 0x65, 0x64), Color.FromRgb(0x2C, 0x91, 0x86), "待命中"),
            LinkState.Connecting => (Color.FromRgb(0xFC, 0xEB, 0xCF), Color.FromRgb(0x85, 0x58, 0x1D), Color.FromRgb(0xE2, 0x9A, 0x38), "正在接管"),
            LinkState.WaitingForSound => (Color.FromRgb(0xDD, 0xEC, 0xF1), Color.FromRgb(0x25, 0x5F, 0x73), Color.FromRgb(0x3B, 0x9A, 0xB5), "已接通 · 等声音"),
            LinkState.Playing => (Color.FromRgb(0xD9, 0xF1, 0xE3), Color.FromRgb(0x14, 0x5E, 0x4A), Color.FromRgb(0x1C, 0xA9, 0x78), "正在播放"),
            LinkState.Repairing => (Color.FromRgb(0xFF, 0xF0, 0xCF), Color.FromRgb(0x85, 0x58, 0x17), Color.FromRgb(0xF0, 0xA0, 0x20), "正在修复"),
            LinkState.Reconnecting => (Color.FromRgb(0xFD, 0xF0, 0xD8), Color.FromRgb(0x8B, 0x5B, 0x1F), Color.FromRgb(0xE0, 0x94, 0x42), "正在重连"),
            LinkState.NeedsAttention => (Color.FromRgb(0xFB, 0xE2, 0xD5), Color.FromRgb(0x9A, 0x48, 0x2F), Color.FromRgb(0xE4, 0x6F, 0x4A), "需要看一眼"),
            LinkState.Cooldown => (Color.FromRgb(0xE8, 0xEC, 0xEA), Color.FromRgb(0x53, 0x63, 0x6A), Color.FromRgb(0x87, 0x9A, 0x98), "守候中 · 等你回来"),
            _ => (Color.FromRgb(0xE8, 0xEC, 0xEA), Color.FromRgb(0x53, 0x63, 0x6A), Color.FromRgb(0x87, 0x9A, 0x98), "待命中")
        };
        StatusChip.Background = Frozen(bg);
        StatusChipText.Foreground = Frozen(fg);
        StatusDot.Fill = Frozen(dot);
        StatusChipText.Text = text;
    }

    private void UpdateStageLabel(LinkStatus s)
    {
        StageLabel.Text = s.State switch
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
        StageCaption.Text = s.State == LinkState.Playing ? "licinm · 实时声流" : "licinm · 声音的渡口";
    }

    private void UpdateLevelCard(LinkStatus s)
    {
        LevelDbText.Text = Controls.LevelMeter.FormatDb(s.Peak);
        string label;
        Brush color;
        switch (s.State)
        {
            case LinkState.Released:
                label = "还没有开始接管";
                color = Ink;
                break;
            case LinkState.Connecting:
                label = "正在等待接管";
                color = Ink;
                break;
            case LinkState.WaitingForSound:
                label = "暂时没有声音";
                color = Ink;
                break;
            case LinkState.Playing:
                label = "有声音正在到达";
                color = PlayingInk;
                break;
            case LinkState.Repairing:
                label = "正在重新听取";
                color = WarmInk;
                break;
            case LinkState.Reconnecting:
                label = "连接中断，等你回来";
                color = MutedInk;
                break;
            case LinkState.NeedsAttention when s.LoopbackMuted:
                label = "电脑端这一路被静音";
                color = WarningInk;
                break;
            case LinkState.NeedsAttention:
                label = "还没有收到声音";
                color = WarningInk;
                break;
            case LinkState.Cooldown:
                label = "先不重试，等你回来";
                color = MutedInk;
                break;
            default:
                label = _service.ManualHandbackLocked ? "已交还 · 暂停自动接管" : "已交还手机";
                color = MutedInk;
                break;
        }
        LevelLabel.Text = label;
        LevelLabel.Foreground = color;
    }

    private void UpdateOutputCard(LinkStatus s)
    {
        string title;
        string caption;
        bool warning = false;
        bool neutral = false;
        switch (s.State)
        {
            case LinkState.Released when _service.ManualHandbackLocked:
                title = "已暂停自动接管";
                caption = "再次点「接管手机音频」\n或重启 licinm 后恢复。";
                neutral = true;
                break;
            case LinkState.Released:
                title = "等待接通";
                caption = "接通后，声音会跟随电脑当前的默认扬声器。";
                break;
            case LinkState.Connecting:
                title = "正在准备输出…";
                caption = "接通后会自动跟随电脑当前的默认播放设备。";
                break;
            case LinkState.Playing:
                title = string.IsNullOrWhiteSpace(s.OutputName) ? "正在送往电脑" : s.OutputName!;
                caption = string.IsNullOrWhiteSpace(s.OutputName) ? "声音已经到达，正在确认去向。" : "声音正在由这台设备播放。";
                break;
            case LinkState.Repairing:
                title = string.IsNullOrWhiteSpace(s.OutputName) ? "正在唤醒音频通道" : s.OutputName!;
                caption = "只轻推这一路音频，不改系统音量，也不换设备。";
                break;
            case LinkState.NeedsAttention when s.LoopbackMuted:
                title = string.IsNullOrWhiteSpace(s.OutputName) ? "电脑当前的输出设备" : s.OutputName!;
                caption = "这一路在系统音量合成器里被静音。取消静音即可恢复，licinm 不会改掉你手动的静音。";
                warning = true;
                break;
            case LinkState.NeedsAttention:
                title = string.IsNullOrWhiteSpace(s.OutputName) ? "电脑当前的输出设备" : s.OutputName!;
                caption = "通道显示已打开，实际输出却一直是静音。\n手机可能已暂停播放，或仍在使用扬声器。";
                warning = true;
                break;
            case LinkState.WaitingForSound:
                title = string.IsNullOrWhiteSpace(s.OutputName) ? "等待声音" : s.OutputName!;
                caption = string.IsNullOrWhiteSpace(s.OutputName) ? "通道已经打开，声音抵达后就知道它会去哪里。" : "通道已经打开，声音一到达就会从这台设备播放。";
                break;
            case LinkState.Reconnecting:
                title = "等待手机回来";
                caption = "连接恢复后，会继续送往电脑当前的输出设备。";
                neutral = true;
                break;
            case LinkState.Cooldown:
                title = "暂时没有接通";
                caption = "手机先留在身边。你回来使用电脑时，licinm 会自动再试着接上。";
                neutral = true;
                break;
            default:
                title = "已交还手机";
                caption = "手机声音留在手机上，直到你再次接管。";
                neutral = true;
                break;
        }
        OutputTitle.Text = title;
        OutputTitle.ToolTip = title;
        FitOutputTitle(title);
        OutputCaption.Text = caption;
        if (warning)
        {
            OutputIconWrap.Background = WarningSoft;
            OutputSpeaker.Fill = WarningIcon;
        }
        else if (neutral)
        {
            OutputIconWrap.Background = NeutralSoft;
            OutputSpeaker.Fill = NeutralIcon;
        }
        else
        {
            OutputIconWrap.Background = MintSoft;
            OutputSpeaker.Fill = MintIcon;
        }
    }

    private void FitOutputTitle(string title)
    {
        const double preferred = 18.5;
        double available = OutputTitle.ActualWidth;
        OutputTitle.FontSize = preferred;
        if (available <= 0 || string.IsNullOrEmpty(title)) return;
        double pixelsPerDip = VisualTreeHelper.GetDpi(OutputTitle).PixelsPerDip;
        for (double size = preferred; size > 14; size -= 0.5)
        {
            var text = new FormattedText(title, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface(OutputTitle.FontFamily, OutputTitle.FontStyle, OutputTitle.FontWeight, OutputTitle.FontStretch),
                size, OutputTitle.Foreground, pixelsPerDip);
            OutputTitle.FontSize = size;
            if (text.WidthIncludingTrailingWhitespace <= available) return;
        }
    }

    private void UpdateActions(LinkStatus s)
    {
        bool engaged = s.Engaged;
        PrimaryLabel.Text = engaged ? "交还手机声音" : "接管手机音频";
        PrimaryIcon.Data = (Geometry)FindResource(engaged ? "IconStop" : "IconPlay");
        Brush fg;
        if (engaged)
        {
            PrimaryButton.Background = WarmAction;
            fg = DarkInk;
        }
        else
        {
            PrimaryButton.Background = DarkAction;
            fg = System.Windows.Media.Brushes.White;
        }
        PrimaryButton.Foreground = fg;
        PrimaryIcon.Fill = fg;
        PrimaryLabel.Foreground = fg;
        PrimaryButton.IsEnabled = engaged || (!_refreshing && DeviceCombo.SelectedItem is DeviceItem);

        string label;
        string iconKey;
        bool enabled;
        if (!engaged)
        {
            label = _refreshing ? "正在寻找…" : "刷新设备";
            iconKey = "IconRefresh";
            enabled = !_refreshing;
        }
        else
        {
            switch (s.State)
            {
                case LinkState.Playing:
                    label = "修复无声";
                    iconKey = "IconSparkle";
                    enabled = true;
                    break;
                case LinkState.Reconnecting:
                    label = "立即重试";
                    iconKey = "IconRefresh";
                    enabled = true;
                    break;
                case LinkState.WaitingForSound:
                    label = "重新连接";
                    iconKey = "IconRefresh";
                    enabled = true;
                    break;
                case LinkState.NeedsAttention when !s.LoopbackMuted:
                    label = "重新连接";
                    iconKey = "IconRefresh";
                    enabled = true;
                    break;
                case LinkState.NeedsAttention:
                    label = "重新连接";
                    iconKey = "IconRefresh";
                    enabled = true;
                    break;
                case LinkState.Repairing:
                    label = "正在修复…";
                    iconKey = "IconSparkle";
                    enabled = false;
                    break;
                default:
                    label = "正在接通…";
                    iconKey = "IconRefresh";
                    enabled = false;
                    break;
            }
        }
        SecondaryLabel.Text = label;
        SecondaryIcon.Data = (Geometry)FindResource(iconKey);
        SecondaryButton.IsEnabled = enabled && !_secondaryRunning;
    }

    private static readonly Brush Ink = Frozen(Color.FromRgb(0x17, 0x36, 0x38));
    private static readonly Brush MutedInk = Frozen(Color.FromRgb(0x60, 0x77, 0x76));
    private static readonly Brush PlayingInk = Frozen(Color.FromRgb(0x11, 0x6E, 0x5C));
    private static readonly Brush WarmInk = Frozen(Color.FromRgb(0x8A, 0x63, 0x2D));
    private static readonly Brush WarningInk = Frozen(Color.FromRgb(0x9A, 0x48, 0x2F));
    private static readonly Brush DarkInk = Frozen(Color.FromRgb(0x17, 0x36, 0x38));
    private static readonly Brush DarkAction = Frozen(Color.FromRgb(0x14, 0x59, 0x56));
    private static readonly Brush WarmAction = Frozen(Color.FromRgb(0xFF, 0xD0, 0xA0));
    private static readonly Brush MintSoft = Frozen(Color.FromRgb(0xE1, 0xEF, 0xE6));
    private static readonly Brush MintIcon = Frozen(Color.FromRgb(0x1A, 0x74, 0x6D));
    private static readonly Brush WarningSoft = Frozen(Color.FromRgb(0xFB, 0xE3, 0xD4));
    private static readonly Brush WarningIcon = Frozen(Color.FromRgb(0xB3, 0x66, 0x43));
    private static readonly Brush NeutralSoft = Frozen(Color.FromRgb(0xE9, 0xEA, 0xE0));
    private static readonly Brush NeutralIcon = Frozen(Color.FromRgb(0x6B, 0x82, 0x7B));

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
