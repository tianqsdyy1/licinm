using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using licinm.Models;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using LinkState = licinm.Models.LinkState;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace licinm.Controls;

public sealed class BrandMark : FrameworkElement
{
    private static readonly Brush WarmGradient;
    private static readonly Brush Ink;

    static BrandMark()
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Point(0.08, 0.05),
            EndPoint = new Point(0.94, 0.96)
        };
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xCA, 0x89), 0));
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0xF7, 0x99, 0x6A), 0.55));
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0xEE, 0x7F, 0x68), 1));
        gradient.Freeze();
        WarmGradient = gradient;
        var ink = new SolidColorBrush(Color.FromRgb(0x13, 0x3C, 0x3E));
        ink.Freeze();
        Ink = ink;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double radius = w * 0.31;
        dc.DrawRoundedRectangle(WarmGradient, null, new Rect(0, 0, w, h), radius, radius);

        double[] heights = [0.32, 0.58, 0.43];
        double[] centers = [0.31, 0.50, 0.69];
        double barWidth = w * 0.105;
        for (int i = 0; i < 3; i++)
        {
            double bh = h * heights[i];
            double cx = w * centers[i];
            dc.DrawRoundedRectangle(Ink, null, new Rect(cx - barWidth / 2, h / 2 - bh / 2, barWidth, bh), barWidth / 2, barWidth / 2);
        }
    }
}

internal static class Palette
{
    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }
}

public sealed class FlowVisual : FrameworkElement
{
    private readonly record struct StageColors(Color Bg1, Color Bg2, Color Bar1, Color Bar2, Color Bar3, double Ambient, double Travel);

    private static StageColors ColorsFor(LinkState state) => state switch
    {
        LinkState.Released => new(Color.FromRgb(0xDE, 0xEE, 0xE7), Color.FromRgb(0xF7, 0xE7, 0xD4), Color.FromRgb(0x2D, 0x7C, 0x78), Color.FromRgb(0x40, 0xA8, 0x98), Color.FromRgb(0xEC, 0xA1, 0x6B), 0.07, 0),
        LinkState.Connecting => new(Color.FromRgb(0xD4, 0xEE, 0xE5), Color.FromRgb(0xFB, 0xE5, 0xCB), Color.FromRgb(0x16, 0x7F, 0x78), Color.FromRgb(0x27, 0xAF, 0x9D), Color.FromRgb(0xF2, 0xAB, 0x6C), 0.09, 0.16),
        LinkState.WaitingForSound => new(Color.FromRgb(0xD4, 0xEB, 0xE5), Color.FromRgb(0xF7, 0xE9, 0xD5), Color.FromRgb(0x18, 0x83, 0x7D), Color.FromRgb(0x3D, 0xB6, 0xA4), Color.FromRgb(0xF2, 0xAA, 0x70), 0.08, 0.03),
        LinkState.Playing => new(Color.FromRgb(0xC8, 0xED, 0xE0), Color.FromRgb(0xFF, 0xDF, 0xBB), Color.FromRgb(0x08, 0x62, 0x64), Color.FromRgb(0x12, 0x9A, 0x8C), Color.FromRgb(0xEC, 0x8C, 0x50), 0.09, 0),
        LinkState.Repairing => new(Color.FromRgb(0xFB, 0xE8, 0xCF), Color.FromRgb(0xFA, 0xDD, 0xCE), Color.FromRgb(0x8C, 0x63, 0x35), Color.FromRgb(0xDC, 0x97, 0x50), Color.FromRgb(0xF0, 0x81, 0x6C), 0.08, 0.22),
        LinkState.Reconnecting => new(Color.FromRgb(0xE0, 0xEB, 0xE5), Color.FromRgb(0xF5, 0xE5, 0xD3), Color.FromRgb(0x4F, 0x80, 0x7D), Color.FromRgb(0x82, 0xAF, 0xA6), Color.FromRgb(0xDF, 0xAD, 0x82), 0.075, 0.14),
        LinkState.NeedsAttention => new(Color.FromRgb(0xFC, 0xE4, 0xD4), Color.FromRgb(0xF8, 0xD9, 0xD1), Color.FromRgb(0x99, 0x54, 0x38), Color.FromRgb(0xD4, 0x7A, 0x57), Color.FromRgb(0xB4, 0x5A, 0x70), 0.07, 0),
        _ => new(Color.FromRgb(0xE3, 0xE9, 0xE7), Color.FromRgb(0xEF, 0xE8, 0xDB), Color.FromRgb(0x52, 0x7B, 0x76), Color.FromRgb(0x79, 0xA6, 0x9C), Color.FromRgb(0xCF, 0x9F, 0x7C), 0.055, 0)
    };

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private StageColors _current = ColorsFor(LinkState.Released);
    private LinkState _targetState = LinkState.Released;
    private float _targetPeak;
    private float _level;
    private float _phase;
    private long _lastTick;
    private bool _loaded;
    private bool _active = true;

