using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace AsusFanStudio;

internal static class M3Draw
{
    public static float Scale(Control c) => Math.Max(1f, c.DeviceDpi / 96f);

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static GraphicsPath RoundRectCorners(RectangleF r, float tl, float tr, float br, float bl)
    {
        var path = new GraphicsPath();
        float maxR = Math.Min(r.Width, r.Height) / 2f;
        tl = Math.Clamp(tl, 0f, maxR);
        tr = Math.Clamp(tr, 0f, maxR);
        br = Math.Clamp(br, 0f, maxR);
        bl = Math.Clamp(bl, 0f, maxR);

        if (tl > 0.5f) path.AddArc(r.X, r.Y, tl * 2f, tl * 2f, 180, 90);
        else path.AddLine(r.X, r.Y, r.X, r.Y);

        if (tr > 0.5f) path.AddArc(r.Right - tr * 2f, r.Y, tr * 2f, tr * 2f, 270, 90);
        else path.AddLine(r.Right, r.Y, r.Right, r.Y);

        if (br > 0.5f) path.AddArc(r.Right - br * 2f, r.Bottom - br * 2f, br * 2f, br * 2f, 0, 90);
        else path.AddLine(r.Right, r.Bottom, r.Right, r.Bottom);

        if (bl > 0.5f) path.AddArc(r.X, r.Bottom - bl * 2f, bl * 2f, bl * 2f, 90, 90);
        else path.AddLine(r.X, r.Bottom, r.X, r.Bottom);

        path.CloseFigure();
        return path;
    }

    public static void Setup(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }
}

internal interface IM3Themeable
{
    void ApplyTheme(M3Theme theme);
}

