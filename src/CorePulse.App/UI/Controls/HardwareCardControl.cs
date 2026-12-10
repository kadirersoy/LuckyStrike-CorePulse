using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CorePulse.App.UI.Controls;

/// <summary>
/// Tüm donanım kartlarını barındıran modüler WPF konteyneri:
/// - Kilitli/düzenleme modu, genişlik seçimi (Oto/2x/3x), Alt+Tık genişlik döngüsü, sıralama okları ve sesli eşik uyarısı.
/// </summary>
public sealed class HardwareCardControl : Border
{
    private static readonly SolidColorBrush CardBg = CreateFrozen(0x11, 0x16, 0x22);
    private static readonly SolidColorBrush CardBorder = CreateFrozen(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush CardAlertBorder = CreateFrozen(0xF4, 0x3F, 0x5E);
    private static readonly SolidColorBrush HeaderSeparator = CreateFrozen(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush ModelBrush = CreateFrozen(0xF8, 0xFA, 0xFC);

    private readonly TextBlock _categoryText;
    private readonly TextBlock _titleText;
    private readonly StackPanel _headerBadgeStack;
    private readonly Border _extraPillBadge;
    private readonly TextBlock _extraPillText;
    private readonly StackPanel _contentStack;
    private readonly StackPanel _editFooterBar;
    private readonly Button _span1Btn;
    private readonly Button _span2Btn;
    private readonly Button _span3Btn;

    private int _spanMode = 1;
    private DateTime _lastAlertBeepUtc = DateTime.MinValue;
    private DateTime _lastAlertEventUtc = DateTime.MinValue;

    public string CardId { get; }
    public float CriticalThreshold { get; set; } = 85f;
    public bool AudioAlertEnabled { get; set; }

    public event Action<HardwareCardControl, int>? SpanChanged;
    public event Action<HardwareCardControl, int>? MoveRequested;
    public event Action<HardwareCardControl>? SettingsRequested;
    public event Action<string, double, float>? AlertTriggered;

    public HardwareCardControl(string cardId, string categoryTitle, string modelTitle)
    {
        CardId = cardId;
        Background = CardBg;
        BorderBrush = CardBorder;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(13);
        MinHeight = 325;

        ResponsiveCardGrid.SetSpanMode(this, 1);

        MouseLeftButtonDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Alt)
            {
                e.Handled = true;
                int next = _spanMode switch { 1 => 2, 2 => 3, _ => 1 };
                SetSpanMode(next, notify: true);
            }
        };

        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Optional edit bar

        // Header
        var headerBorder = new Border
        {
            BorderBrush = HeaderSeparator,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 0, 0, 7),
            Margin = new Thickness(0, 0, 0, 8)
        };
        var headerStack = new StackPanel();

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _categoryText = new TextBlock
        {
            Text = categoryTitle.ToUpperInvariant(),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = ColorGradeHelper.CyanBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _headerBadgeStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        _extraPillBadge = new Border
        {
            Background = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderBrush = CreateFrozen(0x33, 0x41, 0x55),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(4, 0, 0, 0),
            Visibility = Visibility.Collapsed
        };
        _extraPillText = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = ColorGradeHelper.CyanBrush
        };
        _extraPillBadge.Child = _extraPillText;
        _headerBadgeStack.Children.Add(_extraPillBadge);

        Grid.SetColumn(_categoryText, 0);
        Grid.SetColumn(_headerBadgeStack, 1);
        topRow.Children.Add(_categoryText);
        topRow.Children.Add(_headerBadgeStack);

        _titleText = new TextBlock
        {
            Text = modelTitle,
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = ModelBrush,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = modelTitle
        };

        headerStack.Children.Add(topRow);
        headerStack.Children.Add(_titleText);
        headerBorder.Child = headerStack;

        // Body
        _contentStack = new StackPanel { VerticalAlignment = VerticalAlignment.Stretch };
        var bodyDock = new DockPanel { LastChildFill = true };
        bodyDock.Children.Add(_contentStack);

