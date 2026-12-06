using System.Drawing;
using Microsoft.Win32;

namespace AsusFanStudio;

// Material 3 风格的低饱和色板与双主题 tonal surface token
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

    public static Color Blend(Color bg, Color fg, float alpha)
    {
        float inv = 1f - alpha;
        return Color.FromArgb(
            255,
            (int)Math.Round(bg.R * inv + fg.R * alpha),
            (int)Math.Round(bg.G * inv + fg.G * alpha),
            (int)Math.Round(bg.B * inv + fg.B * alpha));
    }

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

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v) return v == 0;
        }
        catch { }
        return false;
    }
}

internal sealed class M3Theme
{
    public bool Dark { get; }

    // Material 3 Tonal Surfaces
    public Color Surface { get; }
    public Color SurfaceContainerLow { get; }
    public Color SurfaceContainer { get; }
    public Color SurfaceContainerHigh { get; }
    public Color SurfaceContainerHighest { get; }

    // Text & Outline
    public Color OnSurface { get; }
    public Color OnSurfaceVariant { get; }
    public Color Outline { get; }
    public Color OutlineVariant { get; }

    // Material 3 Seed Roles (Sage-Teal primary matching ProArt Balanced)
    public Color Primary { get; }
    public Color OnPrimary { get; }
    public Color PrimaryContainer { get; }
    public Color OnPrimaryContainer { get; }

    public Color SecondaryContainer { get; }
    public Color OnSecondaryContainer { get; }

    // Status & Semantic
    public Color OkDot { get; }
    public Color WarnDot { get; }
    public Color WarnBg { get; }
    public Color WarnFg { get; }

    public static readonly M3Theme Light = new(false);
    public static readonly M3Theme DarkTheme = new(true);
    public static M3Theme Current(bool dark) => dark ? DarkTheme : Light;

    M3Theme(bool dark)
    {
        Dark = dark;
        if (dark)
        {
            Surface = Color.FromArgb(255, 18, 20, 18);
            SurfaceContainerLow = Color.FromArgb(255, 26, 29, 26);
            SurfaceContainer = Color.FromArgb(255, 32, 36, 32);
            SurfaceContainerHigh = Color.FromArgb(255, 42, 47, 42);
            SurfaceContainerHighest = Color.FromArgb(255, 53, 59, 53);

            OnSurface = Color.FromArgb(255, 227, 230, 224);
            OnSurfaceVariant = Color.FromArgb(255, 185, 190, 180);
            Outline = Color.FromArgb(255, 138, 145, 134);
            OutlineVariant = Color.FromArgb(255, 58, 64, 57);

            Primary = Color.FromArgb(255, 146, 209, 174);
            OnPrimary = Color.FromArgb(255, 10, 52, 33);
            PrimaryContainer = Color.FromArgb(255, 35, 80, 58);
            OnPrimaryContainer = Color.FromArgb(255, 192, 238, 213);

            SecondaryContainer = Color.FromArgb(255, 54, 66, 58);
            OnSecondaryContainer = Color.FromArgb(255, 212, 227, 216);

            OkDot = Color.FromArgb(255, 103, 189, 139);
            WarnDot = Color.FromArgb(255, 226, 166, 77);
            WarnBg = Color.FromArgb(255, 58, 44, 24);
            WarnFg = Color.FromArgb(255, 236, 180, 96);
        }
        else
        {
            Surface = Color.FromArgb(255, 245, 247, 243);
            SurfaceContainerLow = Color.FromArgb(255, 255, 255, 255);
            SurfaceContainer = Color.FromArgb(255, 238, 241, 235);
            SurfaceContainerHigh = Color.FromArgb(255, 230, 234, 227);
            SurfaceContainerHighest = Color.FromArgb(255, 221, 226, 218);

            OnSurface = Color.FromArgb(255, 26, 28, 25);
            OnSurfaceVariant = Color.FromArgb(255, 70, 75, 68);
            Outline = Color.FromArgb(255, 118, 124, 115);
            OutlineVariant = Color.FromArgb(255, 211, 217, 208);

            Primary = Color.FromArgb(255, 61, 104, 83);
            OnPrimary = Color.FromArgb(255, 255, 255, 255);
            PrimaryContainer = Color.FromArgb(255, 196, 238, 215);
            OnPrimaryContainer = Color.FromArgb(255, 16, 56, 37);

            SecondaryContainer = Color.FromArgb(255, 219, 231, 222);
            OnSecondaryContainer = Color.FromArgb(255, 29, 49, 37);

            OkDot = Color.FromArgb(255, 78, 154, 111);
            WarnDot = Color.FromArgb(255, 200, 138, 46);
            WarnBg = Color.FromArgb(255, 249, 236, 214);
            WarnFg = Color.FromArgb(255, 178, 114, 24);
        }
    }
}