internal sealed class M3Card : Panel, IM3Themeable
{
    M3Theme _theme = M3Theme.Light;
    bool _elevated = true;
    int _radiusDp = 16;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Elevated
    {
        get => _elevated;
        set { _elevated = value; UpdateBackColor(); Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int RadiusDp
    {
        get => _radiusDp;
        set { _radiusDp = value; Invalidate(); }
    }

    public M3Card()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        UpdateBackColor();
    }

    void UpdateBackColor()
    {
        BackColor = _elevated ? _theme.SurfaceContainerLow : _theme.SurfaceContainer;
    }

    public void ApplyTheme(M3Theme theme)
    {
        _theme = theme;
        UpdateBackColor();
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Color parentBg = Parent?.BackColor ?? _theme.Surface;
        using (var b = new SolidBrush(parentBg))
            e.Graphics.FillRectangle(b, ClientRectangle);

        M3Draw.Setup(e.Graphics);
        float s = M3Draw.Scale(this);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        if (rect.Width <= 2 || rect.Height <= 2) return;

        using var path = M3Draw.RoundRect(rect, _radiusDp * s);
        using var fill = new SolidBrush(BackColor);
        e.Graphics.FillPath(fill, path);

        using var pen = new Pen(_theme.OutlineVariant, 1f);
        e.Graphics.DrawPath(pen, path);
    }
}

internal enum M3ButtonKind { Filled, Tonal, Outlined }

internal sealed class M3Button : Button, IM3Themeable
{
    M3Theme _theme = M3Theme.Light;
    M3ButtonKind _kind = M3ButtonKind.Tonal;
    Color? _customFill;
    Color? _customFg;
    bool _hover;
    bool _pressed;
    bool _pill = true;
    int _radiusDp = 12;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public M3ButtonKind Kind
    {
        get => _kind;
        set { _kind = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color? CustomFill
    {
        get => _customFill;
        set { _customFill = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color? CustomFg
    {
        get => _customFg;
        set { _customFg = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Pill
    {
        get => _pill;
        set { _pill = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int RadiusDp
    {
        get => _radiusDp;
        set { _radiusDp = value; Invalidate(); }
    }

    public M3Button()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
    }

    public void ApplyTheme(M3Theme theme)
    {
        _theme = theme;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color parentBg = Parent?.BackColor ?? _theme.Surface;
        using (var clear = new SolidBrush(parentBg))
            e.Graphics.FillRectangle(clear, ClientRectangle);

        M3Draw.Setup(e.Graphics);
        float s = M3Draw.Scale(this);
        var rect = new RectangleF(1f, 1f, Width - 2.5f, Height - 2.5f);
        if (rect.Width <= 2 || rect.Height <= 2) return;

        float rad = _pill ? rect.Height / 2f : _radiusDp * s;
        using var path = M3Draw.RoundRect(rect, rad);

        Color fill, fg;
        Color? stroke = null;
        if (_customFill.HasValue)
        {
            fill = _customFill.Value;
            fg = _customFg ?? Color.White;
        }
        else
        {
            switch (_kind)
            {
                case M3ButtonKind.Filled:
                    fill = _theme.Primary;
                    fg = _theme.OnPrimary;
                    break;
                case M3ButtonKind.Outlined:
                    fill = _theme.SurfaceContainerLow;
                    fg = _theme.OnSurface;
                    stroke = _theme.OutlineVariant;
                    break;
                default: // Tonal
                    fill = _theme.SecondaryContainer;
                    fg = _theme.OnSecondaryContainer;
                    break;
            }
        }

        if (!Enabled)
        {
            fill = Palette.Blend(parentBg, _theme.OnSurface, 0.08f);
            fg = Palette.Soft(_theme.OnSurface, 100);
            if (stroke.HasValue) stroke = Palette.Soft(_theme.OutlineVariant, 120);
        }
        else if (_pressed)
        {
            fill = Palette.Blend(fill, fg, 0.14f);
        }
        else if (_hover)
        {
            fill = Palette.Blend(fill, fg, 0.08f);
        }

        using (var fb = new SolidBrush(fill))
            e.Graphics.FillPath(fb, path);

        if (stroke.HasValue)
        {
            using var sp = new Pen(stroke.Value, 1f);
            e.Graphics.DrawPath(sp, path);
        }

        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            Rectangle.Round(rect),
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (Focused && ShowFocusCues)
        {
            var fr = RectangleF.Inflate(rect, -1.5f, -1.5f);
            using var fp = M3Draw.RoundRect(fr, Math.Max(2f, rad - 1.5f));
            using var pen = new Pen(_theme.Primary, 1.5f);
            e.Graphics.DrawPath(pen, fp);
        }
    }
}

internal sealed class M3Switch : CheckBox, IM3Themeable
{
    M3Theme _theme = M3Theme.Light;
    bool _hover;
    bool _pressed;

    public M3Switch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        Text = string.Empty;
        Cursor = Cursors.Hand;
        Size = new Size(50, 28);
    }

    public void ApplyTheme(M3Theme theme)
    {
        _theme = theme;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color parentBg = Parent?.BackColor ?? _theme.SurfaceContainerLow;
        using (var clear = new SolidBrush(parentBg))
            e.Graphics.FillRectangle(clear, ClientRectangle);

        M3Draw.Setup(e.Graphics);
        float s = M3Draw.Scale(this);
        float tw = Math.Min(Width - 4f, 48f * s);
        float th = Math.Min(Height - 4f, 26f * s);
        float tx = (Width - tw) / 2f;
        float ty = (Height - th) / 2f;
        var trackRect = new RectangleF(tx, ty, tw, th);

        using var trackPath = M3Draw.RoundRect(trackRect, th / 2f);
        if (Checked)
        {
            Color trackFill = _pressed ? Palette.Blend(_theme.Primary, _theme.OnPrimary, 0.14f)
                : _hover ? Palette.Blend(_theme.Primary, _theme.OnPrimary, 0.07f)
                : _theme.Primary;
            using var b = new SolidBrush(trackFill);
            e.Graphics.FillPath(b, trackPath);
        }
        else
        {
            Color trackFill = _hover ? _theme.SurfaceContainerHigh : _theme.SurfaceContainerHighest;
            using var b = new SolidBrush(trackFill);
            e.Graphics.FillPath(b, trackPath);
            using var p = new Pen(_theme.Outline, Math.Max(1.4f, 1.5f * s));
            e.Graphics.DrawPath(p, trackPath);
        }

        // M3 thumb: larger when Checked, compact when Unchecked
        float thumbSize = Checked ? (_pressed ? th - 4f : th - 6f) : (_pressed ? th - 8f : th - 12f);
        float margin = (th - thumbSize) / 2f;
        float thumbX = Checked ? (trackRect.Right - margin - thumbSize) : (trackRect.X + Math.Max(margin, 5f * s));
        float thumbY = trackRect.Y + (th - thumbSize) / 2f;
        var thumbRect = new RectangleF(thumbX, thumbY, thumbSize, thumbSize);

        if (_hover)
        {
            float halo = thumbSize + 8f * s;
            var haloRect = new RectangleF(thumbX - (halo - thumbSize) / 2f, thumbY - (halo - thumbSize) / 2f, halo, halo);
            using var hb = new SolidBrush(Palette.Soft(Checked ? _theme.Primary : _theme.OnSurface, 26));
            e.Graphics.FillEllipse(hb, haloRect);
        }

        Color thumbColor = Checked ? _theme.OnPrimary : _theme.Outline;
        using (var tb = new SolidBrush(thumbColor))
            e.Graphics.FillEllipse(tb, thumbRect);

        if (Checked)
        {
            // M3 checkmark inside active thumb
            using var pen = new Pen(_theme.Primary, Math.Max(1.6f, 1.8f * s))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            float cx = thumbRect.X + thumbRect.Width * 0.5f;
            float cy = thumbRect.Y + thumbRect.Height * 0.52f;
            float r = thumbRect.Width * 0.23f;
            e.Graphics.DrawLines(pen, new[]
            {
                new PointF(cx - r, cy),
                new PointF(cx - r * 0.25f, cy + r * 0.75f),
                new PointF(cx + r, cy - r * 0.65f)
            });
        }
    }
}

internal sealed class M3Chip : Control, IM3Themeable
{
    M3Theme _theme = M3Theme.Light;
    Color _chipBg;
    Color _chipFg;
    Color? _borderColor;
    bool _useCustom;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int HorizontalPadDp { get; set; } = 12;

    public M3Chip()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        Height = 28;
    }

    public void SetColors(Color bg, Color fg, Color? border = null)
    {
        _useCustom = true;
        _chipBg = bg;
        _chipFg = fg;
        _borderColor = border;
        Invalidate();
    }

    public void ResetToTheme()
    {
        _useCustom = false;
        Invalidate();
    }

    public void ApplyTheme(M3Theme theme)
    {
        _theme = theme;
        Invalidate();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        FitWidth();
        Invalidate();
    }

    public void FitWidth()
    {
        float s = M3Draw.Scale(this);
        var sz = TextRenderer.MeasureText(Text ?? string.Empty, Font, Size.Empty, TextFormatFlags.NoPadding);
        int w = Math.Max((int)Math.Ceiling(sz.Width + HorizontalPadDp * 2 * s), (int)Math.Ceiling(48 * s));
        if (Width != w) Width = w;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color parentBg = Parent?.BackColor ?? _theme.SurfaceContainerLow;
        using (var clear = new SolidBrush(parentBg))
            e.Graphics.FillRectangle(clear, ClientRectangle);

        M3Draw.Setup(e.Graphics);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        if (rect.Width <= 2 || rect.Height <= 2) return;

        Color bg = _useCustom ? _chipBg : _theme.SurfaceContainerHigh;
        Color fg = _useCustom ? _chipFg : _theme.OnSurfaceVariant;
        using var path = M3Draw.RoundRect(rect, rect.Height / 2f);
        using (var b = new SolidBrush(bg))
            e.Graphics.FillPath(b, path);

        if (_borderColor.HasValue)
        {
            using var p = new Pen(_borderColor.Value, 1f);
            e.Graphics.DrawPath(p, path);
        }

        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            Rectangle.Round(rect),
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

internal sealed class M3NumberBox : Panel, IM3Themeable
{
    readonly NumericUpDown _num = new();
    M3Theme _theme = M3Theme.Light;
    bool _focused;

    public event EventHandler ValueChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Minimum { get => (int)_num.Minimum; set => _num.Minimum = value; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum { get => (int)_num.Maximum; set => _num.Maximum = value; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Step { get => (int)_num.Increment; set => _num.Increment = value; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => (int)_num.Value;
        set => _num.Value = Math.Clamp(value, (int)_num.Minimum, (int)_num.Maximum);
    }

    public void SetAccessibleName(string name)
    {
        AccessibleName = name;
        _num.AccessibleName = name;
    }

    public M3NumberBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 36;

        _num.BorderStyle = BorderStyle.None;
        _num.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Regular);
        _num.TextAlign = HorizontalAlignment.Left;
        _num.ValueChanged += (s, e) => ValueChanged?.Invoke(this, e);
        _num.Enter += (s, e) => { _focused = true; Invalidate(); };
        _num.Leave += (s, e) => { _focused = false; Invalidate(); };
        Controls.Add(_num);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        float s = M3Draw.Scale(this);
        int padX = (int)Math.Round(10f * s);
        int top = Math.Max(2, (Height - _num.PreferredHeight) / 2);
        _num.SetBounds(padX, top, Math.Max(20, Width - padX - (int)Math.Round(6f * s)), _num.PreferredHeight);
    }

    public void ApplyTheme(M3Theme theme)
    {
        _theme = theme;
        BackColor = theme.SurfaceContainerHigh;
        _num.BackColor = theme.SurfaceContainerHigh;
        _num.ForeColor = theme.OnSurface;
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Color parentBg = Parent?.BackColor ?? _theme.SurfaceContainerLow;
        using (var clear = new SolidBrush(parentBg))
            e.Graphics.FillRectangle(clear, ClientRectangle);

        M3Draw.Setup(e.Graphics);
        float s = M3Draw.Scale(this);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        if (rect.Width <= 2 || rect.Height <= 2) return;

        using var path = M3Draw.RoundRect(rect, 10f * s);
        using (var fill = new SolidBrush(_theme.SurfaceContainerHigh))
            e.Graphics.FillPath(fill, path);

        using var pen = new Pen(_focused ? _theme.Primary : _theme.OutlineVariant, _focused ? 1.6f : 1f);
        e.Graphics.DrawPath(pen, path);
    }
}
