using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AsusFanStudio;

// 一条可拖拽的 Material 3 温度轴：4 个把手 = 进安静 / 离安静 / 离全速 / 进全速，中间淡色是滞回死区
internal sealed class BandEditor : Control, IM3Themeable
{
    readonly Label _legend;
    readonly Func<int[]> _get;
    readonly Action<int>[] _set;
    readonly string[] _names;
    readonly Action _onChanged;

    M3Theme _theme = M3Theme.Light;
    int _dragging = -1;
    int _hover = -1;
    int[] _drawn;
    double? _lastTemp;
    string _lastSuffix;

    readonly RectangleF[] _handleRects = new RectangleF[4];
    bool _rectsValid;

    public BandEditor(Label legend, Func<int[]> get, Action<int>[] set, string[] names, Action onChanged)
    {
        _legend = legend;
        _get = get;
        _set = set;
        _names = names;
        _onChanged = onChanged;

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        Height = 104;
    }

    public void ApplyTheme(M3Theme theme)
    {
        _theme = theme;
        Invalidate();
    }

    static float ToX(double t, float padX, float trackW) =>
        padX + (float)((t - Config.T_MIN) / (Config.T_MAX - Config.T_MIN) * trackW);

    static double ToT(float x, float padX, float trackW) =>
        Config.T_MIN + (x - padX) / trackW * (Config.T_MAX - Config.T_MIN);

    static float ClampX(float x, float itemW, float totalW) =>
        Math.Max(0f, Math.Min(totalW - itemW, x));

    public void Rebuild()
    {
        UpdateLegend(_get());
        Invalidate();
    }

    public void SetMarker(double? temp, string suffix)
    {
        _lastTemp = temp;
        _lastSuffix = suffix;
        Invalidate();
    }

