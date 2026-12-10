using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CorePulse.App.UI;
using CorePulse.App.UI.Controls;
using CorePulse.Core.Models;

namespace CorePulse.App.Windows;

/// <summary>
/// Saf WPF tabanlı bağımsız mini HUD overlay penceresi:
/// - Her Zaman Üstte (📌), Saydamlık Döngüsü (◐ %100–%55), Tıklama Geçirgen Overlay (👻)
/// - Ctrl/Alt + Scroll çerçeve içi zoom ve WM_GETMINMAXINFO uyumlu boyutlandırma.
/// </summary>
public sealed class PopoutHudWindow : Window
{
    private readonly CustomHudConfig _config;
    private readonly Action<CustomHudConfig>? _onPlacementChanged;
    private readonly ScaleTransform _zoomScale = new(1.0, 1.0);
    private readonly WrapPanel _metricsPanel;
    private readonly Border _rootBorder;
    private readonly Dictionary<string, Action<SensorWebValue>> _updaters = new(StringComparer.OrdinalIgnoreCase);

    private double _opacityLevel = 1.0;
    private bool _isClickThrough;

    public string HudId => _config.Id;
    public bool IsClickThrough => _isClickThrough;
    public event Action<PopoutHudWindow, bool>? ClickThroughChanged;

    public PopoutHudWindow(CustomHudConfig config, bool autoPin = false, Action<CustomHudConfig>? onPlacementChanged = null)
    {
        _config = config;
        _onPlacementChanged = onPlacementChanged;
        _opacityLevel = config.Opacity > 0.4 ? config.Opacity : 1.0;

        Title = $"CorePulse HUD • {config.Icon} {config.Name}";
        Width = config.Width is >= 230 ? config.Width.Value : (config.SensorKeys.Count <= 2 ? 320 : 400);
        Height = config.Height is >= 140
            ? config.Height.Value
            : (config.Style == "compact"
                ? 95 + config.SensorKeys.Count * 36
                : (config.SensorKeys.Count <= 2 ? 200 : 320));
        MinWidth = 230;
        MinHeight = 140;
        Background = CreateFrozen(0x08, 0x0C, 0x14);

        if (config.Left.HasValue && config.Top.HasValue)
        {
            WindowChromeHelper.RestoreWindowPlacementSafely(this, config.Left, config.Top, Width, Height, isMaximized: false);
        }
        else
        {
            WindowChromeHelper.ApplyHudCornerPosition(this, config.Position);
        }
        WindowChromeHelper.ApplyDarkFramelessChrome(this);

        SourceInitialized += (_, _) =>
        {
            WindowChromeHelper.AttachMinMaxHook(this);
            ApplyOverlayAppearance();
        };

        var bgDark = CreateFrozen(0x08, 0x0C, 0x14);
        var borderSlate = CreateFrozen(0x1E, 0x29, 0x3B);

        var rootGrid = new Grid { Background = bgDark, Margin = new Thickness(4) };
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Title Bar
        var headerBorder = new Border
        {
            Background = bgDark,
            BorderBrush = borderSlate,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Height = 34,
            Padding = new Thickness(10, 0, 8, 0)
        };
        var hGrid = new Grid();
        hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleLbl = new TextBlock
        {
            Text = $"{config.Icon} {config.Name}",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        Button pinBtn = null!;
        pinBtn = MakeCapBtn("📌", Loc.T("Her Zaman Üstte (Aç/Kapat)", "Toggle Always on Top"), () =>
        {
            Topmost = !Topmost;
            pinBtn.Background = Topmost ? CreateFrozen(0x0E, 0x74, 0x90) : CreateFrozen(0x0F, 0x17, 0x2A);
            pinBtn.Foreground = Topmost ? Brushes.White : ColorGradeHelper.MutedBrush;
        });

        Button opBtn = null!;
        opBtn = MakeCapBtn("◐", Loc.T("Saydamlık (%100 / %85 / %70 / %55)", "Opacity (100% / 85% / 70% / 55%)"), () =>
        {
            double[] steps = { 1.0, 0.85, 0.70, 0.55 };
            int idx = Array.FindIndex(steps, s => Math.Abs(s - _opacityLevel) < 0.05);
            _opacityLevel = steps[(idx + 1) % steps.Length];
            ApplyOverlayAppearance();
            bool dimmed = _opacityLevel < 0.99;
            opBtn.Background = dimmed ? CreateFrozen(0x0E, 0x74, 0x90) : CreateFrozen(0x0F, 0x17, 0x2A);
            opBtn.Foreground = dimmed ? Brushes.White : ColorGradeHelper.MutedBrush;
            PersistHudPlacement();
        });

        var ghostBtn = MakeCapBtn("👻", Loc.T("Tıklama Geçirgen Overlay", "Click-Through Overlay"), () =>
        {
            SetClickThrough(!_isClickThrough);
        });

        var closeBtn = MakeCapBtn("✕", Loc.T("Kapat", "Close"), Close, danger: true);

        btns.Children.Add(pinBtn);
        btns.Children.Add(opBtn);
        btns.Children.Add(ghostBtn);
        btns.Children.Add(closeBtn);

        Grid.SetColumn(titleLbl, 0);
        Grid.SetColumn(btns, 1);
        hGrid.Children.Add(titleLbl);
        hGrid.Children.Add(btns);
        headerBorder.Child = hGrid;

        headerBorder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else if (e.LeftButton == MouseButtonState.Pressed)
                try { DragMove(); } catch { }
        };

        // Metrics Container with LayoutTransform zoom
        _metricsPanel = new WrapPanel
        {
            Margin = new Thickness(8),
            Orientation = Orientation.Horizontal,
            LayoutTransform = _zoomScale
        };
        BuildSensorControls();

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _metricsPanel
        };

