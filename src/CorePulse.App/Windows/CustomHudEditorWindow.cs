using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CorePulse.App.UI;
using CorePulse.Core.Models;

namespace CorePulse.App.Windows;

/// <summary>
/// Özel HUD oluşturma ve düzenleme WPF modalı.
/// </summary>
public sealed class CustomHudEditorWindow : Window
{
    private readonly TextBox _nameBox;
    private readonly ComboBox _iconCombo;
    private readonly ComboBox _styleCombo;
    private readonly Dictionary<string, CheckBox> _sensorChecks = new(StringComparer.OrdinalIgnoreCase);

    public CustomHudConfig? ResultHud { get; private set; }

    public CustomHudEditorWindow(CustomHudConfig? existing = null)
    {
        Title = Loc.T(existing == null ? "Yeni Özel HUD Oluştur" : "Özel HUD Düzenle", existing == null ? "Create Custom HUD" : "Edit Custom HUD");
        Width = 600;
        Height = 520;
        MinWidth = 460;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = CreateFrozen(0x0D, 0x13, 0x1F);
        WindowChromeHelper.ApplyDarkFramelessChrome(this);
        SourceInitialized += (_, _) => WindowChromeHelper.AttachMinMaxHook(this);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };

        var rootBorder = new Border
        {
            Background = CreateFrozen(0x0D, 0x13, 0x1F),
            BorderBrush = CreateFrozen(0x22, 0xD3, 0xEE),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14)
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Border
        {
            Padding = new Thickness(16, 12, 14, 10),
            BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                try { DragMove(); } catch { }
        };
        var hGrid = new Grid();
        hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hGrid.Children.Add(new TextBlock
        {
            Text = "🎛️ " + Title,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        });
        var closeBtn = new Button
        {
            Content = "✕",
            Style = Application.Current.FindResource("DangerCaptionButtonStyle") as Style
        };
        closeBtn.Click += (_, _) => Close();
        Grid.SetColumn(closeBtn, 1);
        hGrid.Children.Add(closeBtn);
        header.Child = hGrid;

        var body = new StackPanel { Margin = new Thickness(16, 10, 16, 10) };

        var nameRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _nameBox = new TextBox
        {
            Text = existing?.Name ?? Loc.T("Oyun HUD", "Game HUD"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        _iconCombo = new ComboBox { Width = 72, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var ic in new[] { "🎯", "🖥️", "🎮", "⚡", "🌀", "🌐", "💾", "📊" })
            _iconCombo.Items.Add(ic);
        _iconCombo.SelectedItem = existing?.Icon ?? "🎯";
        if (_iconCombo.SelectedIndex < 0) _iconCombo.SelectedIndex = 0;

        _styleCombo = new ComboBox { Width = 145 };
        _styleCombo.Items.Add(new ComboBoxItem { Content = Loc.T("Kadranlar (Dials)", "Circular Dials"), Tag = "dials" });
        _styleCombo.Items.Add(new ComboBoxItem { Content = Loc.T("Seviye Barları", "Progress Bars"), Tag = "bars" });
        _styleCombo.Items.Add(new ComboBoxItem { Content = Loc.T("Kompakt Liste", "Compact Values"), Tag = "compact" });
        string targetStyle = existing?.Style ?? "dials";
        _styleCombo.SelectedIndex = targetStyle == "bars" ? 1 : (targetStyle == "compact" ? 2 : 0);

        Grid.SetColumn(_nameBox, 0);
        Grid.SetColumn(_iconCombo, 1);
        Grid.SetColumn(_styleCombo, 2);
        nameRow.Children.Add(_nameBox);
        nameRow.Children.Add(_iconCombo);
        nameRow.Children.Add(_styleCombo);
        body.Children.Add(nameRow);

        body.Children.Add(new TextBlock
        {
            Text = Loc.T("Dahil Edilecek Sensörler:", "Included Sensors:"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateFrozen(0xCB, 0xD5, 0xE1),
            Margin = new Thickness(0, 0, 0, 6)
        });

        var sensorGrid = new WrapPanel { ItemWidth = 265 };
        var selectedSet = new HashSet<string>(existing?.SensorKeys ?? new List<string> { "cpu_temp", "cpu_usage", "gpu_temp", "gpu_usage" }, StringComparer.OrdinalIgnoreCase);

        foreach (var opt in SensorCatalog.HudSensors)
        {
            var chk = new CheckBox
            {
                Content = $"[{Loc.T(opt.CategoryTr, opt.CategoryEn)}] {Loc.T(opt.LabelTr, opt.LabelEn)}",
                IsChecked = selectedSet.Contains(opt.Key),
                Margin = new Thickness(0, 3, 8, 3)
            };
            _sensorChecks[opt.Key] = chk;
            sensorGrid.Children.Add(chk);
        }
        body.Children.Add(sensorGrid);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = body
        };

        // Footer
        var footer = new Border
        {
            Padding = new Thickness(16, 10, 16, 14),
            BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderThickness = new Thickness(0, 1, 0, 0)
        };
        var fStack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button
        {
            Content = Loc.T("Vazgeç", "Cancel"),
            Style = Application.Current.FindResource("DarkPillButtonStyle") as Style,
            Margin = new Thickness(0, 0, 8, 0)
        };
        cancelBtn.Click += (_, _) => Close();

        var saveBtn = new Button
        {
            Content = "💾 " + Loc.T("Kaydet", "Save"),
            Padding = new Thickness(14, 6, 14, 6),
            Background = CreateFrozen(0x08, 0x91, 0xB2),
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        saveBtn.Click += (_, _) =>
        {
            var keys = _sensorChecks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
            if (keys.Count == 0) keys.Add("cpu_temp");

            ResultHud = new CustomHudConfig
            {
                Id = existing?.Id ?? $"hud_{Guid.NewGuid().ToString("N")[..6]}",
                Name = string.IsNullOrWhiteSpace(_nameBox.Text) ? "Custom HUD" : _nameBox.Text.Trim(),
                Icon = _iconCombo.SelectedItem?.ToString() ?? "🎯",
                Style = (_styleCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "dials",
                Opacity = existing?.Opacity ?? 1.0,
                SensorKeys = keys
            };
            DialogResult = true;
            Close();
        };

        fStack.Children.Add(cancelBtn);
        fStack.Children.Add(saveBtn);
        footer.Child = fStack;

        Grid.SetRow(header, 0);
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        grid.Children.Add(header);
        grid.Children.Add(scroll);
        grid.Children.Add(footer);
        rootBorder.Child = grid;
        Content = rootBorder;
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
