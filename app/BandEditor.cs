using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace AsusFanStudio;

// 一条可拖拽的温度轴：4 个把手 = 进安静 / 离安静 / 离全速 / 进全速，中间淡色是滞回死区
sealed class BandEditor
{
    readonly Canvas _canvas;
    readonly TextBlock _legend;
    readonly Func<int[]> _get;
    readonly Action<int>[] _set;
    readonly string[] _names;
    readonly Action _onChanged;

    Rectangle _marker;
    Border _markerBadge;
    TextBlock _markerText;
    int _dragging = -1;
    int _hover = -1;
    int[] _drawn;
    double? _lastTemp;
    string _lastSuffix;

    public BandEditor(Canvas canvas, TextBlock legend, Func<int[]> get, Action<int>[] set, string[] names, Action onChanged)
    {
        _canvas = canvas;
        _legend = legend;
        _get = get;
        _set = set;
        _names = names;
        _onChanged = onChanged;

        canvas.SizeChanged += (s, e) => Rebuild();
        canvas.ActualThemeChanged += (s, e) => Rebuild();
        canvas.PointerMoved += OnMoved;
        canvas.PointerReleased += OnReleased;
        canvas.PointerCaptureLost += OnReleased;
    }

    double ToX(double t, double w) => (t - Config.T_MIN) / (Config.T_MAX - Config.T_MIN) * w;
    double ToT(double x, double w) => Config.T_MIN + x / Math.Max(1, w) * (Config.T_MAX - Config.T_MIN);

    static double LabelWidth(string t)
    {
        double px = 0;
        foreach (char c in t) px += c > 0x2E80 ? 12 : 6.6;
        return px + 6;
    }

    static double ClampX(double x, double textW, double w) => Math.Clamp(x, 0, Math.Max(0, w - textW));

    public void Rebuild()
    {
        double w = _canvas.ActualWidth;
        if (w < 60) return;
        _canvas.Children.Clear();

        bool dark = _canvas.ActualTheme == ElementTheme.Dark;
        double ch = _canvas.ActualHeight > 60 ? _canvas.ActualHeight : 96;
        double h = Math.Clamp(ch * 0.34, 34, 54);
        double top = Math.Max(24, Math.Round((ch - h - 18) / 2.0));
        int[] v = _get();
        _drawn = (int[])v.Clone();

        // 统一圆角底轨，避免死区显得悬空断裂
        var track = new Border
        {
            Width = w,
            Height = h,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Palette.TrackBg(dark)),
            BorderBrush = new SolidColorBrush(Palette.TrackBorder(dark)),
            BorderThickness = new Thickness(1)
        };
        Canvas.SetLeft(track, 0);
        Canvas.SetTop(track, top);
        _canvas.Children.Add(track);

        Color turbo = Config.AllowTurbo ? Palette.Turbo : Palette.Neutral;
        Zone(Config.T_MIN, v[0], Palette.Quiet, "安静", new CornerRadius(9, 0, 0, 9));
        Zone(v[1], v[2], Palette.Balanced, "高效", new CornerRadius(0));
        Zone(v[3], Config.T_MAX, turbo, Config.AllowTurbo ? "全速" : "全速(停用)", new CornerRadius(0, 9, 9, 0));

        // 滞回死区：半透明连续过渡，视觉上能一眼区分“主动区间”与“保持死区”
        Dead(v[0], v[1], Palette.Quiet, Palette.Balanced);
        Dead(v[2], v[3], Palette.Balanced, turbo);

