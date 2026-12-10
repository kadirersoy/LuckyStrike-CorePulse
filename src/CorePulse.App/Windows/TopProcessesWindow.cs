using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CorePulse.App.UI;
using CorePulse.Core.Services;

namespace CorePulse.App.Windows;

/// <summary>
/// En çok CPU / RAM tüketen ilk 5 işlemi canlı gösteren yerel WPF modalı.
/// </summary>
public sealed class TopProcessesWindow : Window
{
    private readonly ProcessMonitorService _processMonitor;
    private string _activeTab;
    private TopProcessesSnapshot? _lastSnapshot;

    private readonly Button _cpuTabBtn;
    private readonly Button _ramTabBtn;
    private readonly TextBlock _subLabel;
    private readonly StackPanel _listPanel;
    private readonly DispatcherTimer _pollTimer;

    public TopProcessesWindow(ProcessMonitorService processMonitor, string initialTab = "cpu")
    {
        _processMonitor = processMonitor;
        _activeTab = initialTab == "ram" ? "ram" : "cpu";

        Title = Loc.T("En Çok Kaynak Kullanan İlk 5 İşlem", "Top 5 Resource-Consuming Processes");
        Width = 520;
        Height = 420;
        MinWidth = 420;
        MinHeight = 340;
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

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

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

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = "📋 " + Loc.T("En Çok Kaynak Kullanan İlk 5 İşlem", "Top 5 Resource-Consuming Processes"),
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White
        });
        _subLabel = new TextBlock
        {
            Text = Loc.T("Canlı yenilenir (2 sn)", "Live refresh (2s)"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Foreground = ColorGradeHelper.MutedBrush
        };
        titleStack.Children.Add(_subLabel);

        var closeBtn = new Button
        {
            Content = "✕",
            Style = Application.Current.FindResource("DangerCaptionButtonStyle") as Style
        };
        closeBtn.Click += (_, _) => Close();

        Grid.SetColumn(titleStack, 0);
        Grid.SetColumn(closeBtn, 1);
        headerGrid.Children.Add(titleStack);
        headerGrid.Children.Add(closeBtn);
        header.Child = headerGrid;

        var tabsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(16, 10, 16, 8)
        };
        _cpuTabBtn = new Button
        {
            Content = "🖥️ CPU (%)",
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 8, 0),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        _cpuTabBtn.Click += (_, _) => { _activeTab = "cpu"; UpdateTabs(); RenderList(); };

        _ramTabBtn = new Button
        {
            Content = "⚡ RAM (MB)",
            Padding = new Thickness(12, 5, 12, 5),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        _ramTabBtn.Click += (_, _) => { _activeTab = "ram"; UpdateTabs(); RenderList(); };

        tabsRow.Children.Add(_cpuTabBtn);
        tabsRow.Children.Add(_ramTabBtn);

        _listPanel = new StackPanel { Margin = new Thickness(16, 2, 16, 14) };

        Grid.SetRow(header, 0);
        Grid.SetRow(tabsRow, 1);
        Grid.SetRow(_listPanel, 2);
        grid.Children.Add(header);
        grid.Children.Add(tabsRow);
        grid.Children.Add(_listPanel);

        rootBorder.Child = grid;
        Content = rootBorder;

        UpdateTabs();
        _ = PollAsync();

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _pollTimer.Tick += (_, _) => _ = PollAsync();
        _pollTimer.Start();
        Closed += (_, _) => _pollTimer.Stop();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
    }

    private void UpdateTabs()
    {
        bool cpu = _activeTab == "cpu";
        _cpuTabBtn.Background = cpu ? CreateFrozen(0x08, 0x91, 0xB2) : CreateFrozen(0x1E, 0x29, 0x3B);
        _cpuTabBtn.Foreground = cpu ? Brushes.White : ColorGradeHelper.MutedBrush;
        _cpuTabBtn.FontWeight = cpu ? FontWeights.Bold : FontWeights.Normal;

        _ramTabBtn.Background = !cpu ? CreateFrozen(0x08, 0x91, 0xB2) : CreateFrozen(0x1E, 0x29, 0x3B);
        _ramTabBtn.Foreground = !cpu ? Brushes.White : ColorGradeHelper.MutedBrush;
        _ramTabBtn.FontWeight = !cpu ? FontWeights.Bold : FontWeights.Normal;
    }

    private async Task PollAsync()
    {
        var snap = await Task.Run(() => _processMonitor.GetTopProcesses(5)).ConfigureAwait(false);
        await Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            _lastSnapshot = snap;
            RenderList();
        });
    }

    private void RenderList()
    {
        if (_lastSnapshot == null) return;
        _subLabel.Text = Loc.T(
            $"Canlı yenilenir (2 sn) • {_lastSnapshot.TotalProcesses} süreç",
            $"Live refresh (2s) • {_lastSnapshot.TotalProcesses} processes");

        var items = _activeTab == "ram" ? _lastSnapshot.TopRam : _lastSnapshot.TopCpu;
        _listPanel.Children.Clear();

        if (items.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Süreç verileri toplanıyor...", "Collecting process metrics..."),
                Foreground = ColorGradeHelper.MutedBrush,
                Margin = new Thickness(0, 20, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            return;
        }

        double maxRam = Math.Max(1024, items[0].RamMb);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            string ramText = item.RamMb >= 1024 ? $"{item.RamMb / 1024.0:F2} GB" : $"{Math.Round(item.RamMb)} MB";
            string primary = _activeTab == "ram" ? ramText : $"%{item.CpuPercent:F1}";
            string secondary = _activeTab == "ram" ? $"CPU %{item.CpuPercent:F1}" : ramText;
            double barPct = _activeTab == "ram" ? Math.Clamp(item.RamMb / maxRam * 100.0, 4, 100) : Math.Clamp(item.CpuPercent, 2, 100);

            var card = new Border
            {
                Background = CreateFrozen(0x0E, 0x15, 0x25),
                BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 6)
            };

            var sp = new StackPanel();
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var rank = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(5),
                Background = CreateFrozen(0x1E, 0x29, 0x3B),
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock
                {
                    Text = (i + 1).ToString(),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = ColorGradeHelper.CyanBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            string displayName = item.InstanceCount > 1 ? $"{item.Name} ({item.InstanceCount}x)" : item.Name;
            var nameLbl = new TextBlock
            {
                Text = displayName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };

            var secLbl = new TextBlock
            {
                Text = secondary,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = ColorGradeHelper.MutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 10, 0)
            };

            var priLbl = new TextBlock
            {
                Text = primary,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = ColorGradeHelper.CyanBrush,
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid.SetColumn(rank, 0);
            Grid.SetColumn(nameLbl, 1);
            Grid.SetColumn(secLbl, 2);
            Grid.SetColumn(priLbl, 3);
            row.Children.Add(rank);
            row.Children.Add(nameLbl);
            row.Children.Add(secLbl);
            row.Children.Add(priLbl);

            var track = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = CreateFrozen(0x1E, 0x29, 0x3B),
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var fillGrid = new Grid
            {
                Margin = new Thickness(0, 6, 0, 0),
                Height = 4,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.5, barPct), GridUnitType.Star) });
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0, 100.0 - barPct), GridUnitType.Star) });
            var fillBar = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = ColorGradeHelper.EmeraldBrush
            };
            Grid.SetColumn(fillBar, 0);
            fillGrid.Children.Add(fillBar);

            var trackGrid = new Grid();
            trackGrid.Children.Add(track);
            trackGrid.Children.Add(fillGrid);

            sp.Children.Add(row);
            sp.Children.Add(trackGrid);
            card.Child = sp;
            _listPanel.Children.Add(card);
        }
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
