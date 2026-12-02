using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LockFace;

/// <summary>
/// 把 AppSettings 里的自定义配色/背景，在运行时套用到具体的界面元素。
/// 主题的默认值来自 UI/Theme.xaml，这里只覆盖用户改过的部分。
/// </summary>
public static class ThemeApplier
{
    /// <summary>安全解析颜色，失败时返回兜底色而不是抛异常。</summary>
    public static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex.Trim());
            return c;
        }
        catch
        {
            return fallback;
        }
    }

    public static Color ParseColor(string? hex, string fallbackHex)
        => ParseColor(hex, ParseColor(fallbackHex, Colors.White));

    public static SolidColorBrush Brush(string? hex, Color fallback)
        => new(ParseColor(hex, fallback));

    public static SolidColorBrush Brush(string? hex, string fallbackHex)
        => new(ParseColor(hex, fallbackHex));

    /// <summary>按亮度判断该用深色还是浅色文字，用于自定义背景上的可读性。</summary>
    public static bool IsLightColor(Color c)
        => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 150;

    /// <summary>把颜色按比例压暗。</summary>
    public static Color Darken(Color c, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)(c.R * (1 - amount)),
            (byte)(c.G * (1 - amount)),
            (byte)(c.B * (1 - amount)));
    }

    public static Color Lighten(Color c, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)(c.R + (255 - c.R) * amount),
            (byte)(c.G + (255 - c.G) * amount),
            (byte)(c.B + (255 - c.B) * amount));
    }

    /// <summary>加载背景图；文件缺失或损坏返回 null。</summary>
    public static BitmapSource? TryLoadImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            Store.Log($"背景图加载失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>把当前外观设置应用到遮罩窗。</summary>
    public static void ApplyToOverlay(OverlayWindow w, AppSettings s)
    {
        var accent = ParseColor(s.AccentColor, "#38BDF8");
        var text = ParseColor(s.TextColor, "#EAF2FF");
        var textMuted = Darken(text, 0.35);

        w.AccentColor = accent;
        w.TextColor = text;
        w.RingArc.Stroke = new SolidColorBrush(accent);
        w.RingBg.Stroke = new SolidColorBrush(Darken(accent, 0.78));
        w.StateGlyph.Foreground = new SolidColorBrush(accent);
        w.StatusText.Foreground = new SolidColorBrush(text);
        w.DetailText.Foreground = new SolidColorBrush(textMuted);
        w.ClockText.Foreground = new SolidColorBrush(text);
        w.DateText.Foreground = new SolidColorBrush(textMuted);
        w.FootHint.Foreground = new SolidColorBrush(Darken(text, 0.62));
        w.GreetingText.Foreground = new SolidColorBrush(accent);
    }
}
