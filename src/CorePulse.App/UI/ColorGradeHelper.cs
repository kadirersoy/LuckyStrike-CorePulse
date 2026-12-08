using System.Windows.Media;

namespace CorePulse.App.UI;

public static class ColorGradeHelper
{
    public static readonly SolidColorBrush EmeraldBrush = CreateFrozen(0x34, 0xD3, 0x99);
    public static readonly SolidColorBrush CyanBrush = CreateFrozen(0x22, 0xD3, 0xEE);
    public static readonly SolidColorBrush AmberBrush = CreateFrozen(0xF5, 0x9E, 0x0B);
    public static readonly SolidColorBrush RoseBrush = CreateFrozen(0xF4, 0x3F, 0x5E);
    public static readonly SolidColorBrush MutedBrush = CreateFrozen(0x94, 0xA3, 0xB8);

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// 4 kademeli sağlık renkleri (İdeal -> Normal -> Uyarı -> Kritik).
    /// </summary>
    public static SolidColorBrush GetGradeBrush(double pct, bool unavailable = false)
    {
        if (unavailable || double.IsNaN(pct)) return MutedBrush;
        if (pct < 45) return EmeraldBrush;
        if (pct < 70) return CyanBrush;
        if (pct < 85) return AmberBrush;
        return RoseBrush;
    }
}
