using System.Drawing.Drawing2D;

namespace licinm.Controls;

/// <summary>
/// 左侧偏好区使用的自绘开关。继承 <see cref="CheckBox"/> 保留点击切换、Checked、键盘和无障碍行为，
/// 但外观不是系统复选框：整行是两行文字加右侧胶囊轨道，由本类用 GDI+ 完全绘制。
/// MainWindow.BuildControls/ConfigureToggle 创建文案、绑定偏好事件并设置底色；改尺寸看 MainWindow.LayoutControls。
/// </summary>
public sealed class SoftToggle : CheckBox
{
    private bool _hover;

    // 五个偏好开关都画在深色侧栏上；整行底色必须取自同一块 RailSurface，否则会出现白色矩形补丁。
    /// <summary>整行绘制底色；必须与父窗体在该处的背景一致，MainWindow.ConfigureToggle 会设为 RailSurface。</summary>
    public Color SurfaceColor { get; set; } = Color.FromArgb(13, 65, 67);
    /// <summary>鼠标悬停时覆盖在整行底部的淡色。侧栏上仅叠一层很淡的白色，不改变控件底色。</summary>
    public Color HoverTint { get; set; } = Color.FromArgb(18, 255, 255, 255);
    /// <summary>Checked 为真时右侧胶囊轨道的填充色，当前是暖桃色。</summary>
    public Color PillOnColor { get; set; } = Color.FromArgb(255, 191, 143);
    /// <summary>Checked 为假时右侧胶囊轨道的填充色，当前是比侧栏稍亮的青绿色。</summary>
    public Color PillOffColor { get; set; } = Color.FromArgb(43, 87, 88);
    /// <summary>第一行主标题颜色；第二行提示和禁用态另有更暗的固定色，见 OnPaint。</summary>
    public Color TitleColor { get; set; } = Color.FromArgb(233, 244, 238);
    /// <summary>第二行简短说明颜色，字号比标题小且不加粗。</summary>
    public Color HintColor { get; set; } = Color.FromArgb(160, 191, 183);
    /// <summary>上方主文案，由 MainWindow.ConfigureToggle 写入。</summary>
    public string Title { get; set; } = "";
    /// <summary>下方辅助文案，与 Title 分开绘制，以便两行使用不同字重与颜色。</summary>
    public string Hint { get; set; } = "";

    /// <summary>开启双缓冲和自绘，固定不由系统自动量尺寸；鼠标指针为手形，控件高度由调用方布局给出。</summary>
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

    /// <summary>
    /// 整行开关的完整绘制。顺序是：先铺与父级一致的底色，再画可选悬停底、键盘焦点圈、右侧胶囊和圆形滑块，
    /// 最后画左上方标题和左下方说明。所有尺寸先按控件 DPI 换成逻辑像素再绘制，和 MainWindow 的 P(...) 布局对应。
    /// </summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // s 是物理像素/逻辑像素比；清除整块 SurfaceColor 防止父级渐变透出矩形补丁，缩放后后续坐标一律是逻辑像素。
        float s = DeviceDpi / 96f;
        g.Clear(SurfaceColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(s, s);
        float w = ClientSize.Width / s;
        float h = ClientSize.Height / s;
        // 悬停底色只是叠在表面上的低透明度圆角层；禁用时不响应悬停，避免看起来仍能点。
        if (_hover && Enabled)
        {
            using var hoverPath = UiPaint.Round(new RectangleF(0.5f, 1f, w - 1f, h - 2f), 10f);
            using var hoverBrush = new SolidBrush(HoverTint);
            g.FillPath(hoverBrush, hoverPath);
        }
        // 只有键盘操作要求时才显示焦点提示，内缩的圆角虚线围绕整行，不会改变文字和轨道位置。
        if (Focused && ShowFocusCues)
        {
            using var focusPath = UiPaint.Round(new RectangleF(1.5f, 2f, w - 3f, h - 4f), 9f);
            using var focusPen = new Pen(Color.FromArgb(165, PillOnColor), 1.2f) { DashStyle = DashStyle.Dot };
            g.DrawPath(focusPen, focusPath);
        }
        // 胶囊固定 36×20，贴在整行右侧并留 4 像素右外边距；圆角取高度一半就是跑道形。关闭/开启/禁用三态颜色不同。
        float pillW = 36f, pillH = 20f, pillX = w - pillW - 4f, pillY = (h - pillH) / 2f;
        Color pillColor = !Enabled ? Color.FromArgb(40, 84, 87) : Checked ? PillOnColor : PillOffColor;
        using (var pillPath = UiPaint.Round(new RectangleF(pillX, pillY, pillW, pillH), pillH / 2f))
        using (var pillBrush = new SolidBrush(pillColor))
            g.FillPath(pillBrush, pillPath);
        // 圆形滑块直径 = 胶囊高减 5，上下左右各留 2.5；关闭靠左、开启滑到右端，状态完全由 Checked 决定。
        float knobD = pillH - 5f;
        float knobX = Checked ? pillX + pillW - knobD - 2.5f : pillX + 2.5f;
        using (var knobBrush = new SolidBrush(Enabled ? Color.FromArgb(250, 253, 249) : Color.FromArgb(160, 194, 187)))
            g.FillEllipse(knobBrush, knobX, pillY + 2.5f, knobD, knobD);
        // 文字颜色分为可用/禁用两组；点击区、文字和右侧滑块都属于同一个 CheckBox，没有单独的小子控件。
        Color title = Enabled ? TitleColor : Color.FromArgb(133, 168, 164);
        Color hint = Enabled ? HintColor : Color.FromArgb(104, 142, 140);
        // 字体的 GraphicsUnit.Pixel 配合已缩放的 Graphics：13.5 与 11 都是逻辑像素字号，而非磅值。
        using var titleFont = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var hintFont = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var tb = new SolidBrush(title);
        using var hb = new SolidBrush(hint);
        using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        // 文案可用宽度截止到胶囊左侧 10 像素；放不下时尾部省略，绝不覆盖右侧滑块。
        float textW = pillX - 10f;
        g.DrawString(Title, titleFont, tb, new RectangleF(6f, 3f, textW, h * .48f), sf);
        g.DrawString(Hint, hintFont, hb, new RectangleF(6f, h * .47f, textW, h * .43f), sf);
    }
}