    public FlowVisual()
    {
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += OnTick;
        Loaded += (_, _) =>
        {
            _loaded = true;
            _lastTick = _clock.ElapsedMilliseconds;
            EnsureTimer();
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            _timer.Stop();
        };
    }

    public void UpdateStatus(LinkStatus status)
    {
        _targetState = status.State;
        _targetPeak = status.Peak;
        EnsureTimer();
    }

    public void SetActive(bool active)
    {
        _active = active;
        if (!_loaded) return;
        if (active)
        {
            _lastTick = _clock.ElapsedMilliseconds;
            EnsureTimer();
        }
        else _timer.Stop();
    }

    private static bool IsContinuous(LinkState state) =>
        state is LinkState.Playing or LinkState.Connecting or LinkState.Repairing or LinkState.Reconnecting;

    private double TargetLevel()
    {
        if (_targetState != LinkState.Playing) return 0;
        double level = Math.Sqrt(Math.Clamp(_targetPeak * 8.5f, 0, 1));
        return Math.Max(level, 0.09);
    }

    private static int ChannelDistance(Color a, Color b) => Math.Max(
        Math.Max(Math.Abs(a.R - b.R), Math.Abs(a.G - b.G)),
        Math.Max(Math.Abs(a.B - b.B), Math.Abs(a.A - b.A)));

    private bool IsSettled(in StageColors target, double targetLevel) =>
        ChannelDistance(_current.Bg1, target.Bg1) <= 1
        && ChannelDistance(_current.Bg2, target.Bg2) <= 1
        && ChannelDistance(_current.Bar1, target.Bar1) <= 1
        && ChannelDistance(_current.Bar2, target.Bar2) <= 1
        && ChannelDistance(_current.Bar3, target.Bar3) <= 1
        && Math.Abs(_current.Ambient - target.Ambient) < 0.0006
        && Math.Abs(_current.Travel - target.Travel) < 0.0006
        && Math.Abs(_level - targetLevel) < 0.0008;

