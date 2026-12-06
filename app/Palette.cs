using Windows.UI;

namespace AsusFanStudio;

// Material 3 风格的低饱和色板（tonal surface 取中性灰，三个档位用降饱和的 seed 色）
internal static class Palette
{
    public static readonly Color Quiet = Color.FromArgb(255, 108, 138, 166);
    public static readonly Color Balanced = Color.FromArgb(255, 114, 152, 126);
    public static readonly Color Turbo = Color.FromArgb(255, 178, 118, 112);
    public static readonly Color Neutral = Color.FromArgb(255, 142, 148, 156);

    public static readonly Color QuietTint = Color.FromArgb(36, 108, 138, 166);
    public static readonly Color BalancedTint = Color.FromArgb(36, 114, 152, 126);
    public static readonly Color TurboTint = Color.FromArgb(36, 178, 118, 112);

    // 滞回死区：用相邻档位色的淡化版，让色条读起来是连续的
    public static Color Soft(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    public static Color Marker(bool dark) => dark ? Color.FromArgb(255, 236, 240, 246) : Color.FromArgb(255, 42, 48, 56);
    public static Color MarkerBg(bool dark) => dark ? Color.FromArgb(230, 44, 48, 56) : Color.FromArgb(235, 242, 245, 250);
    public static Color Label(bool dark) => dark ? Color.FromArgb(230, 210, 216, 224) : Color.FromArgb(230, 72, 78, 88);
    public static Color Tick(bool dark) => dark ? Color.FromArgb(140, 180, 188, 198) : Color.FromArgb(150, 120, 126, 136);
    public static Color TrackBg(bool dark) => dark ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(38, 0, 0, 0);
    public static Color TrackBorder(bool dark) => dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0);
    public static Color OnBlock => Color.FromArgb(250, 252, 252, 254);
    public static Color HandleBorder(bool dark) => dark ? Color.FromArgb(240, 32, 34, 38) : Color.FromArgb(250, 255, 255, 255);
    public static Color DragPillBg(bool dark) => dark ? Color.FromArgb(245, 238, 242, 248) : Color.FromArgb(245, 36, 41, 48);
    public static Color DragPillFg(bool dark) => dark ? Color.FromArgb(255, 24, 26, 30) : Color.FromArgb(255, 250, 252, 254);
}
