using System.Drawing.Drawing2D;

namespace licinm.Controls;

public sealed class SoftToggle : CheckBox
{
    private bool _hover;

    // 五个偏好开关都画在深色侧栏上；整行底色必须取自同一块 RailSurface，否则会出现白色矩形补丁。
    public Color SurfaceColor { get; set; } = Color.FromArgb(13, 65, 67);
    /// <summary>鼠标悬停时覆盖在整行底部的淡色。侧栏上仅叠一层很淡的白色，不改变控件底色。</summary>
    public Color HoverTint { get; set; } = Color.FromArgb(18, 255, 255, 255);
    public Color PillOnColor { get; set; } = Color.FromArgb(255, 191, 143);
    public Color PillOffColor { get; set; } = Color.FromArgb(43, 87, 88);
    public Color TitleColor { get; set; } = Color.FromArgb(233, 244, 238);
    public Color HintColor { get; set; } = Color.FromArgb(160, 191, 183);
    public string Title { get; set; } = "";
    public string Hint { get; set; } = "";

    public SoftToggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        BackColor = SurfaceColor;
        ForeColor = TitleColor;
        Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = DeviceDpi / 96f * UiScale.Zoom;
        g.Clear(SurfaceColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(s, s);
        float w = ClientSize.Width / s;
        float h = ClientSize.Height / s;
        if (_hover && Enabled)
        {
            using var hoverPath = UiPaint.Round(new RectangleF(0.5f, 1f, w - 1f, h - 2f), 10f);
            using var hoverBrush = new SolidBrush(HoverTint);
            g.FillPath(hoverBrush, hoverPath);
        }
        if (Focused && ShowFocusCues)
        {
            using var focusPath = UiPaint.Round(new RectangleF(1.5f, 2f, w - 3f, h - 4f), 9f);
            using var focusPen = new Pen(Color.FromArgb(165, PillOnColor), 1.2f) { DashStyle = DashStyle.Dot };
            g.DrawPath(focusPen, focusPath);
        }
        float pillW = 36f, pillH = 20f, pillX = w - pillW - 4f, pillY = (h - pillH) / 2f;
        Color pillColor = !Enabled ? Color.FromArgb(40, 84, 87) : Checked ? PillOnColor : PillOffColor;
        using (var pillPath = UiPaint.Round(new RectangleF(pillX, pillY, pillW, pillH), pillH / 2f))
        using (var pillBrush = new SolidBrush(pillColor))
            g.FillPath(pillBrush, pillPath);
        float knobD = pillH - 5f;
        float knobX = Checked ? pillX + pillW - knobD - 2.5f : pillX + 2.5f;
        using (var knobBrush = new SolidBrush(Enabled ? Color.FromArgb(250, 253, 249) : Color.FromArgb(160, 194, 187)))
            g.FillEllipse(knobBrush, knobX, pillY + 2.5f, knobD, knobD);
        Color title = Enabled ? TitleColor : Color.FromArgb(133, 168, 164);
        Color hint = Enabled ? HintColor : Color.FromArgb(104, 142, 140);
        using var titleFont = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var hintFont = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var tb = new SolidBrush(title);
        using var hb = new SolidBrush(hint);
        using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        float textW = pillX - 10f;
        g.DrawString(Title, titleFont, tb, new RectangleF(6f, 3f, textW, h * .48f), sf);
        g.DrawString(Hint, hintFont, hb, new RectangleF(6f, h * .47f, textW, h * .43f), sf);
    }
}
