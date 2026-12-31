using System.Drawing.Drawing2D;

namespace licinm.Controls;

/// <summary>
/// 侧栏“接管哪一台”的自绘下拉选择器。它本身是一个真正接收鼠标/键盘的 WinForms <see cref="Control"/>：
/// 收起时由本类画圆角选择框，展开时临时显示一个主题化的 <see cref="ContextMenuStrip"/>。
/// 设备名称和选中项由 MainWindow.UpdateDeviceRoster 填入；这里只负责展示、选择和发出 SelectedIndexChanged，
/// 不访问蓝牙服务。重新设计下拉外观时要同时改 OnPaint（收起）和 OpenMenu/PickerColors（展开）。
/// </summary>
public sealed class DevicePicker : Control
{
    // 设备名列表和当前索引是控件自己的轻量视图数据；真正的设备对象、服务连接与偏好仍由 MainWindow/PlaybackService 持有。
    private readonly List<string> _items = new();
    private ContextMenuStrip? _menu;
    private int _selectedIndex = -1;
    private bool _hover;
    // _dropped 在 _menu.Show 同步阻塞期间为真，用来在未弹出菜单时也绘制高亮边框；Show 返回后立即复位并重绘。
    private bool _dropped;

    /// <summary>选择框关闭时的内部底色，当前对应侧栏上的深青输入框。</summary>
    public Color SurfaceColor { get; set; } = Color.FromArgb(22, 68, 72);
    /// <summary>普通状态 1.25 逻辑像素圆角描边色。</summary>
    public Color OutlineColor { get; set; } = Color.FromArgb(64, 105, 104);
    /// <summary>鼠标悬停、拥有焦点或下拉菜单打开时的描边高亮色。</summary>
    public Color HoverOutlineColor { get; set; } = Color.FromArgb(125, 184, 171);
    /// <summary>已选中可用设备时的名称颜色。</summary>
    public Color TextColor { get; set; } = Color.FromArgb(226, 241, 234);
    /// <summary>尚未选择、设备离线或禁用时显示占位文字的颜色。</summary>
    public Color PlaceholderColor { get; set; } = Color.FromArgb(170, 200, 191);
    /// <summary>没有选中项时显示的说明文字，由 MainWindow 按搜索/离线/已接通状态更新。</summary>
    public string Placeholder { get; set; } = "";

    /// <summary>启用双缓冲与自绘，可获焦且进入 Tab 顺序；下拉菜单字体使用默认辅助主题，与主框逻辑字号不同。</summary>
    public DevicePicker()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        BackColor = SurfaceColor;
        Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    public event EventHandler? SelectedIndexChanged;

    /// <summary>当前列表里可选择的设备名数量，不含占位文字。</summary>
    public int Count => _items.Count;
    /// <summary>
    /// 选中项下标，-1 表示没有选中。传入越界值会被折成 -1；变化时立即重绘并对订阅者触发 SelectedIndexChanged。
    /// 用代码同步选择时，调用方要用自己的 _suppressSelection 防止把程序更新当成用户主动选择。
    /// </summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int next = value >= 0 && value < _items.Count ? value : -1;
            if (_selectedIndex == next) return;
            _selectedIndex = next;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// 用最新设备名替换整个列表，并按 selectedIndex 校准选中项，不触发 SelectedIndexChanged。
    /// 旧菜单项缓存了上一轮文案与下标，所以同时销毁 _menu，下一次展开时再按新列表懒创建。
    /// </summary>
    public void SetItems(IEnumerable<string> items, int selectedIndex)
    {
        _items.Clear();
        _items.AddRange(items);
        _selectedIndex = selectedIndex >= 0 && selectedIndex < _items.Count ? selectedIndex : -1;
        if (_menu != null)
        {
            _menu.Dispose();
            _menu = null;
        }
        Invalidate();
    }

