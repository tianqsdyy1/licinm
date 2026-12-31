using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace licinm.Controls;

/// <summary>
/// 自绘控件共用的 GDI+ 小工具。只返回路径、颜色或绘制内容，不持有窗体状态。
/// 这里的坐标都沿用调用方的逻辑像素；DPI 缩放由具体控件的 OnPaint 统一先做。
/// </summary>
internal static class UiPaint
{
    /// <summary>
    /// 生成圆角矩形路径，供填充、描边、裁剪或窗口装饰反复使用；调用方负责 Dispose 返回值。
    /// radius 是逻辑像素的四分之一圆半径，直径 d 最多取矩形短边，避免圆角大于控件本身。
    /// 四个 arc 依次对应左上、右上、右下、左下，最后闭合路径。
    /// </summary>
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

    /// <summary>
    /// 按 t（0 到 1）在 a、b 两个颜色间做线性插值，连 alpha 通道一起混合。
    /// 波形条的段落渐变色、禁用态底色和选中态颜色都复用这个方法；t 会被截到有效范围。
    /// </summary>
    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
}

/// <summary>
/// Lisrain 软件内的通用自绘按钮。它继承 WinForms 的 <see cref="Button"/>，点击、键盘回车、Tab 焦点和
/// 无障碍树仍由系统控件提供；外观则完全由本类用 GDI+ 绘制，不跟随系统默认按钮主题。
/// 主要操作按钮、侧栏文字按钮、标题栏窗口按钮和更新按钮都是它，具体配色由
/// MainWindow.ConfigureActionButton / ConfigureRailButton / ConfigureWindowButton / ConfigureUpdateButton 设置。
/// 改按钮外观时先调这里的形状与状态优先级，再到 MainWindow 找对应 Configure 方法。
/// </summary>
public sealed class SoftButton : Button
{
    private bool _hover;
    private bool _pressed;

    // 以下五个颜色决定按钮每个交互状态的底色；优先级见 OnPaint：禁用 > 按下 > 悬停 > 普通。
    /// <summary>普通状态底色；主操作默认深青，调用方会改成暖桃或浅纸色。</summary>
    public Color FillColor { get; set; } = Color.FromArgb(22, 122, 124);
    /// <summary>鼠标在按钮上方且未按下时的底色。</summary>
    public Color HoverFillColor { get; set; } = Color.FromArgb(30, 142, 143);
    /// <summary>鼠标左键按住期间的底色；鼠标离开会同时清掉按下状态。</summary>
    public Color PressedFillColor { get; set; } = Color.FromArgb(15, 99, 103);
    /// <summary>圆角外轮廓线颜色；透明表示不描边，非透明时线宽固定为 1.4 逻辑像素。</summary>
    public Color OutlineColor { get; set; } = Color.Transparent;
    /// <summary>可用状态下的图标和文字颜色；图标线宽由该颜色画成。</summary>
    public Color TextColor { get; set; } = Color.White;
    /// <summary>禁用状态的底色和文字色，不可点击但仍保留布局与图标形状。</summary>
    public Color DisabledFillColor { get; set; } = Color.FromArgb(205, 220, 215);
    public Color DisabledTextColor { get; set; } = Color.FromArgb(122, 145, 139);
    /// <summary>按钮圆角半径，单位是 96 DPI 下的逻辑像素；绘制前会随控件 DPI 整体缩放。</summary>
    public int Radius { get; set; } = 14;
    /// <summary>DrawIcon 支持的图标名称；空串表示纯文字按钮，名字列表集中在 DrawIcon。</summary>
    public string Icon { get; set; } = "";
    /// <summary>图标占用的正方形逻辑边长；旁边的 9 像素间距也按逻辑像素计算。</summary>
    public float IconSize { get; set; } = 18f;
    /// <summary>主操作按钮需要更醒目的粗体文字；其余按钮保持常规字重。</summary>
    public bool BoldText { get; set; }

    /// <summary>
    /// 开启自绘所需样式并关闭系统 Button 的默认只画文字行为。FlatStyle 只是 WinForms 默认绘制路径的配置，
    /// 真正见到的外观全部来自下方 OnPaint；鼠标指针和键盘可选中性保留，供辅助阅读与 Tab 操作使用。
    /// </summary>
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