        // Edit Mode Bar (gizli varsayılan)
        _editFooterBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed
        };

        var moveLeftBtn = MakeMiniBtn("◀", () => MoveRequested?.Invoke(this, -1));
        var moveRightBtn = MakeMiniBtn("▶", () => MoveRequested?.Invoke(this, 1));
        _span1Btn = MakeMiniBtn("1x", () => SetSpanMode(1, notify: true));
        _span2Btn = MakeMiniBtn("2x", () => SetSpanMode(2, notify: true));
        _span3Btn = MakeMiniBtn("3x", () => SetSpanMode(3, notify: true));
        var cfgBtn = MakeMiniBtn("⚙️", () => SettingsRequested?.Invoke(this));

        _editFooterBar.Children.Add(moveLeftBtn);
        _editFooterBar.Children.Add(moveRightBtn);
        _editFooterBar.Children.Add(new Border { Width = 8 });
        _editFooterBar.Children.Add(_span1Btn);
        _editFooterBar.Children.Add(_span2Btn);
        _editFooterBar.Children.Add(_span3Btn);
        _editFooterBar.Children.Add(new Border { Width = 8 });
        _editFooterBar.Children.Add(cfgBtn);

        Grid.SetRow(headerBorder, 0);
        Grid.SetRow(bodyDock, 1);
        Grid.SetRow(_editFooterBar, 2);

        mainGrid.Children.Add(headerBorder);
        mainGrid.Children.Add(bodyDock);
        mainGrid.Children.Add(_editFooterBar);
        Child = mainGrid;

        SyncSpanButtons();
    }

    public StackPanel ContentPanel => _contentStack;

    public void AddHeaderActionButton(string icon, string tooltip, Action onClick)
    {
        var btn = new Button
        {
            Content = icon,
            FontSize = 11,
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(4, 0, 0, 0),
            Background = CreateFrozen(0x0F, 0x17, 0x2A),
            BorderBrush = CreateFrozen(0x33, 0x41, 0x55),
            BorderThickness = new Thickness(1),
            Foreground = ColorGradeHelper.MutedBrush,
            Cursor = Cursors.Hand,
            ToolTip = tooltip
        };
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        _headerBadgeStack.Children.Add(btn);
    }

    public void SetCategoryTitle(string categoryTitle)
    {
        string upper = categoryTitle.ToUpperInvariant();
        if (_categoryText.Text != upper)
            _categoryText.Text = upper;
    }

    public void SetModelTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return;
        if (_titleText.Text != title)
        {
            _titleText.Text = title;
            _titleText.ToolTip = title;
        }
    }

    public void SetExtraPill(string? text, string? tooltip = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (_extraPillBadge.Visibility != Visibility.Collapsed)
                _extraPillBadge.Visibility = Visibility.Collapsed;
            return;
        }
        if (_extraPillText.Text != text)
            _extraPillText.Text = text;
        if (tooltip != null)
            _extraPillBadge.ToolTip = tooltip;
        if (_extraPillBadge.Visibility != Visibility.Visible)
            _extraPillBadge.Visibility = Visibility.Visible;
    }

    public void SetEditMode(bool isEditMode)
    {
        _editFooterBar.Visibility = isEditMode ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetSpanMode(int spanMode, bool notify)
    {
        _spanMode = spanMode is 2 or 3 ? spanMode : 1;
        ResponsiveCardGrid.SetSpanMode(this, _spanMode);
        SyncSpanButtons();
        if (notify) SpanChanged?.Invoke(this, _spanMode);
    }

    public int GetSpanMode() => _spanMode;

    public void EvaluateAlert(double? primaryMetricValue)
    {
        bool breached = primaryMetricValue.HasValue && primaryMetricValue.Value >= CriticalThreshold;
        bool triggered = AudioAlertEnabled && breached;

        var desiredBorder = triggered ? CardAlertBorder : CardBorder;
        if (BorderBrush != desiredBorder)
            BorderBrush = desiredBorder;

        if (breached && primaryMetricValue.HasValue && (DateTime.UtcNow - _lastAlertEventUtc).TotalSeconds >= 15)
        {
            _lastAlertEventUtc = DateTime.UtcNow;
            AlertTriggered?.Invoke(CardId, primaryMetricValue.Value, CriticalThreshold);
        }

        if (triggered && (DateTime.UtcNow - _lastAlertBeepUtc).TotalSeconds >= 15)
        {
            _lastAlertBeepUtc = DateTime.UtcNow;
            _ = Task.Run(() =>
            {
                try { Console.Beep(880, 140); } catch { }
            });
        }
    }

    private void SyncSpanButtons()
    {
        ApplySpanBtnStyle(_span1Btn, _spanMode == 1);
        ApplySpanBtnStyle(_span2Btn, _spanMode == 2);
        ApplySpanBtnStyle(_span3Btn, _spanMode == 3);
    }

    private static void ApplySpanBtnStyle(Button btn, bool active)
    {
        btn.Background = active ? CreateFrozen(0x0E, 0x74, 0x90) : CreateFrozen(0x1E, 0x29, 0x3B);
        btn.Foreground = active ? Brushes.White : ColorGradeHelper.MutedBrush;
        btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
    }

    private static Button MakeMiniBtn(string text, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10.5,
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 4, 0),
            BorderThickness = new Thickness(0),
            Background = CreateFrozen(0x1E, 0x29, 0x3B),
            Foreground = ColorGradeHelper.MutedBrush,
            Cursor = Cursors.Hand
        };
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return btn;
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
