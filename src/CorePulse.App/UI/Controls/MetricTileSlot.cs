using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CorePulse.App.UI.Controls;

/// <summary>
/// Alt sırada ikili yan yana yerleşen kompakt telemetri kutucuğu.
/// </summary>
public sealed class MetricTileSlot : Border
{
    private static readonly SolidColorBrush TileBg = CreateFrozen(0x09, 0x0E, 0x1A);
    private static readonly SolidColorBrush TileBorder = CreateFrozen(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush LabelBrush = CreateFrozen(0x94, 0xA3, 0xB8);

    private readonly TextBlock _labelText;
    private readonly TextBlock _valueText;
    private string _lastValue = string.Empty;
    private Brush? _lastBrush;

    public MetricTileSlot(string label)
    {
        Background = TileBg;
        BorderBrush = TileBorder;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(9, 6, 9, 6);

        var stack = new StackPanel();
        _labelText = new TextBlock
        {
            Text = label,
            FontSize = 10,
            Foreground = LabelBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _valueText = new TextBlock
        {
            Text = "—",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Foreground = ColorGradeHelper.EmeraldBrush,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        stack.Children.Add(_labelText);
        stack.Children.Add(_valueText);
        Child = stack;
    }

    public void SetLabel(string label)
    {
        if (_labelText.Text != label)
            _labelText.Text = label;
    }

    public void UpdateValue(string displayValue, double percent = 25, bool isAvailable = true, SolidColorBrush? overrideBrush = null)
    {
        string text = isAvailable && !string.IsNullOrWhiteSpace(displayValue) ? displayValue : "—";
        var brush = overrideBrush ?? ColorGradeHelper.GetGradeBrush(percent, !isAvailable);

        if (_lastValue != text)
        {
            _lastValue = text;
            _valueText.Text = text;
        }
        if (_lastBrush != brush)
        {
            _lastBrush = brush;
            _valueText.Foreground = brush;
        }
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