    void UpdateLegend(int[] v)
    {
        if (_legend is null) return;
        _legend.Text = "≤" + v[0] + "° 安静 · " + v[0] + "–" + v[1] + "° 保持 · ≥" + v[1] + "° 高效 · "
            + v[2] + "–" + v[3] + "° 保持 · "
            + (Config.AllowTurbo ? "≥" + v[3] + "° 全速 / ≤" + v[2] + "° 回落" : "全速自动关闭");
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Color parentBg = Parent?.BackColor ?? _theme.SurfaceContainerLow;
        using (var bg = new SolidBrush(parentBg))
            e.Graphics.FillRectangle(bg, ClientRectangle);

        if (Width < 80) return;

        M3Draw.Setup(e.Graphics);
        float s = M3Draw.Scale(this);
        float padX = 6f * s;
        float w = Width;
        float trackW = Math.Max(40f, w - padX * 2f);
        float ch = Math.Max(Height, 96f * s);
        float h = Math.Clamp(ch * 0.36f, 34f * s, 48f * s);
        float top = Math.Max(25f * s, (float)Math.Round((ch - h - 18f * s) / 2f));
        float rad = 11f * s;

        bool dark = _theme.Dark;
        int[] v = _get();
        _drawn = (int[])v.Clone();
        Color turbo = Config.AllowTurbo ? Palette.Turbo : Palette.Neutral;

        // 1. 统一圆角底轨
        var trackRect = new RectangleF(padX, top, trackW, h);
        using (var trackPath = M3Draw.RoundRect(trackRect, rad))
        {
            using (var tb = new SolidBrush(Palette.TrackBg(dark)))
                e.Graphics.FillPath(tb, trackPath);
            using (var tp = new Pen(Palette.TrackBorder(dark), 1f))
                e.Graphics.DrawPath(tp, trackPath);
        }

        // 2. 三段主动区
        void DrawZone(double a, double b, Color c, string label, float tl, float tr, float br, float bl)
        {
            float x1 = ToX(a, padX, trackW), x2 = ToX(b, padX, trackW);
            float zw = x2 - x1;
            if (zw < 1f) return;

            var zr = new RectangleF(x1, top, zw, h);
            using var zp = M3Draw.RoundRectCorners(zr, tl, tr, br, bl);
            using (var zb = new SolidBrush(c))
                e.Graphics.FillPath(zb, zp);

            if (zw > 46f * s)
            {
                using var zf = new Font("Microsoft YaHei UI", h >= 42f * s ? 9.5f : 8.75f, FontStyle.Bold);
                var lr = new Rectangle((int)(x1 + 10f * s), (int)top, (int)(zw - 12f * s), (int)h);
                TextRenderer.DrawText(e.Graphics, label, zf, lr, Palette.OnBlock,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        DrawZone(Config.T_MIN, v[0], Palette.Quiet, "安静", rad, 0f, 0f, rad);
        DrawZone(v[1], v[2], Palette.Balanced, "高效", 0f, 0f, 0f, 0f);
        DrawZone(v[3], Config.T_MAX, turbo, Config.AllowTurbo ? "全速" : "全速(停用)", 0f, rad, rad, 0f);

        // 3. 两段滞回死区
        void DrawDead(double from, double to, Color left, Color right)
        {
            double mid = (from + to) / 2.0;
            DrawHalf(from, mid, left);
            DrawHalf(mid, to, right);

            void DrawHalf(double a, double b, Color c)
            {
                float x1 = ToX(a, padX, trackW), x2 = ToX(b, padX, trackW);
                if (x2 - x1 < 1f) return;
                using var hb = new SolidBrush(Palette.Soft(c, (byte)(dark ? 110 : 120)));
                e.Graphics.FillRectangle(hb, x1, top + 4f * s, x2 - x1, h - 8f * s);
            }
        }

        DrawDead(v[0], v[1], Palette.Quiet, Palette.Balanced);
        DrawDead(v[2], v[3], Palette.Balanced, turbo);

        // 4. 刻度
        using (var tickBrush = new SolidBrush(Palette.Tick(dark)))
        using (var tickFont = new Font("Microsoft YaHei UI", 8f, FontStyle.Regular))
        {
            for (int t = 35; t <= 105; t += 10)
            {
                float tx = ToX(t, padX, trackW);
                e.Graphics.FillRectangle(tickBrush, tx, top + h + 3f * s, 1f, 5f * s);
                string tStr = t + "°";
                var sz = TextRenderer.MeasureText(tStr, tickFont, Size.Empty, TextFormatFlags.NoPadding);
                float lx = ClampX(tx - sz.Width / 2f, sz.Width, w);
                TextRenderer.DrawText(e.Graphics, tStr, tickFont,
                    new Point((int)lx, (int)(top + h + 9f * s)), Palette.Tick(dark), TextFormatFlags.NoPadding);
            }
        }

        // 5. 4 个 M3 把手与上方标签
        Color[] cols = { Palette.Quiet, Palette.Balanced, Palette.Balanced, turbo };
        float lastRight = 0f;
        using var labFont = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Bold);
        using var pillFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);

        for (int i = 0; i < 4; i++)
        {
            bool active = _dragging == i || _hover == i;
            float hw = (active ? 16f : 14f) * s;
            float hh = h + 14f * s;
            float cx = ToX(v[i], padX, trackW);
            var hr = new RectangleF(cx - hw / 2f, top - 7f * s, hw, hh);
            _handleRects[i] = hr;

            if (active)
            {
                var halo = RectangleF.Inflate(hr, 4f * s, 3f * s);
                using var hp = M3Draw.RoundRect(halo, (hw + 8f * s) / 2f);
                using var hb = new SolidBrush(Palette.Soft(cols[i], 45));
                e.Graphics.FillPath(hb, hp);
            }

            using (var hpath = M3Draw.RoundRect(hr, 8f * s))
            {
                using var hb = new SolidBrush(cols[i]);
                e.Graphics.FillPath(hb, hpath);
                using var hp = new Pen(Palette.HandleBorder(dark), (active ? 2f : 1.5f) * s);
                e.Graphics.DrawPath(hp, hpath);
            }

            // 把手中间的竖条握纹
            float gw = Math.Max(2f, 2f * s);
            float gh = 16f * s;
            var gripRect = new RectangleF(cx - gw / 2f, top + (h - gh) / 2f, gw, gh);
            using (var gp = M3Draw.RoundRect(gripRect, gw / 2f))
            using (var gb = new SolidBrush(Palette.Soft(Palette.OnBlock, (byte)(active ? 242 : 185))))
                e.Graphics.FillPath(gb, gp);

            if (_dragging == i)
            {
                string tip = _names[i] + " " + v[i] + "°C";
                var sz = TextRenderer.MeasureText(tip, pillFont, Size.Empty, TextFormatFlags.NoPadding);
                float pw = sz.Width + 14f * s;
                float ph = sz.Height + 4f * s;
                float lx = ClampX(cx - pw / 2f, pw, w);
                float ly = Math.Max(0f, top - ph - 6f * s);
                var pr = new RectangleF(lx, ly, pw, ph);
                using var pp = M3Draw.RoundRect(pr, 7f * s);
                using (var pb = new SolidBrush(Palette.DragPillBg(dark)))
                    e.Graphics.FillPath(pb, pp);
                TextRenderer.DrawText(e.Graphics, tip, pillFont, Rectangle.Round(pr), Palette.DragPillFg(dark),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                lastRight = Math.Max(lastRight, lx + pw + 8f * s);
            }
            else
            {
                string text = v[i] + "°";
                var sz = TextRenderer.MeasureText(text, labFont, Size.Empty, TextFormatFlags.NoPadding);
                float lx = ClampX(cx - sz.Width / 2f, sz.Width, w);
                if (lx < lastRight) lx = ClampX(lastRight, sz.Width, w);
                lastRight = lx + sz.Width + 12f * s;
                TextRenderer.DrawText(e.Graphics, text, labFont,
                    new Point((int)lx, (int)Math.Max(0f, top - sz.Height - 7f * s)),
                    Palette.Label(dark), TextFormatFlags.NoPadding);
            }
        }
        _rectsValid = true;

        // 6. 实时温度竖线 + 气泡
        if (_lastTemp.HasValue)
        {
            double clamped = Math.Clamp(_lastTemp.Value, Config.T_MIN, Config.T_MAX);
            float mx = ToX(clamped, padX, trackW);
            float mw = Math.Max(2.5f, 2.5f * s);
            var mr = new RectangleF(mx - mw / 2f, top - 5f * s, mw, h + 10f * s);
            using (var mp = M3Draw.RoundRect(mr, mw / 2f))
            using (var mb = new SolidBrush(Palette.Marker(dark)))
                e.Graphics.FillPath(mb, mp);

            string badgeText = (_lastSuffix ?? "") + " " + Math.Round(_lastTemp.Value) + "°C";
            var bsz = TextRenderer.MeasureText(badgeText, pillFont, Size.Empty, TextFormatFlags.NoPadding);
            float bw = bsz.Width + 12f * s;
            float bh = bsz.Height + 3f * s;
            float bx = ClampX(mx - bw / 2f, bw, w);
            float by = Math.Min(Height - bh - 1f, top + h + 24f * s);
            var br = new RectangleF(bx, by, bw, bh);
            using var bp = M3Draw.RoundRect(br, 6f * s);
            using (var bb = new SolidBrush(Palette.MarkerBg(dark)))
                e.Graphics.FillPath(bb, bp);
            using (var bpen = new Pen(Palette.TrackBorder(dark), 1f))
                e.Graphics.DrawPath(bpen, bp);
            TextRenderer.DrawText(e.Graphics, badgeText, pillFont, Rectangle.Round(br), Palette.Marker(dark),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        UpdateLegend(v);
    }

    int HitHandle(Point pt)
    {
        if (!_rectsValid) return -1;
        float s = M3Draw.Scale(this);
        for (int i = 0; i < 4; i++)
        {
            var r = RectangleF.Inflate(_handleRects[i], 4f * s, 4f * s);
            if (r.Contains(pt)) return i;
        }
        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        int hit = HitHandle(e.Location);
        if (hit >= 0)
        {
            _dragging = hit;
            Capture = true;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging < 0)
        {
            int hit = HitHandle(e.Location);
            if (hit != _hover)
            {
                _hover = hit;
                Cursor = hit >= 0 ? Cursors.SizeWE : Cursors.Default;
                Invalidate();
            }
            return;
        }

        if (Width < 80) return;
        float s = M3Draw.Scale(this);
        float padX = 6f * s;
        float trackW = Math.Max(40f, Width - padX * 2f);
        int temp = (int)Math.Round(ToT(e.X, padX, trackW));
        int[] v = _get();
        int i = _dragging;
        // 至少隔 1°C
        int lo = i == 0 ? Config.T_MIN : v[i - 1] + 1;
        int hi = i == 3 ? Config.T_MAX : v[i + 1] - 1;
        if (lo > hi) return;
        _set[i](Math.Clamp(temp, lo, hi));
        if (_drawn != null && _drawn.SequenceEqual(_get())) return;
        Rebuild();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragging < 0) return;
        _dragging = -1;
        Capture = false;
        _onChanged();
        Rebuild();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover >= 0 && _dragging < 0)
        {
            _hover = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }
}
