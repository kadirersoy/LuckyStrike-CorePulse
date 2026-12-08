using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CorePulse.App.UI.Controls;

/// <summary>
/// Kart altında son 60 örneği çizen, tıklayınca detaylı grafik penceresini açan trend şeridi.
/// </summary>
public sealed class SparklineStrip : Border
{
    private static readonly SolidColorBrush StripBg = CreateFrozen(0x07, 0x0B, 0x14);
    private static readonly SolidColorBrush StripBorder = CreateFrozen(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush StripHoverBorder = CreateFrozen(0x22, 0xD3, 0xEE);
    private static readonly SolidColorBrush MutedBrush = CreateFrozen(0x94, 0xA3, 0xB8);

    private readonly TextBlock _titleLabel;
    private readonly Polyline _line;
    private readonly Canvas _canvas;
    private readonly TextBlock _peakLabel;
    private readonly Button _resetBtn;
    private List<float> _lastPoints = new();

    public string GroupKey { get; }
    public event Action<string>? StripClicked;
    public event Action? ResetPeaksClicked;

    public SparklineStrip(string groupKey, string label, SolidColorBrush lineBrush)
    {
        GroupKey = groupKey;
        Background = StripBg;
        BorderBrush = StripBorder;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(9);
        Padding = new Thickness(9, 4, 7, 4);
        Margin = new Thickness(0, 6, 0, 0);
        Cursor = Cursors.Hand;

        MouseEnter += (_, _) => BorderBrush = StripHoverBorder;
        MouseLeave += (_, _) => BorderBrush = StripBorder;
        MouseLeftButtonUp += (_, _) => StripClicked?.Invoke(GroupKey);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _titleLabel = new TextBlock
        {
            Text = label,
            FontSize = 10,
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };

        _canvas = new Canvas
        {
            Height = 20,
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        _line = new Polyline
        {
            Stroke = lineBrush,
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round
        };
        _canvas.Children.Add(_line);
        _canvas.SizeChanged += (_, _) => RedrawLine();

        _peakLabel = new TextBlock
        {
            Text = "",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10,
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 2, 0)
        };

        _resetBtn = new Button
        {
            Content = "↺",
            FontSize = 10,
            Padding = new Thickness(4, 0, 4, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = MutedBrush,
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed,
            ToolTip = Loc.T("Oturum Tepelerini Sıfırla", "Reset Session Peaks")
        };
        _resetBtn.Click += (_, e) =>
        {
            e.Handled = true;
            ResetPeaksClicked?.Invoke();
        };
        _resetBtn.MouseLeftButtonUp += (_, e) => e.Handled = true;

        Grid.SetColumn(_titleLabel, 0);
        Grid.SetColumn(_canvas, 1);
        Grid.SetColumn(_peakLabel, 2);
        Grid.SetColumn(_resetBtn, 3);

        grid.Children.Add(_titleLabel);
        grid.Children.Add(_canvas);
        grid.Children.Add(_peakLabel);
        grid.Children.Add(_resetBtn);
        Child = grid;
    }

    public void SetLabel(string label)
    {
        if (_titleLabel.Text != label)
            _titleLabel.Text = label;
        _resetBtn.ToolTip = Loc.T("Oturum Tepelerini Sıfırla", "Reset Session Peaks");
    }

    public void UpdateSparkline(List<float> values, string peakText)
    {
        _lastPoints = values ?? new List<float>();
        RedrawLine();

        if (_peakLabel.Text != peakText)
            _peakLabel.Text = peakText;
        _resetBtn.Visibility = string.IsNullOrEmpty(peakText) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RedrawLine()
    {
        double w = _canvas.ActualWidth;
        double h = _canvas.ActualHeight;
        if (w <= 4 || h <= 4 || _lastPoints.Count < 2)
        {
            _line.Points = new PointCollection();
            return;
        }

        float min = float.MaxValue, max = float.MinValue;
        for (int i = 0; i < _lastPoints.Count; i++)
        {
            if (_lastPoints[i] < min) min = _lastPoints[i];
            if (_lastPoints[i] > max) max = _lastPoints[i];
        }

        float range = max - min;
        if (range < 0.01f) range = 1f;

        var pts = new PointCollection(_lastPoints.Count);
        int count = _lastPoints.Count;
        for (int i = 0; i < count; i++)
        {
            double x = count > 1 ? (i / (double)(count - 1)) * w : w;
            double norm = (_lastPoints[i] - min) / range;
            double y = (h - 2) - norm * (h - 4);
            pts.Add(new Point(x, y));
        }
        _line.Points = pts;
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
