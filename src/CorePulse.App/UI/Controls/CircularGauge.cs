using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CorePulse.App.UI.Controls;

/// <summary>
/// Dirty-check destekli, vektörel yay (arc) tabanlı hafif dairesel metrik kadranı.
/// </summary>
public sealed class CircularGauge : Border
{
    private const double SizePx = 68;
    private const double Center = SizePx / 2.0;
    private const double Radius = 28.0;

    private static readonly SolidColorBrush TrackBg = CreateFrozen(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush SlotBg = CreateFrozen(0x0E, 0x15, 0x25);
    private static readonly SolidColorBrush SlotBorder = CreateFrozen(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush PrimaryTextBrush = CreateFrozen(0xF8, 0xFA, 0xFC);
    private static readonly SolidColorBrush SubTextBrush = CreateFrozen(0x94, 0xA3, 0xB8);

    private readonly Path _arcPath;
    private readonly TextBlock _primaryText;
    private readonly TextBlock _subText;
    private readonly TextBlock _labelText;

    private string _lastPrimary = string.Empty;
    private string _lastSub = string.Empty;
    private int _lastPctBucket = -1;
    private Brush? _lastBrush;

    public CircularGauge(string label)
    {
        Background = SlotBg;
        BorderBrush = SlotBorder;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(12);
        Padding = new Thickness(6, 7, 6, 7);

        var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

        var dialGrid = new Grid
        {
            Width = SizePx,
            Height = SizePx,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4)
        };

        var trackRing = new Ellipse
        {
            Width = Radius * 2 + 5,
            Height = Radius * 2 + 5,
            Stroke = TrackBg,
            StrokeThickness = 5.0
        };
        dialGrid.Children.Add(trackRing);

        _arcPath = new Path
        {
            Stroke = ColorGradeHelper.EmeraldBrush,
            StrokeThickness = 5.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        dialGrid.Children.Add(_arcPath);

        var centerTextStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        _primaryText = new TextBlock
        {
            Text = "—",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryTextBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _subText = new TextBlock
        {
            Text = string.Empty,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 9,
            Foreground = SubTextBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed
        };

        centerTextStack.Children.Add(_primaryText);
        centerTextStack.Children.Add(_subText);
        dialGrid.Children.Add(centerTextStack);

        _labelText = new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateFrozen(0xCB, 0xD5, 0xE1),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        root.Children.Add(dialGrid);
        root.Children.Add(_labelText);
        Child = root;
    }

    public void SetLabel(string label)
    {
        if (_labelText.Text != label)
            _labelText.Text = label;
    }

    public void UpdateValue(string displayValue, double percent, string? subText = null, bool isAvailable = true, SolidColorBrush? overrideBrush = null)
    {
        string primary = isAvailable && !string.IsNullOrWhiteSpace(displayValue) ? displayValue : "—";
        double clampedPct = isAvailable ? Math.Clamp(percent, 0, 100) : 0;
        int pctBucket = (int)Math.Round(clampedPct);
        var brush = overrideBrush ?? ColorGradeHelper.GetGradeBrush(clampedPct, !isAvailable);

        if (_lastPrimary != primary)
        {
            _lastPrimary = primary;
            _primaryText.Text = primary;
        }

        string sub = isAvailable ? (subText ?? string.Empty) : string.Empty;
        if (_lastSub != sub)
        {
            _lastSub = sub;
            _subText.Text = sub;
            _subText.Visibility = string.IsNullOrEmpty(sub) ? Visibility.Collapsed : Visibility.Visible;
        }

        if (_lastBrush != brush)
        {
            _lastBrush = brush;
            _arcPath.Stroke = brush;
            _primaryText.Foreground = isAvailable ? brush : SubTextBrush;
        }

        if (_lastPctBucket != pctBucket)
        {
            _lastPctBucket = pctBucket;
            _arcPath.Data = BuildArcGeometry(clampedPct);
        }
    }

    private static Geometry? BuildArcGeometry(double pct)
    {
        if (pct <= 0.5) return null;
        if (pct >= 99.6)
        {
            return new EllipseGeometry(new Point(Center, Center), Radius, Radius);
        }

        double angleRad = (pct / 100.0) * 2.0 * Math.PI;
        double startX = Center;
        double startY = Center - Radius;
        double endX = Center + Radius * Math.Sin(angleRad);
        double endY = Center - Radius * Math.Cos(angleRad);
        bool isLargeArc = pct > 50.0;

        var fig = new PathFigure
        {
            StartPoint = new Point(startX, startY),
            IsClosed = false
        };
        fig.Segments.Add(new ArcSegment(
            new Point(endX, endY),
            new Size(Radius, Radius),
            0,
            isLargeArc,
            SweepDirection.Clockwise,
            isStroked: true));

        var geom = new PathGeometry();
        geom.Figures.Add(fig);
        geom.Freeze();
        return geom;
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
