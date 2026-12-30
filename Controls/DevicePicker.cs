using System.Drawing.Drawing2D;

namespace licinm.Controls;

public sealed class DevicePicker : Control
{
    private readonly List<string> _items = new();
    private ContextMenuStrip? _menu;
    private int _selectedIndex = -1;
    private bool _hover;
    private bool _dropped;

    public Color SurfaceColor { get; set; } = Color.FromArgb(22, 68, 72);
    public Color OutlineColor { get; set; } = Color.FromArgb(64, 105, 104);
    public Color HoverOutlineColor { get; set; } = Color.FromArgb(125, 184, 171);
    public Color TextColor { get; set; } = Color.FromArgb(226, 241, 234);
    public Color PlaceholderColor { get; set; } = Color.FromArgb(170, 200, 191);
    public string Placeholder { get; set; } = "";

    public DevicePicker()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        BackColor = SurfaceColor;
        Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    public event EventHandler? SelectedIndexChanged;

    public int Count => _items.Count;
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

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hover = false; if (!Enabled) _menu?.Close(); Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left && Enabled) { Focus(); OpenMenu(); } base.OnMouseDown(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
        {
            OpenMenu();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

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

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = DeviceDpi / 96f * UiScale.Zoom;
        g.Clear(SurfaceColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(s, s);
        float w = ClientSize.Width / s, h = ClientSize.Height / s;
        var rect = new RectangleF(1f, 1f, w - 2f, h - 2f);
        using var path = UiPaint.Round(rect, 12f);
        using var fill = new SolidBrush(Enabled ? SurfaceColor : UiPaint.Mix(SurfaceColor, BackColor, .5f));
        g.FillPath(fill, path);
        Color outline = Focused || _hover || _dropped ? HoverOutlineColor : OutlineColor;
        using var pen = new Pen(outline, 1.25f);
        g.DrawPath(pen, path);
        string text = _selectedIndex >= 0 ? _items[_selectedIndex] : Placeholder;
        bool muted = _selectedIndex < 0 || !Enabled;
        Color fg = muted ? PlaceholderColor : TextColor;
        using var font = new Font("Microsoft YaHei UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(fg);
        using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(text ?? "", font, brush, new RectangleF(16f, 0f, w - 50f, h), sf);
        using var arrow = new Pen(Enabled ? Color.FromArgb(169, 205, 195) : Color.FromArgb(88, 127, 124), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float ax = w - 26f, ay = h / 2f - 2f;
        g.DrawLines(arrow, new[] { new PointF(ax, ay), new PointF(ax + 4.5f, ay + 4.5f), new PointF(ax + 9f, ay) });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _menu?.Dispose(); Font.Dispose(); }
        base.Dispose(disposing);
    }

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