    // 这些重写只驱动外观状态或打开菜单，不改变父级 MainWindow 保存的设备和连接状态。
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    // 控件被禁用时清掉悬停高亮并关闭已经展开的菜单，避免看着还能选。
    protected override void OnEnabledChanged(EventArgs e) { _hover = false; if (!Enabled) _menu?.Close(); Invalidate(); base.OnEnabledChanged(e); }
    // 左键按下先让本控件取得键盘焦点，再在下方弹出列表；右键不处理。
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left && Enabled) { Focus(); OpenMenu(); } base.OnMouseDown(e); }
    // 键盘可达性：下方向键、空格或回车打开选项；菜单自身继续使用系统方向键/回车导航。
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
        {
            OpenMenu();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    /// <summary>
    /// 按需创建并弹出下拉菜单。菜单底色、文字色、内边距都在这里与 PickerColors 中单独配置，
    /// 不会自动继承 DevicePicker 的 SurfaceColor；若改侧栏配色，要同时改 OnPaint 和这两处菜单颜色。
    /// 每项用捕获的 index 回写 SelectedIndex，菜单是临时 UI，不保存设备 ID 或对象。
    /// </summary>
    private void OpenMenu()
    {
        if (!Enabled || _items.Count == 0) return;
        if (_menu == null)
        {
            _menu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = false,
                BackColor = Color.FromArgb(21, 64, 68),
                ForeColor = Color.FromArgb(226, 241, 234),
                Padding = new Padding(4),
                Font = new Font("Microsoft YaHei UI", 10.5f),
                Renderer = new ToolStripProfessionalRenderer(new PickerColors())
            };
            for (int i = 0; i < _items.Count; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(_items[i])
                {
                    ForeColor = Color.FromArgb(226, 241, 234),
                    BackColor = Color.FromArgb(21, 64, 68),
                    Padding = new Padding(5, 6, 5, 6)
                };
                item.Click += (_, _) => SelectedIndex = index;
                _menu.Items.Add(item);
            }
        }
        _dropped = true;
        try { _menu.Show(this, new Point(0, Height + 4)); }
        finally { _dropped = false; Invalidate(); }
    }

    /// <summary>
    /// 绘制收起的设备选择框：清透明底色→圆角填充→焦点/悬停描边→选中名称或占位文字→右侧下拉箭头。
    /// 选中真实设备且可用时用 TextColor；占位、禁用或未选中时用较淡的 PlaceholderColor，名称过长在尾部显示省略号。
    /// 此处坐标会先乘 DeviceDpi/96，所以圆角、字体和箭头都与 MainWindow.LayoutControls 给的物理 Bounds 对齐。
    /// </summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // 与其它自绘控件一致：先清局部底色防残影，再用 s 把逻辑设计尺寸映射到本显示器 DPI。
        float s = DeviceDpi / 96f;
        g.Clear(SurfaceColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(s, s);
        float w = ClientSize.Width / s, h = ClientSize.Height / s;
        // 四周内缩 1 逻辑像素留描边；圆角半径 12。禁用时把底色向 BackColor 混合一半，作为不可操作的视觉提示。
        var rect = new RectangleF(1f, 1f, w - 2f, h - 2f);
        using var path = UiPaint.Round(rect, 12f);
        using var fill = new SolidBrush(Enabled ? SurfaceColor : UiPaint.Mix(SurfaceColor, BackColor, .5f));
        g.FillPath(fill, path);
        // 三种活动状态共用高亮描边：键盘焦点、鼠标悬停、或下拉菜单正展开（_dropped）。
        Color outline = Focused || _hover || _dropped ? HoverOutlineColor : OutlineColor;
        using var pen = new Pen(outline, 1.25f);
        g.DrawPath(pen, path);
        // 文字框左右留白：左 16 逻辑像素，右侧留出 50 给箭头和点击安全距离；垂直居中，过长省略而不压箭头。
        string text = _selectedIndex >= 0 ? _items[_selectedIndex] : Placeholder;
        bool muted = _selectedIndex < 0 || !Enabled;
        Color fg = muted ? PlaceholderColor : TextColor;
        using var font = new Font("Microsoft YaHei UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(fg);
        using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(text ?? "", font, brush, new RectangleF(16f, 0f, w - 50f, h), sf);
        // 右侧箭头是两段圆头折线组成的向下 V；以控件中心高度为准向下微调 2 像素，禁用时用暗青色。
        using var arrow = new Pen(Enabled ? Color.FromArgb(169, 205, 195) : Color.FromArgb(88, 127, 124), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float ax = w - 26f, ay = h / 2f - 2f;
        g.DrawLines(arrow, new[] { new PointF(ax, ay), new PointF(ax + 4.5f, ay + 4.5f), new PointF(ax + 9f, ay) });
    }

    /// <summary>控件销毁时同时释放可能懒创建、仍存活的菜单以及基类字体；_items 只是字符串列表，无额外非托管资源。</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) { _menu?.Dispose(); Font.Dispose(); }
        base.Dispose(disposing);
    }

    /// <summary>
    /// 下拉菜单使用的 WinForms 菜单配色表。它只影响展开的 ContextMenuStrip：
    /// 菜单底/左侧留白区是比选择框更深的青黑，高亮项是稍亮的蓝绿，边框是灰青；菜单项边框透明避免双线。
    /// 这些颜色没有引用 DevicePicker 的属性，换肤时不能漏改这里。
    /// </summary>
    private sealed class PickerColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected => Color.FromArgb(36, 94, 96);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(36, 94, 96);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(36, 94, 96);
        public override Color MenuBorder => Color.FromArgb(63, 105, 104);
        public override Color ToolStripDropDownBackground => Color.FromArgb(21, 64, 68);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color ImageMarginGradientBegin => Color.FromArgb(21, 64, 68);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(21, 64, 68);
        public override Color ImageMarginGradientEnd => Color.FromArgb(21, 64, 68);
    }
}
