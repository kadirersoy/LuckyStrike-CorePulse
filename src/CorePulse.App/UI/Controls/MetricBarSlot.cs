using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CorePulse.App.UI.Controls;

/// <summary>
/// İsteğe bağlı durum noktalı, bar göstergeli tek satır donanım metrik kutusu.
/// </summary>
public sealed class MetricBarSlot : Border
{
    private static readonly SolidColorBrush SlotBg = CreateFrozen(0x0E, 0x15, 0x25);
    private static readonly SolidColorBrush SlotBorder = CreateFrozen(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush TrackBg = CreateFrozen(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush LabelBrush = CreateFrozen(0xCB, 0xD5, 0xE1);

    private readonly Ellipse? _dot;
    private readonly TextBlock _labelText;
    private readonly TextBlock _valueText;
    private readonly Border _fillBar;
    private readonly Grid _barTrack;

    private string _lastValue = string.Empty;
    private int _lastPctBucket = -1;
    private Brush? _lastBrush;

    public MetricBarSlot(string label, bool showDot = false, bool showBar = true)
    {
        Background = SlotBg;
        BorderBrush = SlotBorder;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(9, 6, 9, 6);
        Margin = new Thickness(0, 0, 0, 5);

        var outer = new StackPanel();

        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (showDot)
        {
            _dot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = ColorGradeHelper.EmeraldBrush,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            leftStack.Children.Add(_dot);
        }

        _labelText = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            Foreground = LabelBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        leftStack.Children.Add(_labelText);

        _valueText = new TextBlock
        {
            Text = "—",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12.5,
            FontWeight = FontWeights.Bold,
            Foreground = ColorGradeHelper.CyanBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };

        Grid.SetColumn(leftStack, 0);
        Grid.SetColumn(_valueText, 1);
        topGrid.Children.Add(leftStack);
        topGrid.Children.Add(_valueText);
        outer.Children.Add(topGrid);

        _barTrack = new Grid
        {
            Height = 5,
            Margin = new Thickness(0, 5, 0, 0),
            ClipToBounds = true,
            Visibility = showBar ? Visibility.Visible : Visibility.Collapsed
        };
        _barTrack.Children.Add(new Border
        {
            Background = TrackBg,
            CornerRadius = new CornerRadius(2.5)
        });
        _fillBar = new Border
        {
            Background = ColorGradeHelper.EmeraldBrush,
            CornerRadius = new CornerRadius(2.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 0
        };
        _barTrack.Children.Add(_fillBar);
        _barTrack.SizeChanged += (_, _) => UpdateFillWidth();

        outer.Children.Add(_barTrack);
        Child = outer;
    }

    public void SetLabel(string label)
    {
        if (_labelText.Text != label)
            _labelText.Text = label;
    }

    public void UpdateValue(string displayValue, double percent, bool isAvailable = true, SolidColorBrush? overrideBrush = null)
    {
        string text = isAvailable && !string.IsNullOrWhiteSpace(displayValue) ? displayValue : "—";
        double pct = isAvailable ? Math.Clamp(percent, 0, 100) : 0;
        int bucket = (int)Math.Round(pct);
        var brush = overrideBrush ?? ColorGradeHelper.GetGradeBrush(pct, !isAvailable);

        if (_lastValue != text)
        {
            _lastValue = text;
            _valueText.Text = text;
        }

        if (_lastBrush != brush)
        {
            _lastBrush = brush;
            _valueText.Foreground = brush;
            _fillBar.Background = brush;
            if (_dot != null) _dot.Fill = brush;
        }

        if (_lastPctBucket != bucket)
        {
            _lastPctBucket = bucket;
            UpdateFillWidth();
        }
    }

    private void UpdateFillWidth()
    {
        if (_barTrack.Visibility != Visibility.Visible || _barTrack.ActualWidth <= 0) return;
        double pct = _lastPctBucket < 0 ? 0 : Math.Clamp(_lastPctBucket, 0, 100);
        _fillBar.Width = _barTrack.ActualWidth * (pct / 100.0);
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