        Grid.SetRow(headerBorder, 0);
        Grid.SetRow(scroll, 1);
        rootGrid.Children.Add(headerBorder);
        rootGrid.Children.Add(scroll);

        _rootBorder = new Border
        {
            Background = bgDark,
            BorderBrush = borderSlate,
            BorderThickness = new Thickness(1),
            Child = rootGrid
        };
        Content = _rootBorder;

        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            _rootBorder.BorderThickness = new Thickness(max ? 0 : 1);
            rootGrid.Margin = new Thickness(max ? 0 : 4);
        };

        PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == ModifierKeys.Alt)
            {
                e.Handled = true;
                double next = Math.Clamp(_zoomScale.ScaleX + (e.Delta > 0 ? 0.08 : -0.08), 0.65, 1.45);
                _zoomScale.ScaleX = next;
                _zoomScale.ScaleY = next;
            }
        };

        if (autoPin)
        {
            Topmost = true;
            pinBtn.Background = CreateFrozen(0x0E, 0x74, 0x90);
            pinBtn.Foreground = Brushes.White;
            if (_opacityLevel > 0.99)
            {
                _opacityLevel = 0.85;
                opBtn.Background = CreateFrozen(0x0E, 0x74, 0x90);
                opBtn.Foreground = Brushes.White;
            }
        }

        Closing += (_, _) => PersistHudPlacement();
    }

    private void PersistHudPlacement()
    {
        try
        {
            if (double.IsNaN(Left) || double.IsNaN(Top) || double.IsNaN(Width) || double.IsNaN(Height))
                return;
            _config.Left = Left;
            _config.Top = Top;
            _config.Width = Width;
            _config.Height = Height;
            _config.Opacity = _opacityLevel;
            _onPlacementChanged?.Invoke(_config);
        }
        catch { }
    }

    public void SetClickThrough(bool enabled)
    {
        if (_isClickThrough == enabled) return;
        _isClickThrough = enabled;
        ApplyOverlayAppearance();
        ClickThroughChanged?.Invoke(this, enabled);
    }

    private void ApplyOverlayAppearance() => WindowChromeHelper.SetOverlayAppearance(this, _opacityLevel, _isClickThrough);

    private void BuildSensorControls()
    {
        _metricsPanel.Children.Clear();
        _updaters.Clear();

        foreach (string key in _config.SensorKeys)
        {
            var meta = SensorCatalog.FindHudSensor(key);
            string label = meta != null ? Loc.T(meta.LabelTr, meta.LabelEn) : key;

            if (_config.Style == "dials")
            {
                var gauge = new CircularGauge(label)
                {
                    Width = 112,
                    Margin = new Thickness(4)
                };
                _metricsPanel.Children.Add(gauge);
                _updaters[key] = sv =>
                {
                    bool avail = sv.Value != "—" && sv.Value != "--";
                    string txt = string.IsNullOrEmpty(sv.Unit) ? sv.Value : $"{sv.Value} {sv.Unit}";
                    gauge.UpdateValue(txt, sv.Percent, null, avail, ColorGradeHelper.GetBrushForSensor(key, sv));
                };
            }
            else if (_config.Style == "bars")
            {
                var bar = new MetricBarSlot(label, showDot: true, showBar: true)
                {
                    Width = 340,
                    Margin = new Thickness(3)
                };
                _metricsPanel.Children.Add(bar);
                _updaters[key] = sv =>
                {
                    bool avail = sv.Value != "—" && sv.Value != "--";
                    string txt = string.IsNullOrEmpty(sv.Unit) ? sv.Value : $"{sv.Value} {sv.Unit}";
                    bar.UpdateValue(txt, sv.Percent, avail, ColorGradeHelper.GetBrushForSensor(key, sv));
                };
            }
            else
            {
                var tile = new MetricTileSlot(label)
                {
                    Width = 165,
                    Margin = new Thickness(3)
                };
                _metricsPanel.Children.Add(tile);
                _updaters[key] = sv =>
                {
                    bool avail = sv.Value != "—" && sv.Value != "--";
                    string txt = string.IsNullOrEmpty(sv.Unit) ? sv.Value : $"{sv.Value} {sv.Unit}";
                    tile.UpdateValue(txt, sv.Percent, avail, ColorGradeHelper.GetBrushForSensor(key, sv));
                };
            }
        }
    }

    public void UpdateTelemetry(IReadOnlyDictionary<string, SensorWebValue> telemetry)
    {
        foreach (var (key, updater) in _updaters)
        {
            if (telemetry.TryGetValue(key, out var sv))
            {
                updater(sv);
            }
        }
    }

    private static Button MakeCapBtn(string sym, string tip, Action onClick, bool danger = false)
    {
        var b = new Button
        {
            Content = sym,
            Width = 26,
            Height = 24,
            Margin = new Thickness(3, 0, 0, 0),
            Background = CreateFrozen(0x0F, 0x17, 0x2A),
            Foreground = danger ? CreateFrozen(0xFC, 0xA5, 0xA5) : ColorGradeHelper.MutedBrush,
            BorderThickness = new Thickness(0),
            FontSize = 11,
            ToolTip = tip,
            Cursor = Cursors.Hand
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