    /// <summary>
    /// 按钮完整重绘，绘制顺序固定：清底、圆角底板、可选描边、键盘焦点虚线、图标、文字。
    /// 所有几何量都按 96 DPI 逻辑像素写，再用当前控件 DPI 推出 s 统一缩放；不要在内部混入物理像素。
    /// </summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // s 把设计稿的逻辑像素换成本控件实际 DPI 的像素；Clear 用控件底色，避免透明抗锯齿边缘闪出旧图案。
        float s = DeviceDpi / 96f;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(s, s);
        float w = ClientSize.Width / s;
        float h = ClientSize.Height / s;
        // 圆角矩形四周各缩进 1 逻辑像素，给描边留出完整线宽，避免被控件边界裁掉一半。
        var rect = new RectangleF(1f, 1f, w - 2f, h - 2f);
        using var path = UiPaint.Round(rect, Radius);
        // 状态优先级：不可用最高，其次鼠标按下、悬停，最后普通底色；鼠标离开会清掉按下态。
        Color fill = !Enabled ? DisabledFillColor : _pressed ? PressedFillColor : _hover ? HoverFillColor : FillColor;
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        if (OutlineColor.A > 0)
        {
            using var pen = new Pen(OutlineColor, 1.4f);
            g.DrawPath(pen, path);
        }
        // 只有键盘操作要求显示焦点时才画内缩虚线圈，鼠标点击不弹焦点框；禁用按钮用较淡的文字色。
        if (Focused && ShowFocusCues)
        {
            using var focus = UiPaint.Round(new RectangleF(4f, 4f, w - 8f, h - 8f), Math.Max(2f, Radius - 3f));
            using var fp = new Pen(Color.FromArgb(125, Enabled ? TextColor : DisabledTextColor), 1.2f) { DashStyle = DashStyle.Dot };
            g.DrawPath(fp, focus);
        }
        // 图标与文字是同一行内容：先量文字，再把“图标宽 + 9 逻辑像素间距 + 文字宽”作为整体水平居中。
        // 文字用 GenericTypographic 测量和绘制，关闭额外留白；字体大小按逻辑高度计算并有上下限，保证小按钮可读。
        Color fg = Enabled ? TextColor : DisabledTextColor;
        float iconW = string.IsNullOrEmpty(Icon) ? 0f : IconSize + 9f;
        using var font = new Font("Microsoft YaHei UI", TextGdi.FontSize(h), BoldText ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        var textSize = g.MeasureString(Text ?? "", font, 1000, StringFormat.GenericTypographic);
        float totalW = iconW + textSize.Width;
        float contentX = Math.Max(4f, (w - totalW) / 2f);
        if (!string.IsNullOrEmpty(Icon))
        {
            // 图标框左上角位于文字内容左侧，垂直居中；画笔和画刷都取当前前景色，图标不会写死颜色。
            float ix = contentX;
            float iy = (h - IconSize) / 2f;
            using var iconPen = new Pen(fg, Math.Max(1.6f, IconSize * 0.11f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var iconBrush = new SolidBrush(fg);
            DrawIcon(g, Icon, ix, iy, IconSize, iconPen, iconBrush);
        }
        // 文字框紧贴在图标槽右侧；上下各放宽少量像素，避免微软雅黑的下伸部和上缘在紧框中受裁切。
        using var textBrush = new SolidBrush(fg);
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        var textRect = new RectangleF(contentX + iconW, -1f, totalW + 4f, h + 2f);
        g.DrawString(Text ?? "", font, textBrush, textRect, format);
    }

    // 历史比例常量，当前图标坐标直接使用各自的 0～1 比例，不依赖这个值。
    private const float ISGN = 0.5f;

    // 刷新图标由参考图取样成 18×19 的灰阶覆盖度，而不是用圆弧和折线临摹。
    // Lazy 让昂贵的逐像素初始化只在第一次真正绘制刷新图标时发生，并且全程共享一张只读蒙版。
    private const int RefreshMarkWidth = 18;
    private const int RefreshMarkHeight = 19;
    private static readonly Lazy<Bitmap> RefreshMark = new(CreateRefreshMark);

    /// <summary>
    /// 按参考图逐像素提取的灰阶覆盖度做成透明蒙版，保留左上折角箭头与圆环的原始轮廓；
    /// 绘制时只着色、不重画几何形状，并始终保持参考图的宽高比例。
    /// </summary>
    private static Bitmap CreateRefreshMark()
    {
        const string coverage =
            "00360000000000000000000000000000000069FF690000002C5F8074532A00000000000080FF800042BDFFFFFFFFFFFFAD380000000080FF8078FBFFEEAF747DA5EEFFFB7700000080FF82FBFB8B0D000000001780FBFF78000080FFDEDFD8BD8000000000000059FBFF3B0069FFFFFFFFFFDF0000000000000080FFB600003F46464646200000000000000020F8FB20000000000000000000000000000000AFFF554DEE4D00000000000000000000000092FF7B71FF8E00000000000000000000000087FF7859FFB6000000000000000000000000BDFF551DFFF220000000000000000000001DF8FB1D00AFFF9E000000000000000000009EFFAF000031F8FF71000000000000000066FFF82C00000066FFFF992A00000000209EFFFF66000000000066F8FFFFBA8B92B6FBFFF8630000000000000031A2F8FFFFFFFFF49E2A00000000000000000000134A63634613000000000000";
        // coverage 每字节对应一个像素的 alpha：00 透明、FF 完全不透明；RGB 固定白色，颜色留给绘制时的着色矩阵。
        // 坐标按“从左到右、从上到下”逐行写入，共 18×19=342 个像素，与参考图裁出的前景包围盒一致。
        var mask = new Bitmap(RefreshMarkWidth, RefreshMarkHeight, PixelFormat.Format32bppArgb);
        for (int i = 0; i < RefreshMarkWidth * RefreshMarkHeight; i++)
        {
            int alpha = Convert.ToInt32(coverage.Substring(i * 2, 2), 16);
            mask.SetPixel(i % RefreshMarkWidth, i / RefreshMarkWidth, Color.FromArgb(alpha, 255, 255, 255));
        }
        return mask;
    }

    /// <summary>
    /// 把白色刷新蒙版着色成当前按钮前景色并缩放进图标槽。GDI+ 的带 ImageAttributes 重载要求目标区域给三点：
    /// 左上、右上、左下，这里用它们保持原始 18:19 比例；若强行拉成正方形，箭头和圆环就会歪。
    /// 矩阵只缩放 RGB，alpha 保持原样，因此蒙版边缘的灰阶过渡不会变成实心白块；局部修改插值模式后恢复 Graphics 状态。
    /// </summary>
    private static void DrawRefreshMark(Graphics g, float x, float y, float size, Brush brush)
    {
        Color tint = brush is SolidBrush solid ? solid.Color : Color.White;
        var saved = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            // size 是图标槽的宽；高按 19/18 算，并在槽内垂直居中，防止改变 IconSize 后再次出现“歪”或压扁。
            float height = size * RefreshMarkHeight / RefreshMarkWidth;
            float top = y + (size - height) / 2f;
            var destination = new[]
            {
                new PointF(x, top),
                new PointF(x + size, top),
                new PointF(x, top + height)
            };
            var source = new RectangleF(0f, 0f, RefreshMarkWidth, RefreshMarkHeight);
            // ColorMatrix 为 5×5：前三行用当前颜色的归一化 R/G/B 分别缩放原通道，第四行保持 alpha=1，最后一行负责平移（此处无平移）。
            var tintMatrix = new ColorMatrix(new[]
            {
                new[] { tint.R / 255f, 0f, 0f, 0f, 0f },
                new[] { 0f, tint.G / 255f, 0f, 0f, 0f },
                new[] { 0f, 0f, tint.B / 255f, 0f, 0f },
                new[] { 0f, 0f, 0f, 1f, 0f },
                new[] { 0f, 0f, 0f, 0f, 1f }
            });
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(tintMatrix);
            g.DrawImage(RefreshMark.Value, destination, source, GraphicsUnit.Pixel, attributes);
        }
        finally { g.Restore(saved); }
    }

    /// <summary>
    /// SoftButton 的矢量/蒙版图标总表。参数 x、y、size 给出一个逻辑像素正方形槽，所有子坐标用 size 的比例表示，
    /// 因而同一个图标能随 IconSize 缩放而不用改数据。pen 画线条，brush 画实心形状，两者已由 OnPaint 取好前景色。
    /// 新增名称请同步 MainWindow 调用处与本表；"refresh" 是灰阶位图蒙版，其余为 GDI+ 几何路径。
    /// </summary>
    private static void DrawIcon(Graphics g, string icon, float x, float y, float size, Pen pen, Brush brush)
    {
        float c = size / 2f;
        switch (icon)
        {
            // 主操作按钮：播放=实心右指三角，停止=圆角方块，都由 brush 填充。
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
            // 交还/返回图标目前保留为备用矢量形状，与圆形回转箭头不同。
            case "return":
                g.DrawArc(pen, x + size * .12f, y + size * .15f, size * .72f, size * .7f, 205, 240);
                using (var p = new GraphicsPath())
                {
                    p.AddLines(new[] { new PointF(x + size * .09f, y + size * .33f), new PointF(x + size * .11f, y + size * .65f), new PointF(x + size * .42f, y + size * .52f) });
                    g.DrawPath(pen, p);
                }
                break;
            /* 刷新、检查、重连共用参考图轮廓蒙版；不要改成 DrawArc，否则会退回用户已否决的近似图标。 */
            case "refresh":
                DrawRefreshMark(g, x, y, size, brush);
                break;
            // sparkle 是“自动修复无声”的星芒，由一长一短两组交叉线组成。
            case "sparkle":
                g.DrawLine(pen, x + size * .3f, y + size * .16f, x + size * .3f, y + size * .72f);
                g.DrawLine(pen, x + size * .04f, y + size * .44f, x + size * .55f, y + size * .44f);
                g.DrawLine(pen, x + size * .74f, y + size * .54f, x + size * .74f, y + size * .98f);
                g.DrawLine(pen, x + size * .56f, y + size * .76f, x + size * .93f, y + size * .76f);
                break;
            // 更新按钮在下载/安装阶段使用：向下箭头加底部托盘折线。
            case "download":
                g.DrawLine(pen, x + size * .5f, y + size * .08f, x + size * .5f, y + size * .62f);
                g.DrawLines(pen, new[] { new PointF(x + size * .28f, y + size * .42f), new PointF(x + size * .50f, y + size * .64f), new PointF(x + size * .72f, y + size * .42f) });
                g.DrawLines(pen, new[] { new PointF(x + size * .12f, y + size * .68f), new PointF(x + size * .12f, y + size * .88f), new PointF(x + size * .88f, y + size * .88f), new PointF(x + size * .88f, y + size * .68f) });
                break;
            // 侧栏底部三个文字按钮：运行日志=文件夹，退出=带门框的箭头，卸载=垃圾桶。
            case "folder":
                g.DrawLines(pen, new[] { new PointF(x + size * .08f, y + size * .33f), new PointF(x + size * .40f, y + size * .33f), new PointF(x + size * .48f, y + size * .20f), new PointF(x + size * .88f, y + size * .20f), new PointF(x + size * .88f, y + size * .78f), new PointF(x + size * .12f, y + size * .78f), new PointF(x + size * .12f, y + size * .31f) });
                break;
            case "exit":
                g.DrawLines(pen, new[] { new PointF(x + size * .46f, y + size * .13f), new PointF(x + size * .14f, y + size * .13f), new PointF(x + size * .14f, y + size * .86f), new PointF(x + size * .46f, y + size * .86f) });
                g.DrawLine(pen, x + size * .40f, y + size * .5f, x + size * .92f, y + size * .5f);
                g.DrawLines(pen, new[] { new PointF(x + size * .72f, y + size * .30f), new PointF(x + size * .92f, y + size * .50f), new PointF(x + size * .72f, y + size * .70f) });
                break;
            case "trash":
                g.DrawLine(pen, x + size * .12f, y + size * .27f, x + size * .88f, y + size * .27f);
                g.DrawLines(pen, new[] { new PointF(x + size * .36f, y + size * .26f), new PointF(x + size * .39f, y + size * .12f), new PointF(x + size * .61f, y + size * .12f), new PointF(x + size * .64f, y + size * .26f) });
                g.DrawLines(pen, new[] { new PointF(x + size * .23f, y + size * .28f), new PointF(x + size * .30f, y + size * .87f), new PointF(x + size * .70f, y + size * .87f), new PointF(x + size * .77f, y + size * .28f) });
                g.DrawLine(pen, x + size * .42f, y + size * .43f, x + size * .44f, y + size * .72f);
                g.DrawLine(pen, x + size * .58f, y + size * .43f, x + size * .56f, y + size * .72f);
                break;
            // 自绘标题区的窗口控制：现在实际绑定 minimize 与 close；maximize/restore 只作为备用图标保留。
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

/// <summary>
/// 文字按钮的字号规则独立成一处：OnPaint 已把高度换算成逻辑像素，所以这里返回的是逻辑像素字号。
/// 0.34 倍高度让按钮文字随控件缩放，12.5～17.5 的夹取避免过小不可读或大按钮字大到压到边缘。
/// </summary>
internal static class TextGdi
{
    public static float FontSize(float controlHeight) => Math.Clamp(controlHeight * 0.34f, 12.5f, 17.5f);
}
