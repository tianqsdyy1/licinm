using System.Drawing.Drawing2D;

namespace licinm.Controls;

internal static class UiPaint
{
    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.1f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
}

public static class UiScale
{
    public static float Zoom { get; set; } = 1f;
}

public sealed class SoftButton : Button
{
    private bool _hover;
    private bool _pressed;

    public Color FillColor { get; set; } = Color.FromArgb(22, 122, 124);
    public Color HoverFillColor { get; set; } = Color.FromArgb(30, 142, 143);
    public Color PressedFillColor { get; set; } = Color.FromArgb(15, 99, 103);
    public Color OutlineColor { get; set; } = Color.Transparent;
    public Color TextColor { get; set; } = Color.White;
    public Color DisabledFillColor { get; set; } = Color.FromArgb(205, 220, 215);
    public Color DisabledTextColor { get; set; } = Color.FromArgb(122, 145, 139);
    public int Radius { get; set; } = 14;
    public string Icon { get; set; } = "";
    public float IconSize { get; set; } = 18f;
    public bool BoldText { get; set; }

    public SoftButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.Selectable, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs mevent) { _pressed = true; Invalidate(); base.OnMouseDown(mevent); }
    protected override void OnMouseUp(MouseEventArgs mevent) { _pressed = false; Invalidate(); base.OnMouseUp(mevent); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = DeviceDpi / 96f * UiScale.Zoom;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(s, s);
        float w = ClientSize.Width / s;
        float h = ClientSize.Height / s;
        var rect = new RectangleF(1f, 1f, w - 2f, h - 2f);
        using var path = UiPaint.Round(rect, Radius);
        Color fill = !Enabled ? DisabledFillColor : _pressed ? PressedFillColor : _hover ? HoverFillColor : FillColor;
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        if (OutlineColor.A > 0)
        {
            using var pen = new Pen(OutlineColor, 1.4f);
            g.DrawPath(pen, path);
        }
        if (Focused && ShowFocusCues)
        {
            using var focus = UiPaint.Round(new RectangleF(4f, 4f, w - 8f, h - 8f), Math.Max(2f, Radius - 3f));
            using var fp = new Pen(Color.FromArgb(125, Enabled ? TextColor : DisabledTextColor), 1.2f) { DashStyle = DashStyle.Dot };
            g.DrawPath(fp, focus);
        }
        Color fg = Enabled ? TextColor : DisabledTextColor;
        float iconW = string.IsNullOrEmpty(Icon) ? 0f : IconSize + 9f;
        using var font = new Font("Microsoft YaHei UI", TextGdi.FontSize(h), BoldText ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        var textSize = g.MeasureString(Text ?? "", font, 1000, StringFormat.GenericTypographic);
        float totalW = iconW + textSize.Width;
        float contentX = Math.Max(4f, (w - totalW) / 2f);
        if (!string.IsNullOrEmpty(Icon))
        {
            float ix = contentX;
            float iy = (h - IconSize) / 2f;
            using var iconPen = new Pen(fg, Math.Max(1.6f, IconSize * 0.11f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var iconBrush = new SolidBrush(fg);
            DrawIcon(g, Icon, ix, iy, IconSize, iconPen, iconBrush);
        }
        using var textBrush = new SolidBrush(fg);
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        var textRect = new RectangleF(contentX + iconW, -1f, totalW + 4f, h + 2f);
        g.DrawString(Text ?? "", font, textBrush, textRect, format);
    }

    private const float ISGN = 0.5f;

    /// <summary>
    /// 刷新图标用矢量笔画和实心箭头直接绘制，保持圆环居中、箭头贴合圆环，任意缩放都不会被位图采样拉歪。
    /// </summary>
    private static void DrawRefreshMark(Graphics g, float x, float y, float size, Brush brush)
    {
        var saved = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float stroke = Math.Max(1.6f, size * 0.108f);
            float radius = size / 2f - 1.03f;
            float cx = x + size / 2f, cy = y + size / 2f;
            using var pen = new Pen(brush, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(pen, cx - radius, cy - radius, radius * 2f, radius * 2f, -94f, 264f);
            float u = size / 18f;
            g.FillPolygon(brush, new[]
            {
                new PointF(x + 1.15f * u, y + 1.40f * u),
                new PointF(x + 1.15f * u, y + 6.65f * u),
                new PointF(x + 8.20f * u, y + 3.20f * u)
            });
        }
        finally { g.Restore(saved); }
    }

    private static void DrawIcon(Graphics g, string icon, float x, float y, float size, Pen pen, Brush brush)
    {
        float c = size / 2f;
        switch (icon)
        {
            case "play":
                using (var p = new GraphicsPath())
                {
                    p.AddPolygon(new[] { new PointF(x + size * .19f, y + size * .11f), new PointF(x + size * .88f, y + size * .50f), new PointF(x + size * .19f, y + size * .89f) });
                    g.FillPath(brush, p);
                }
                break;
            case "stop":
                using (var p = UiPaint.Round(new RectangleF(x + size * .17f, y + size * .17f, size * .66f, size * .66f), size * .12f)) g.FillPath(brush, p);
                break;
            case "return":
                g.DrawArc(pen, x + size * .12f, y + size * .15f, size * .72f, size * .7f, 205, 240);
                using (var p = new GraphicsPath())
                {
                    p.AddLines(new[] { new PointF(x + size * .09f, y + size * .33f), new PointF(x + size * .11f, y + size * .65f), new PointF(x + size * .42f, y + size * .52f) });
                    g.DrawPath(pen, p);
                }
                break;
            case "refresh":
                DrawRefreshMark(g, x, y, size, brush);
                break;
            case "sparkle":
                g.DrawLine(pen, x + size * .3f, y + size * .16f, x + size * .3f, y + size * .72f);
                g.DrawLine(pen, x + size * .04f, y + size * .44f, x + size * .55f, y + size * .44f);
                g.DrawLine(pen, x + size * .74f, y + size * .54f, x + size * .74f, y + size * .98f);
                g.DrawLine(pen, x + size * .56f, y + size * .76f, x + size * .93f, y + size * .76f);
                break;
            case "download":
                g.DrawLine(pen, x + size * .5f, y + size * .08f, x + size * .5f, y + size * .62f);
                g.DrawLines(pen, new[] { new PointF(x + size * .28f, y + size * .42f), new PointF(x + size * .50f, y + size * .64f), new PointF(x + size * .72f, y + size * .42f) });
                g.DrawLines(pen, new[] { new PointF(x + size * .12f, y + size * .68f), new PointF(x + size * .12f, y + size * .88f), new PointF(x + size * .88f, y + size * .88f), new PointF(x + size * .88f, y + size * .68f) });
                break;
            case "folder":
                g.DrawLines(pen, new[] { new PointF(x + size * .08f, y + size * .33f), new PointF(x + size * .40f, y + size * .33f), new PointF(x + size * .48f, y + size * .20f), new PointF(x + size * .88f, y + size * .20f), new PointF(x + size * .88f, y + size * .78f), new PointF(x + size * .12f, y + size * .78f), new PointF(x + size * .12f, y + size * .31f) });
                break;
            case "exit":
                g.DrawLines(pen, new[] { new PointF(x + size * .46f, y + size * .13f), new PointF(x + size * .14f, y + size * .13f), new PointF(x + size * .14f, y + size * .86f), new PointF(x + size * .46f, y + size * .86f) });
                g.DrawLine(pen, x + size * .40f, y + size * .5f, x + size * .92f, y + size * .5f);
                g.DrawLines(pen, new[] { new PointF(x + size * .72f, y + size * .30f), new PointF(x + size * .92f, y + size * .50f), new PointF(x + size * .72f, y + size * .70f) });
                break;
            case "minimize":
                g.DrawLine(pen, x + size * .20f, y + size * .5f, x + size * .80f, y + size * .5f);
                break;
            case "maximize":
                g.DrawRectangle(pen, x + size * .22f, y + size * .22f, size * .56f, size * .56f);
                break;
            case "restore":
                g.DrawRectangle(pen, x + size * .18f, y + size * .30f, size * .50f, size * .50f);
                g.DrawLines(pen, new[] { new PointF(x + size * .32f, y + size * .24f), new PointF(x + size * .78f, y + size * .24f), new PointF(x + size * .78f, y + size * .68f) });
                break;
            case "close":
                g.DrawLine(pen, x + size * .24f, y + size * .24f, x + size * .76f, y + size * .76f);
                g.DrawLine(pen, x + size * .76f, y + size * .24f, x + size * .24f, y + size * .76f);
                break;
        }
    }
}

internal static class TextGdi
{
    public static float FontSize(float controlHeight) => Math.Clamp(controlHeight * 0.34f, 12.5f, 17.5f);
}
