using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CorePulse.App.UI;
using CorePulse.Core.Services;

namespace CorePulse.App.Windows;

/// <summary>
/// Genişletilebilir, zaman saklama süresi ayarlı (1-120 dk), hover işaretçili ve özet kopyalamalı canlı grafik penceresi.
/// </summary>
public sealed class ChartDetailWindow : Window
{
    private readonly LiveHardwareMonitor _monitor;
    private readonly Action<int> _onRetentionChanged;
    private readonly Action _onCopySummary;

    private readonly string _groupKey;
    private readonly IReadOnlyList<ChartMetricDef> _metrics;
    private string _activeMetricKey;
    private List<HistorySample> _drawnSamples = new();

    private readonly StackPanel _tabsPanel;
    private readonly StackPanel _retentionBtnsPanel;
    private readonly TextBox _customMinBox;
    private readonly TextBlock _sampleInfoText;
    private readonly Canvas _chartCanvas;
    private readonly Line _gridMaxLine;
    private readonly Line _gridMidLine;
    private readonly Line _gridMinLine;
    private readonly TextBlock _yMaxLabel;
    private readonly TextBlock _yMidLabel;
    private readonly TextBlock _yMinLabel;
    private readonly TextBlock _xStartLabel;
    private readonly TextBlock _xEndLabel;
    private readonly Polygon _areaPolygon;
    private readonly Polyline _linePolyline;
    private readonly Line _hoverLine;
    private readonly Border _hoverBadge;
    private readonly TextBlock _hoverText;

    private readonly TextBlock _curStat;
    private readonly TextBlock _minStat;
    private readonly TextBlock _avgStat;
    private readonly TextBlock _maxStat;

    private readonly DispatcherTimer _refreshTimer;

    public ChartDetailWindow(
        LiveHardwareMonitor monitor,
        string groupKey,
        Action<int> onRetentionChanged,
        Action onCopySummary)
    {
        _monitor = monitor;
        _groupKey = groupKey;
        _onRetentionChanged = onRetentionChanged;
        _onCopySummary = onCopySummary;

        _metrics = SensorCatalog.GetChartGroup(groupKey);
        _activeMetricKey = _metrics.Count > 0 ? _metrics[0].Key : groupKey;

        Title = Loc.T("CorePulse - Canlı Performans Grafiği", "CorePulse - Live Performance Chart");
        Width = 780;
        Height = 520;
        MinWidth = 520;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = CreateFrozen(0x0D, 0x13, 0x1F);
        WindowChromeHelper.ApplyDarkFramelessChrome(this);

        SourceInitialized += (_, _) => WindowChromeHelper.AttachMinMaxHook(this);

        var rootBorder = new Border
        {
            Background = CreateFrozen(0x0D, 0x13, 0x1F),
            BorderBrush = CreateFrozen(0x22, 0xD3, 0xEE),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14)
        };