        void Zone(double from, double to, Color c, string label, CornerRadius radius)
        {
            double x1 = ToX(from, w), x2 = ToX(to, w);
            if (x2 - x1 < 1) return;
            var r = new Border
            {
                Width = x2 - x1,
                Height = h,
                Background = new SolidColorBrush(c),
                CornerRadius = radius
            };
            Canvas.SetLeft(r, x1);
            Canvas.SetTop(r, top);
            _canvas.Children.Add(r);

            if (x2 - x1 > 46)
            {
                var t = new TextBlock
                {
                    Text = label,
                    FontSize = h >= 44 ? 13 : 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Palette.OnBlock)
                };
                Canvas.SetLeft(t, x1 + 10);
                Canvas.SetTop(t, top + Math.Round((h - (h >= 44 ? 18 : 16)) / 2.0));
                _canvas.Children.Add(t);
            }
        }

        void Dead(double from, double to, Color left, Color right)
        {
            double mid = (from + to) / 2.0;
            Half(from, mid, left);
            Half(mid, to, right);

            void Half(double a, double b, Color c)
            {
                double x1 = ToX(a, w), x2 = ToX(b, w);
                if (x2 - x1 < 1) return;
                var r = new Rectangle
                {
                    Width = x2 - x1,
                    Height = h - 8,
                    Fill = new SolidColorBrush(Palette.Soft(c, (byte)(dark ? 110 : 115)))
                };
                Canvas.SetLeft(r, x1);
                Canvas.SetTop(r, top + 4);
                _canvas.Children.Add(r);
            }
        }

        for (int t = 35; t <= 105; t += 10)
        {
            double tx = ToX(t, w);
            var tick = new Rectangle { Width = 1, Height = 5, Fill = new SolidColorBrush(Palette.Tick(dark)) };
            Canvas.SetLeft(tick, tx);
            Canvas.SetTop(tick, top + h + 3);
            _canvas.Children.Add(tick);

            var lt = new TextBlock { Text = t + "°", FontSize = 11, Foreground = new SolidColorBrush(Palette.Tick(dark)) };
            Canvas.SetLeft(lt, ClampX(tx - 10, 22, w));
            Canvas.SetTop(lt, top + h + 9);
            _canvas.Children.Add(lt);
        }

        Color[] cols = { Palette.Quiet, Palette.Balanced, Palette.Balanced, turbo };
        double lastRight = 0;
        for (int i = 0; i < 4; i++)
        {
            int idx = i;
            bool active = _dragging == i || _hover == i;
            var grip = new Rectangle
            {
                Width = 2,
                Height = 16,
                RadiusX = 1,
                RadiusY = 1,
                Fill = new SolidColorBrush(Palette.OnBlock),
                Opacity = active ? 0.95 : 0.72,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var hb = new Border
            {
                Width = active ? 16 : 14,
                Height = h + 14,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(cols[i]),
                BorderBrush = new SolidColorBrush(Palette.HandleBorder(dark)),
                BorderThickness = new Thickness(active ? 2 : 1.5),
                Child = grip,
                Tag = idx
            };
            Canvas.SetLeft(hb, ToX(v[i], w) - hb.Width / 2);
            Canvas.SetTop(hb, top - 7);
            Canvas.SetZIndex(hb, active ? 8 : 5);
            hb.PointerPressed += OnPressed;
            hb.PointerEntered += (s, e) => { if (_hover != idx) { _hover = idx; if (_dragging < 0) Rebuild(); } };
            hb.PointerExited += (s, e) => { if (_hover == idx) { _hover = -1; if (_dragging < 0) Rebuild(); } };
            _canvas.Children.Add(hb);

            if (_dragging == i)
            {
                string tip = _names[i] + " " + v[i] + "°C";
                double tw = LabelWidth(tip) + 12;
                double lx = ClampX(ToX(v[i], w) - tw / 2, tw, w);
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(7, 2, 7, 2),
                    Background = new SolidColorBrush(Palette.DragPillBg(dark)),
                    Child = new TextBlock
                    {
                        Text = tip,
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(Palette.DragPillFg(dark))
                    }
                };
                Canvas.SetLeft(pill, lx);
                Canvas.SetTop(pill, Math.Max(0, top - 28));
                Canvas.SetZIndex(pill, 20);
                _canvas.Children.Add(pill);
                lastRight = Math.Max(lastRight, lx + tw + 8);
            }
            else
            {
                string text = v[i] + "°";
                double tw = LabelWidth(text);
                double lx = ClampX(ToX(v[i], w) - tw / 2, tw, w);
                if (lx < lastRight) lx = ClampX(lastRight, tw, w);
                lastRight = lx + tw + 12;
                var lab = new TextBlock
                {
                    Text = text,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Palette.Label(dark))
                };
                Canvas.SetLeft(lab, lx);
                Canvas.SetTop(lab, Math.Max(0, top - 25));
                _canvas.Children.Add(lab);
            }
        }

        _marker = new Rectangle
        {
            Width = 2.5,
            Height = h + 10,
            RadiusX = 1,
            RadiusY = 1,
            Fill = new SolidColorBrush(Palette.Marker(dark))
        };
        Canvas.SetTop(_marker, top - 5);
        Canvas.SetZIndex(_marker, 10);
        _canvas.Children.Add(_marker);

        _markerText = new TextBlock
        {
            Text = "",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Palette.Marker(dark))
        };
        _markerBadge = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 1, 6, 1),
            Background = new SolidColorBrush(Palette.MarkerBg(dark)),
            BorderBrush = new SolidColorBrush(Palette.TrackBorder(dark)),
            BorderThickness = new Thickness(1),
            Child = _markerText
        };
        Canvas.SetTop(_markerBadge, top + h + 24);
        Canvas.SetZIndex(_markerBadge, 11);
        _canvas.Children.Add(_markerBadge);

        if (_lastTemp.HasValue) SetMarker(_lastTemp, _lastSuffix);
        else { _marker.Visibility = Visibility.Collapsed; _markerBadge.Visibility = Visibility.Collapsed; }

        Legend(v);
    }

    void Legend(int[] v)
    {
        _legend.Text = "≤" + v[0] + "° 安静 · " + v[0] + "–" + v[1] + "° 保持 · ≥" + v[1] + "° 高效 · "
            + v[2] + "–" + v[3] + "° 保持 · "
            + (Config.AllowTurbo ? "≥" + v[3] + "° 全速 / ≤" + v[2] + "° 回落" : "全速自动关闭");
    }

    void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border b || b.Tag is not int i) return;
        _dragging = i;
        _canvas.CapturePointer(e.Pointer);
        Rebuild();
    }

    void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging < 0) return;
        double w = _canvas.ActualWidth;
        int temp = (int)Math.Round(ToT(e.GetCurrentPoint(_canvas).Position.X, w));
        int[] v = _get();
        int i = _dragging;
        int lo = i == 0 ? Config.T_MIN : v[i - 1] + 1;
        int hi = i == 3 ? Config.T_MAX : v[i + 1] - 1;
        if (lo > hi) return;
        _set[i](Math.Clamp(temp, lo, hi));
        int[] now = _get();
        if (_drawn is not null && now.AsEnumerable().SequenceEqual(_drawn)) return;
        Rebuild();
    }

    void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging < 0) return;
        _dragging = -1;
        try { _canvas.ReleasePointerCapture(e.Pointer); } catch { }
        _onChanged();
        Rebuild();
    }

    public void SetMarker(double? temp, string suffix)
    {
        _lastTemp = temp;
        _lastSuffix = suffix;
        if (_marker is null || _markerBadge is null) return;
        double w = _canvas.ActualWidth;
        if (!temp.HasValue || w < 60)
        {
            _marker.Visibility = Visibility.Collapsed;
            _markerBadge.Visibility = Visibility.Collapsed;
            return;
        }
        _marker.Visibility = Visibility.Visible;
        _markerBadge.Visibility = Visibility.Visible;
        double x = ToX(Math.Clamp(temp.Value, Config.T_MIN, Config.T_MAX), w);
        Canvas.SetLeft(_marker, x - 1.25);
        _markerText.Text = suffix + " " + ((int)Math.Round(temp.Value)) + "°C";
        double bw = LabelWidth(_markerText.Text) + 12;
        Canvas.SetLeft(_markerBadge, ClampX(x - bw / 2, bw, w));
    }
}