    // Resting states are static frames. The timer only runs while sound is live, a state is moving,
    // or colours and levels are still settling, so an idle visible window does not redraw at 30 fps.
    private void EnsureTimer()
    {
        if (!_active || !_loaded)
        {
            _timer.Stop();
            return;
        }
        var target = ColorsFor(_targetState);
        double targetLevel = TargetLevel();
        bool continuous = IsContinuous(_targetState);
        if (!continuous && IsSettled(target, targetLevel))
        {
            _timer.Stop();
            _current = target;
            _level = (float)targetLevel;
            InvalidateVisual();
            return;
        }
        var interval = TimeSpan.FromMilliseconds(continuous ? 33 : 66);
        if (_timer.Interval != interval) _timer.Interval = interval;
        if (_timer.IsEnabled) return;
        _lastTick = _clock.ElapsedMilliseconds;
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        long now = _clock.ElapsedMilliseconds;
        double dt = Math.Clamp((now - _lastTick) / 1000.0, 0.001, 0.08);
        _lastTick = now;
        var target = ColorsFor(_targetState);
        double k = 1 - Math.Exp(-dt * 3.4);
        _current = new StageColors(
            Palette.Mix(_current.Bg1, target.Bg1, k),
            Palette.Mix(_current.Bg2, target.Bg2, k),
            Palette.Mix(_current.Bar1, target.Bar1, k),
            Palette.Mix(_current.Bar2, target.Bar2, k),
            Palette.Mix(_current.Bar3, target.Bar3, k),
            _current.Ambient + (target.Ambient - _current.Ambient) * k,
            _current.Travel + (target.Travel - _current.Travel) * k);

        double targetLevel = TargetLevel();
        double levelK = 1 - Math.Exp(-dt * (_targetState == LinkState.Playing ? 18 : 5));
        _level += (float)((targetLevel - _level) * levelK);
        _phase += (float)(dt * (0.72 + _level * 2.15));
        if (IsVisible) InvalidateVisual();

        if (!IsContinuous(_targetState) && IsSettled(target, targetLevel))
        {
            _current = target;
            _level = (float)targetLevel;
            _timer.Stop();
            if (IsVisible) InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 1 || h <= 1) return;

        var rounded = new RectangleGeometry(new Rect(0, 0, w, h), 26, 26);
        dc.PushClip(rounded);

        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.9) };
        bg.GradientStops.Add(new GradientStop(_current.Bg1, 0));
        bg.GradientStops.Add(new GradientStop(_current.Bg2, 1));
        dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));

        var glowCenter = new Point(w * 0.5, h * 0.5);
        var glow = new RadialGradientBrush();
        glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(110 + _level * 70), 0xFF, 0xFB, 0xEA), 0));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFB, 0xEA), 1));
        double glowWidth = w * 0.72;
        dc.DrawEllipse(glow, null, glowCenter, glowWidth / 2, h * 0.56);

        byte ringAlpha = (byte)Math.Min(255, 46 + _level * 36);
        var ringPen = new Pen(new SolidColorBrush(Color.FromArgb(ringAlpha, 255, 255, 255)), 1.1);
        ringPen.Freeze();
        for (int i = 0; i < 4; i++)
        {
            double rx = w * (0.145 + i * 0.088);
            double ry = h * (0.24 + i * 0.085);
            dc.DrawEllipse(null, ringPen, new Point(w * 0.5, h * 0.51), rx, ry);
        }

        int bars = Math.Clamp((int)(w / 8.2), 48, 96);
        double step = (w - 54) / (bars + 1);
        double barWidth = Math.Min(5.4, step * 0.64);
        double radius = barWidth / 2;
        var barBrush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(w, 0) };
        barBrush.GradientStops.Add(new GradientStop(_current.Bar1, 0));
        barBrush.GradientStops.Add(new GradientStop(_current.Bar2, 0.48));
        barBrush.GradientStops.Add(new GradientStop(_current.Bar3, 1));
        barBrush.Freeze();

        double centerY = h * 0.515;
        double maxAmplitude = h * 0.64;
        double ambient = _current.Ambient + _current.Travel;
        for (int i = 0; i < bars; i++)
        {
            double t = (i / (double)(bars - 1)) * 2 - 1;
            double envelope = Math.Exp(-Math.Pow(t * 1.38, 2));
            double shape;
            if (_targetState == LinkState.Playing || _level > 0.11)
            {
                double s1 = 0.48 + 0.27 * Math.Sin(i * 0.71 + _phase * 3.1);
                double s2 = 0.17 * Math.Sin(i * 1.53 - _phase * 4.3);
                double s3 = 0.12 * Math.Sin(i * 0.21 + _phase * 1.25);
                shape = Math.Clamp(s1 + s2 + s3, 0.13, 1.0);
                shape *= 0.88 + 0.12 * Math.Sin(t * 2.3 - _phase * 1.7);
            }
            else
            {
                double breath = 0.5 + 0.5 * Math.Sin(i * 0.36 + _phase * 1.6);
                shape = 0.22 + 0.2 * breath * envelope;
            }

            double travel = 0;
            if (_current.Travel > 0.005)
            {
                double span = 1.65;
                double pos = ((_phase * (0.28 + _current.Travel * 2.1)) % span) - 0.8;
                double d = t - pos;
                travel = _current.Travel * Math.Exp(-d * d * 16) * (0.65 + 0.35 * Math.Sin(i * 0.9 - _phase * 3));
            }

            double energy = _level * shape * (0.38 + 0.62 * envelope) + (ambient + travel) * (0.3 + 0.7 * envelope) * (0.72 + 0.28 * Math.Sin(i * 0.94 + _phase * 2.4));
            double amplitude = Math.Max(barWidth, barWidth + energy * maxAmplitude * 1.5);
            double x = 27 + step * (i + 1);
            dc.DrawRoundedRectangle(barBrush, null, new Rect(x - barWidth / 2, centerY - amplitude / 2, barWidth, amplitude), radius, radius);
        }

        var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(38, 255, 255, 255), 0));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.46));
        dc.DrawRectangle(sheen, null, new Rect(0, 0, w, h));
        dc.Pop();
    }
}