        var rootGrid = new Grid();
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 1. Header Bar
        var header = new Border
        {
            Padding = new Thickness(16, 12, 14, 10),
            BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Background = Brushes.Transparent
        };
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource == header)
                try { DragMove(); } catch { }
        };

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleStack.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                try { DragMove(); } catch { }
        };
        titleStack.Children.Add(new TextBlock { Text = "📈 ", FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
        var innerTitle = new StackPanel();
        innerTitle.Children.Add(new TextBlock
        {
            Text = Loc.T("Canlı Performans Grafiği", "Live Performance Chart"),
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White
        });
        _sampleInfoText = new TextBlock
        {
            Text = "",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Foreground = ColorGradeHelper.MutedBrush
        };
        innerTitle.Children.Add(_sampleInfoText);
        titleStack.Children.Add(innerTitle);

        var actionStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var copyBtn = new Button
        {
            Content = Loc.T("📋 Raporu Kopyala", "📋 Copy Summary"),
            Margin = new Thickness(0, 0, 8, 0),
            Style = Application.Current.FindResource("DarkPillButtonStyle") as Style
        };
        copyBtn.Click += (_, _) => _onCopySummary();

        var closeBtn = new Button
        {
            Content = "✕",
            Style = Application.Current.FindResource("DangerCaptionButtonStyle") as Style
        };
        closeBtn.Click += (_, _) => Close();

        actionStack.Children.Add(copyBtn);
        actionStack.Children.Add(closeBtn);

        Grid.SetColumn(titleStack, 0);
        Grid.SetColumn(actionStack, 1);
        headerGrid.Children.Add(titleStack);
        headerGrid.Children.Add(actionStack);
        header.Child = headerGrid;

        // 2. Metric Tabs
        _tabsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(16, 10, 16, 4)
        };
        RebuildTabs();

        // 3. History Retention Bar (1 / 5 / 15 / 30 / 60 dk + Custom 1-120)
        var retBar = new Border
        {
            Margin = new Thickness(16, 4, 16, 8),
            Padding = new Thickness(10, 6, 10, 6),
            Background = CreateFrozen(0x09, 0x0E, 0x1A),
            BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10)
        };
        var retRow = new DockPanel();
        var retLbl = new TextBlock
        {
            Text = Loc.T("🕒 Veri Saklama Süresi:", "🕒 History Window:"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateFrozen(0xCB, 0xD5, 0xE1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        _retentionBtnsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var customStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        _customMinBox = new TextBox
        {
            Width = 46,
            Text = _monitor.HistoryRetentionMinutes.ToString(CultureInfo.InvariantCulture),
            TextAlignment = TextAlignment.Center,
            Padding = new Thickness(4, 2, 4, 2),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            ToolTip = Loc.T("1 - 120 dakika", "1 - 120 minutes")
        };
        var unitLbl = new TextBlock
        {
            Text = Loc.T(" dk ", " min "),
            FontSize = 11,
            Foreground = ColorGradeHelper.MutedBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        var applyBtn = MakePillBtn(Loc.T("Uygula", "Apply"), true, () =>
        {
            if (int.TryParse(_customMinBox.Text.Trim(), out int mins))
            {
                ApplyRetention(mins);
            }
        });
        customStack.Children.Add(_customMinBox);
        customStack.Children.Add(unitLbl);
        customStack.Children.Add(applyBtn);

        DockPanel.SetDock(retLbl, Dock.Left);
        DockPanel.SetDock(customStack, Dock.Right);
        retRow.Children.Add(retLbl);
        retRow.Children.Add(customStack);
        retRow.Children.Add(_retentionBtnsPanel);
        retBar.Child = retRow;
        RebuildRetentionButtons();

        // 4. Vector Chart Canvas
        var chartOuter = new Border
        {
            Margin = new Thickness(16, 0, 16, 10),
            Padding = new Thickness(10),
            Background = CreateFrozen(0x07, 0x0B, 0x14),
            BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12)
        };

        _chartCanvas = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        _gridMaxLine = CreateGridLine();
        _gridMidLine = CreateGridLine();
        _gridMinLine = CreateGridLine();
        _yMaxLabel = CreateAxisLabel();
        _yMidLabel = CreateAxisLabel();
        _yMinLabel = CreateAxisLabel();
        _xStartLabel = CreateAxisLabel();
        _xEndLabel = CreateAxisLabel();
        _areaPolygon = new Polygon();
        _linePolyline = new Polyline { StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round };
        _hoverLine = new Line
        {
            Stroke = CreateFrozen(0x47, 0x55, 0x69),
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Visibility = Visibility.Collapsed
        };
        _hoverText = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = ColorGradeHelper.CyanBrush
        };
        _hoverBadge = new Border
        {
            Background = CreateFrozen(0x0F, 0x17, 0x2A),
            BorderBrush = ColorGradeHelper.CyanBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 3, 7, 3),
            Child = _hoverText,
            Visibility = Visibility.Collapsed
        };

        _chartCanvas.Children.Add(_gridMaxLine);
        _chartCanvas.Children.Add(_gridMidLine);
        _chartCanvas.Children.Add(_gridMinLine);
        _chartCanvas.Children.Add(_areaPolygon);
        _chartCanvas.Children.Add(_linePolyline);
        _chartCanvas.Children.Add(_yMaxLabel);
        _chartCanvas.Children.Add(_yMidLabel);
        _chartCanvas.Children.Add(_yMinLabel);
        _chartCanvas.Children.Add(_xStartLabel);
        _chartCanvas.Children.Add(_xEndLabel);
        _chartCanvas.Children.Add(_hoverLine);
        _chartCanvas.Children.Add(_hoverBadge);
        _chartCanvas.SizeChanged += (_, _) => RedrawChart();
        _chartCanvas.MouseMove += OnChartMouseMove;
        _chartCanvas.MouseLeave += (_, _) =>
        {
            _hoverLine.Visibility = Visibility.Collapsed;
            _hoverBadge.Visibility = Visibility.Collapsed;
        };
        chartOuter.Child = _chartCanvas;

        // 5. Stat Footer Grid
        var statGrid = new Grid { Margin = new Thickness(16, 0, 16, 14) };
        for (int c = 0; c < 4; c++)
            statGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _curStat = CreateStatBox(statGrid, 0, Loc.T("Anlık", "Current"), ColorGradeHelper.CyanBrush);
        _minStat = CreateStatBox(statGrid, 1, "Min", ColorGradeHelper.EmeraldBrush);
        _avgStat = CreateStatBox(statGrid, 2, Loc.T("Ortalama", "Average"), Brushes.White);
        _maxStat = CreateStatBox(statGrid, 3, "Max / Peak", ColorGradeHelper.AmberBrush);

        Grid.SetRow(header, 0);
        Grid.SetRow(_tabsPanel, 1);
        Grid.SetRow(retBar, 2);
        Grid.SetRow(chartOuter, 3);
        Grid.SetRow(statGrid, 4);

        rootGrid.Children.Add(header);
        rootGrid.Children.Add(_tabsPanel);
        rootGrid.Children.Add(retBar);
        rootGrid.Children.Add(chartOuter);
        rootGrid.Children.Add(statGrid);
        rootBorder.Child = rootGrid;
        Content = rootBorder;

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) => RedrawChart();
        _refreshTimer.Start();

        Closed += (_, _) => _refreshTimer.Stop();
        Loaded += (_, _) => RedrawChart();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
    }

    private void ApplyRetention(int mins)
    {
        int clamped = ConfigService.NormalizeHistoryRetentionMinutes(mins);
        _onRetentionChanged(clamped);
        _customMinBox.Text = clamped.ToString(CultureInfo.InvariantCulture);
        RebuildRetentionButtons();
        RedrawChart();
    }

    private void RebuildTabs()
    {
        _tabsPanel.Children.Clear();
        foreach (var m in _metrics)
        {
            bool active = m.Key == _activeMetricKey;
            var btn = MakePillBtn(Loc.T(m.LabelTr, m.LabelEn), active, () =>
            {
                _activeMetricKey = m.Key;
                RebuildTabs();
                RedrawChart();
            });
            btn.Margin = new Thickness(0, 0, 6, 0);
            _tabsPanel.Children.Add(btn);
        }
    }

    private void RebuildRetentionButtons()
    {
        _retentionBtnsPanel.Children.Clear();
        int cur = _monitor.HistoryRetentionMinutes;
        int[] presets = { 1, 5, 15, 30, 60 };
        foreach (int p in presets)
        {
            int mins = p;
            var btn = MakePillBtn($"{mins} " + Loc.T("dk", "m"), cur == mins, () => ApplyRetention(mins));
            btn.Margin = new Thickness(0, 0, 5, 0);
            _retentionBtnsPanel.Children.Add(btn);
        }
    }

    private void RedrawChart()
    {
        var activeMeta = _metrics.FirstOrDefault(m => m.Key == _activeMetricKey)
                         ?? new ChartMetricDef(_activeMetricKey, _activeMetricKey, _activeMetricKey, "", "#22D3EE");

        var stats = _monitor.GetHistorySeries(_activeMetricKey, 260);
        _drawnSamples = stats.Points;

        _sampleInfoText.Text = Loc.T(
            $"Son {_monitor.HistoryRetentionMinutes} dk • {stats.TotalSamples} ölçüm",
            $"Last {_monitor.HistoryRetentionMinutes} min • {stats.TotalSamples} samples");

        string FormatVal(float v) => stats.TotalSamples == 0
            ? "—"
            : activeMeta.Unit is "MB/s" or "W" or "GB"
                ? $"{v:F1} {activeMeta.Unit}".Trim()
                : $"{Math.Round(v)} {activeMeta.Unit}".Trim();

        _curStat.Text = FormatVal(stats.Current);
        _minStat.Text = FormatVal(stats.Min);
        _avgStat.Text = FormatVal(stats.Avg);
        _maxStat.Text = FormatVal(stats.Max);

        double w = _chartCanvas.ActualWidth;
        double h = _chartCanvas.ActualHeight;
        if (w <= 10 || h <= 30 || _drawnSamples.Count < 2)
        {
            _linePolyline.Points = new PointCollection();
            _areaPolygon.Points = new PointCollection();
            _gridMaxLine.Visibility = Visibility.Collapsed;
            _gridMidLine.Visibility = Visibility.Collapsed;
            _gridMinLine.Visibility = Visibility.Collapsed;
            _yMaxLabel.Text = "";
            _yMidLabel.Text = "";
            _yMinLabel.Text = "";
            _xStartLabel.Text = "";
            _xEndLabel.Text = "";
            return;
        }

        var color = (Color)ColorConverter.ConvertFromString(activeMeta.HexColor);
        var lineBrush = new SolidColorBrush(color);
        lineBrush.Freeze();
        _linePolyline.Stroke = lineBrush;

        var fillGrad = new LinearGradientBrush(
            Color.FromArgb(95, color.R, color.G, color.B),
            Color.FromArgb(4, color.R, color.G, color.B),
            90);
        fillGrad.Freeze();
        _areaPolygon.Fill = fillGrad;

        float min = stats.Min;
        float max = stats.Max;
        float range = max - min;
        if (range < 0.1f) { min = Math.Max(0, min - 2); max += 2; range = max - min; }

        const double padTop = 12.0;
        const double padBottom = 22.0;
        double plotBottom = Math.Max(padTop + 10, h - padBottom);
        double plotHeight = plotBottom - padTop;
        double midY = padTop + plotHeight / 2.0;

        PositionGridLine(_gridMaxLine, padTop, w);
        PositionGridLine(_gridMidLine, midY, w);
        PositionGridLine(_gridMinLine, plotBottom, w);

        float midVal = (min + max) * 0.5f;
        _yMaxLabel.Text = FormatVal(max);
        _yMidLabel.Text = FormatVal(midVal);
        _yMinLabel.Text = FormatVal(min);
        Canvas.SetLeft(_yMaxLabel, 4); Canvas.SetTop(_yMaxLabel, Math.Max(0, padTop - 11));
        Canvas.SetLeft(_yMidLabel, 4); Canvas.SetTop(_yMidLabel, Math.Max(0, midY - 11));
        Canvas.SetLeft(_yMinLabel, 4); Canvas.SetTop(_yMinLabel, Math.Max(0, plotBottom - 13));

        string startTs = DateTimeOffset.FromUnixTimeMilliseconds(_drawnSamples[0].TimestampUtcMs).LocalDateTime.ToString("HH:mm:ss");
        string endTs = DateTimeOffset.FromUnixTimeMilliseconds(_drawnSamples[^1].TimestampUtcMs).LocalDateTime.ToString("HH:mm:ss");
        _xStartLabel.Text = startTs;
        _xEndLabel.Text = endTs;
        Canvas.SetLeft(_xStartLabel, 4); Canvas.SetTop(_xStartLabel, Math.Max(0, h - 14));
        Canvas.SetLeft(_xEndLabel, Math.Max(4, w - 54)); Canvas.SetTop(_xEndLabel, Math.Max(0, h - 14));

        var linePts = new PointCollection(_drawnSamples.Count);
        var polyPts = new PointCollection(_drawnSamples.Count + 2);

        for (int i = 0; i < _drawnSamples.Count; i++)
        {
            double x = _drawnSamples.Count > 1 ? (i / (double)(_drawnSamples.Count - 1)) * w : w;
            double norm = (_drawnSamples[i].Value - min) / range;
            double y = plotBottom - norm * plotHeight;
            var p = new Point(x, y);
            linePts.Add(p);
            polyPts.Add(p);
        }

        polyPts.Add(new Point(w, plotBottom));
        polyPts.Add(new Point(0, plotBottom));

        _linePolyline.Points = linePts;
        _areaPolygon.Points = polyPts;
    }

    private static Line CreateGridLine() => new()
    {
        Stroke = CreateFrozen(0x1E, 0x29, 0x3B),
        StrokeThickness = 1,
        StrokeDashArray = new DoubleCollection { 4, 4 },
        Visibility = Visibility.Collapsed
    };

    private static TextBlock CreateAxisLabel() => new()
    {
        FontFamily = new FontFamily("Consolas"),
        FontSize = 10,
        Foreground = CreateFrozen(0x64, 0x74, 0x8B)
    };

    private static void PositionGridLine(Line line, double y, double width)
    {
        line.X1 = 0;
        line.X2 = width;
        line.Y1 = y;
        line.Y2 = y;
        line.Visibility = Visibility.Visible;
    }

    private void OnChartMouseMove(object sender, MouseEventArgs e)
    {
        if (_drawnSamples.Count < 2) return;
        double w = _chartCanvas.ActualWidth;
        double h = _chartCanvas.ActualHeight;
        if (w <= 4 || h <= 4) return;

        Point pos = e.GetPosition(_chartCanvas);
        double relX = Math.Clamp(pos.X / w, 0, 1);
        int idx = Math.Clamp((int)Math.Round(relX * (_drawnSamples.Count - 1)), 0, _drawnSamples.Count - 1);

        var sample = _drawnSamples[idx];
        var meta = _metrics.FirstOrDefault(m => m.Key == _activeMetricKey);
        string unit = meta?.Unit ?? "";
        string ts = DateTimeOffset.FromUnixTimeMilliseconds(sample.TimestampUtcMs).LocalDateTime.ToString("HH:mm:ss");
        _hoverText.Text = $"{ts}  •  {sample.Value:F1} {unit}".Trim();

        double x = (idx / (double)(_drawnSamples.Count - 1)) * w;
        _hoverLine.X1 = x;
        _hoverLine.X2 = x;
        _hoverLine.Y1 = 0;
        _hoverLine.Y2 = h;
        _hoverLine.Visibility = Visibility.Visible;

        double badgeX = x > w * 0.65 ? Math.Max(4, x - 145) : Math.Min(w - 135, x + 8);
        Canvas.SetLeft(_hoverBadge, badgeX);
        Canvas.SetTop(_hoverBadge, 4);
        _hoverBadge.Visibility = Visibility.Visible;
    }

    private static TextBlock CreateStatBox(Grid parent, int col, string title, Brush valBrush)
    {
        var box = new Border
        {
            Background = CreateFrozen(0x09, 0x0E, 0x1A),
            BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 7, 8, 7),
            Margin = new Thickness(col == 0 ? 0 : 4, 0, col == 3 ? 0 : 4, 0)
        };
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 10.5,
            Foreground = ColorGradeHelper.MutedBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        var val = new TextBlock
        {
            Text = "—",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = valBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0)
        };
        sp.Children.Add(val);
        box.Child = sp;
        Grid.SetColumn(box, col);
        parent.Children.Add(box);
        return val;
    }

    private static Button MakePillBtn(string text, bool active, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 11.5,
            FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
            Background = active ? CreateFrozen(0x08, 0x91, 0xB2) : CreateFrozen(0x1E, 0x29, 0x3B),
            Foreground = active ? Brushes.White : CreateFrozen(0xCB, 0xD5, 0xE1),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