public sealed class LevelMeter : FrameworkElement
{
    private const int Segments = 30;
    private static readonly Brush OffBrush = Frozen(Color.FromRgb(0xE8, 0xEA, 0xDF));
    private static readonly Brush[] LitBrushes = CreateLitBrushes();
    private readonly DispatcherTimer _timer;
    private float _peakTarget;
    private double _display;
    private bool _loaded;
    private bool _active = true;

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Brush[] CreateLitBrushes()
    {
        var brushes = new Brush[Segments];
        for (int i = 0; i < Segments; i++)
        {
            double p = i / (double)(Segments - 1);
            Color c = p < 0.55
                ? Palette.Mix(Color.FromRgb(0x1C, 0x87, 0x82), Color.FromRgb(0x45, 0xB6, 0xA2), p / 0.55)
                : p < 0.82 ? Palette.Mix(Color.FromRgb(0x45, 0xB6, 0xA2), Color.FromRgb(0xF3, 0xA8, 0x5E), (p - 0.55) / 0.27)
                : Palette.Mix(Color.FromRgb(0xF3, 0xA8, 0x5E), Color.FromRgb(0xE9, 0x72, 0x52), (p - 0.82) / 0.18);
            brushes[i] = Frozen(c);
        }
        return brushes;
    }

    public LevelMeter()
    {
        Height = 26;
        SnapsToDevicePixels = false;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(36) };
        _timer.Tick += OnTick;
        Loaded += (_, _) => { _loaded = true; EnsureTimer(); };
        Unloaded += (_, _) => { _loaded = false; _timer.Stop(); };
    }

    public void UpdatePeak(float peak)
    {
        _peakTarget = peak;
        EnsureTimer();
    }

    public static double Normalize(float peak)
    {
        if (peak <= 1e-6f) return 0;
        double db = 20 * Math.Log10(peak);
        return Math.Clamp((db + 60) / 60, 0, 1);
    }

    public static string FormatDb(float peak)
    {
        if (peak <= 0.000001f) return "—";
        double db = 20 * Math.Log10(peak);
        if (db < -60) return "—";
        return db.ToString("0.0", CultureInfo.InvariantCulture);
    }

    public void SetActive(bool active)
    {
        _active = active;
        if (!_loaded) return;
        if (active) EnsureTimer(); else _timer.Stop();
    }

    private void EnsureTimer()
    {
        if (!_active || !_loaded)
        {
            _timer.Stop();
            return;
        }
        if (Math.Abs(Normalize(_peakTarget) - _display) < 0.001)
        {
            _timer.Stop();
            return;
        }
        if (!_timer.IsEnabled) _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        double target = Normalize(_peakTarget);
        double speed = target > _display ? 0.42 : 0.12;
        _display += (target - _display) * speed;
        if (Math.Abs(target - _display) < 0.001)
        {
            _display = target;
            _timer.Stop();
        }
        if (IsVisible) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 1 || h <= 1) return;
        double gap = Math.Min(4.2, w * 0.014);
        double segmentWidth = (w - gap * (Segments - 1)) / Segments;
        if (segmentWidth <= 0.5) return;
        double radius = Math.Min(segmentWidth * 0.42, 2.4);
        int lit = (int)Math.Round(_display * Segments);
        for (int i = 0; i < Segments; i++)
        {
            double x = i * (segmentWidth + gap);
            Brush brush = i < lit ? LitBrushes[i] : OffBrush;
            dc.DrawRoundedRectangle(brush, null, new Rect(x, 1, segmentWidth, h - 2), radius, radius);
        }
    }
}
