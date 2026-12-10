using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CorePulse.App.UI;
using CorePulse.App.UI.Controls;
using CorePulse.Core.Models;
using CorePulse.Core.Services;

namespace CorePulse.App.Windows;

/// <summary>
/// 3 sekmeli yerel Ayarlar & Özelleştirme penceresi:
/// 1) Ayarlar & Telemetri (okuma hızı, tarihçe süresi, tepsi ikonu, CSV, log klasörü, JSON yedek)
/// 2) Oyun / Uygulama Otomatik HUD
/// 3) Kartlar & Kritik Eşik Alarmları
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly TelemetryCsvLogger _csvLogger;
    private readonly IReadOnlyList<HardwareCardControl> _cards;
    private readonly int _clickThroughCount;
    private readonly IReadOnlyList<MainWindow.AlertHistoryEntry> _alertHistory;
    private readonly Func<bool> _isBenchmarkRunning;

    private readonly Action<int> _onPollingChanged;
    private readonly Action<int> _onRetentionChanged;
    private readonly Action<string> _onTrayModeChanged;
    private readonly Action _onToggleCsv;
    private readonly Action _onToggleBenchmark;
    private readonly Action _onClearAlertHistory;
    private readonly Action _onCopySummary;
    private readonly Action _onResetPeaks;
    private readonly Action _onUnlockOverlays;
    private readonly Action _onExportProfile;
    private readonly Action _onImportProfile;
    private readonly Action<List<GameHudRule>> _onSaveGameRules;
    private readonly Action _onCardSettingsChanged;
    private readonly Action _onResetAllCards;

    private int _activeTab;
    private readonly Button[] _tabBtns = new Button[3];
    private readonly StackPanel _bodyPanel;
    private TextBox? _customRetBox;

    public SettingsWindow(
        AppSettings settings,
        TelemetryCsvLogger csvLogger,
        IReadOnlyList<HardwareCardControl> cards,
        int clickThroughCount,
        IReadOnlyList<MainWindow.AlertHistoryEntry> alertHistory,
        Func<bool> isBenchmarkRunning,
        Action<int> onPollingChanged,
        Action<int> onRetentionChanged,
        Action<string> onTrayModeChanged,
        Action onToggleCsv,
        Action onToggleBenchmark,
        Action onClearAlertHistory,
        Action onCopySummary,
        Action onResetPeaks,
        Action onUnlockOverlays,
        Action onExportProfile,
        Action onImportProfile,
        Action<List<GameHudRule>> onSaveGameRules,
        Action onCardSettingsChanged,
        Action onResetAllCards)
    {
        _settings = settings;
        _csvLogger = csvLogger;
        _cards = cards;
        _clickThroughCount = clickThroughCount;
        _alertHistory = alertHistory;
        _isBenchmarkRunning = isBenchmarkRunning;
        _onPollingChanged = onPollingChanged;
        _onRetentionChanged = onRetentionChanged;
        _onTrayModeChanged = onTrayModeChanged;
        _onToggleCsv = onToggleCsv;
        _onToggleBenchmark = onToggleBenchmark;
        _onClearAlertHistory = onClearAlertHistory;
        _onCopySummary = onCopySummary;
        _onResetPeaks = onResetPeaks;
        _onUnlockOverlays = onUnlockOverlays;
        _onExportProfile = onExportProfile;
        _onImportProfile = onImportProfile;
        _onSaveGameRules = onSaveGameRules;
        _onCardSettingsChanged = onCardSettingsChanged;
        _onResetAllCards = onResetAllCards;

        Title = Loc.T("CorePulse - Özelleştir & Ayarlar", "CorePulse - Customize & Settings");
        Width = 760;
        Height = 600;
        MinWidth = 540;
        MinHeight = 460;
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

        var rootGrid = new Grid();
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Header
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
            Text = "⚙️ " + Loc.T("CorePulse Ayarları & Modüler Yönetim", "CorePulse Settings & Modular Controls"),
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

        // Tab Strip
        var tabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(16, 10, 16, 6)
        };
        string[] labels =
        {
            Loc.T("🔧 Ayarlar & Telemetri", "🔧 Settings & Telemetry"),
            Loc.T("🎮 Oyun Otomatik HUD", "🎮 Game Auto-HUD"),
            Loc.T("🧩 Kartlar & Alarmlar", "🧩 Cards & Alerts")
        };
        for (int i = 0; i < 3; i++)
        {
            int idx = i;
            var btn = new Button
            {
                Content = labels[i],
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            btn.Click += (_, _) => { _activeTab = idx; RefreshTabButtons(); RenderActiveTab(); };
            _tabBtns[i] = btn;
            tabs.Children.Add(btn);
        }

        _bodyPanel = new StackPanel { Margin = new Thickness(16, 4, 16, 16) };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _bodyPanel
        };

        Grid.SetRow(header, 0);
        Grid.SetRow(tabs, 1);
        Grid.SetRow(scroll, 2);
        rootGrid.Children.Add(header);
        rootGrid.Children.Add(tabs);
        rootGrid.Children.Add(scroll);
        rootBorder.Child = rootGrid;
        Content = rootBorder;

        RefreshTabButtons();
        RenderActiveTab();
    }

    private void RefreshTabButtons()
    {
        for (int i = 0; i < 3; i++)
        {
            bool active = i == _activeTab;
            _tabBtns[i].Background = active ? CreateFrozen(0x08, 0x91, 0xB2) : CreateFrozen(0x1E, 0x29, 0x3B);
            _tabBtns[i].Foreground = active ? Brushes.White : ColorGradeHelper.MutedBrush;
            _tabBtns[i].FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
        }
    }

    private void RenderActiveTab()
    {
        _bodyPanel.Children.Clear();
        switch (_activeTab)
        {
            case 0:
                RenderGeneralTab();
                break;
            case 1:
                RenderGameHudTab();
                break;
            default:
                RenderCardsTab();
                break;
        }
    }

    private void RenderGeneralTab()
    {
        // 1. Polling interval
        var pollPanel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (ms, lbl) in new[] { (500, "500 ms"), (1000, Loc.T("1 sn", "1 sec")), (2000, Loc.T("2 sn", "2 sec")), (5000, Loc.T("5 sn", "5 sec")) })
        {
            int interval = ms;
            var btn = MakeBtn(lbl, _settings.PollingIntervalMs == ms, () =>
            {
                _settings.PollingIntervalMs = interval;
                _onPollingChanged(interval);
                RenderActiveTab();
            });
            btn.Margin = new Thickness(4, 0, 0, 0);
            pollPanel.Children.Add(btn);
        }
        AddSettingRow(
            Loc.T("⏱️ Sensör Okuma Hızı", "⏱️ Sensor Polling Rate"),
            Loc.T("Donanım sensörlerinin yenilenme sıklığı (config.json içinde saklanır).", "Controls hardware sensor refresh rate (stored in config.json)."),
            pollPanel);

        // 2. History retention (1 - 120 dk)
        var retPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (int m in new[] { 1, 5, 15, 30, 60 })
        {
            int mins = m;
            var btn = MakeBtn($"{mins} " + Loc.T("dk", "m"), _settings.HistoryRetentionMinutes == mins, () =>
            {
                _settings.HistoryRetentionMinutes = mins;
                _onRetentionChanged(mins);
                RenderActiveTab();
            });
            btn.Margin = new Thickness(0, 0, 4, 0);
            retPanel.Children.Add(btn);
        }
        _customRetBox = new TextBox
        {
            Width = 42,
            Text = _settings.HistoryRetentionMinutes.ToString(CultureInfo.InvariantCulture),
            TextAlignment = TextAlignment.Center,
            Padding = new Thickness(3, 2, 3, 2),
            FontFamily = new FontFamily("Consolas"),
            Margin = new Thickness(4, 0, 4, 0)
        };
        var applyRetBtn = MakeBtn(Loc.T("Özel", "Set"), false, () =>
        {
            if (int.TryParse(_customRetBox.Text.Trim(), out int mins))
            {
                int norm = ConfigService.NormalizeHistoryRetentionMinutes(mins);
                _settings.HistoryRetentionMinutes = norm;
                _onRetentionChanged(norm);
                RenderActiveTab();
            }
        });
        retPanel.Children.Add(_customRetBox);
        retPanel.Children.Add(applyRetBtn);
        AddSettingRow(
            Loc.T("🕒 Tarihsel Grafik Verisi (1–120 dk)", "🕒 History Retention Window (1–120 min)"),
            Loc.T("Belirtilen sürenin dışındaki eski veriler RAM'den otomatik temizlenir (varsayılan 5 dk).", "Older telemetry outside this window is automatically trimmed from RAM (default 5m)."),
            retPanel);

        // 3. System Tray Icon Mode
        var trayPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (mKey, lbl) in new[] { ("logo", "Logo"), ("cpu_temp", "CPU °C"), ("gpu_temp", "GPU °C"), ("cpu_usage", "CPU %"), ("ram_usage", "RAM %") })
        {
            string mode = mKey;
            var btn = MakeBtn(lbl, string.Equals(_settings.TrayIconMode, mode, StringComparison.OrdinalIgnoreCase), () =>
            {
                _settings.TrayIconMode = mode;
                _onTrayModeChanged(mode);
                RenderActiveTab();
            });
            btn.Margin = new Thickness(4, 2, 0, 2);
            trayPanel.Children.Add(btn);
        }
        AddSettingRow(
            Loc.T("🌡️ Sistem Tepsisi İkonu Modu", "🌡️ System Tray Icon Mode"),
            Loc.T("Görev çubuğu tepsisinde canlı renkli CPU/GPU °C veya CPU/RAM % gösterir.", "Show color-coded live CPU/GPU °C or CPU/RAM % directly on the taskbar tray."),
            trayPanel);

        // 4. Rolling Error Log Folder & Size
        double logMb = RollingFileLogger.Instance.GetCurrentLogSizeBytes() / (1024.0 * 1024.0);
        var openLogBtn = MakeBtn(Loc.T("📂 Log Klasörünü Aç", "📂 Open Log Folder"), false, () =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{RollingFileLogger.Instance.LogDirectory}\"") { UseShellExecute = true });
            }
            catch { }
        });
        AddSettingRow(
            Loc.T($"📝 Hata Logu ({logMb:F2} / 4.00 MB)", $"📝 Error Log ({logMb:F2} / 4.00 MB)"),
            RollingFileLogger.Instance.LogFilePath,
            openLogBtn);

        // 5. CSV Logger
        string csvText = _csvLogger.IsRecording
            ? Loc.T($"⏹️ Kaydı Durdur ({_csvLogger.SampleCount})", $"⏹️ Stop Recording ({_csvLogger.SampleCount})")
            : Loc.T("🔴 CSV Kaydını Başlat", "🔴 Start CSV Recording");
        var csvBtn = MakeBtn(csvText, _csvLogger.IsRecording, () =>
        {
            _onToggleCsv();
            RenderActiveTab();
        });
        AddSettingRow(
            Loc.T("📄 CSV Telemetri Kaydı (50 MB Oto-Bölme)", "📄 CSV Telemetry Logger (50 MB Rollover)"),
            Loc.T("Tamponlu disk yazımı ile zaman damgalı CPU/GPU/RAM/Ağ verisi kaydeder.", "Records buffered timestamped CPU/GPU/RAM/Net telemetry to CSV."),
            csvBtn);

        // 6. Benchmark / Test Session Recorder
        bool benchOn = _isBenchmarkRunning();
        var benchBtn = MakeBtn(
            benchOn ? Loc.T("⏹️ Oturumu Bitir & Raporla", "⏹️ Stop & Copy Report") : Loc.T("⏱️ Test Oturumu Başlat", "⏱️ Start Benchmark"),
            benchOn,
            () => { _onToggleBenchmark(); RenderActiveTab(); });
        AddSettingRow(
            Loc.T("⏱️ Benchmark / Test Oturumu", "⏱️ Benchmark Session Recorder"),
            Loc.T("Başlat–Durdur aralığındaki Min/Ort/Max CPU, GPU ve RAM metriklerini ölçüp Markdown raporunu panoya kopyalar.", "Tracks Min/Avg/Max CPU, GPU, and RAM telemetry until stopped and copies a Markdown report."),
            benchBtn);

        // 7. Session Summary & Peaks
        var peakPanel = new StackPanel { Orientation = Orientation.Horizontal };
        var copyBtn = MakeBtn(Loc.T("📋 Özeti Kopyala", "📋 Copy Summary"), false, () => _onCopySummary());
        copyBtn.Margin = new Thickness(0, 0, 6, 0);
        var rstBtn = MakeBtn(Loc.T("↺ Tepeleri Sıfırla", "↺ Reset Peaks"), false, () => _onResetPeaks());
        peakPanel.Children.Add(copyBtn);
        peakPanel.Children.Add(rstBtn);
        AddSettingRow(
            Loc.T("📊 Oturum Tepe Değerleri & Rapor", "📊 Session Peaks & Summary"),
            Loc.T("Markdown donanım özetini panoya kopyalar veya oturum tepe değerlerini sıfırlar.", "Copies a Markdown telemetry report or clears recorded session peaks."),
            peakPanel);

        // 8. Global Hotkeys Hint
        var hkText = new TextBlock
        {
            Text = "Ctrl+Alt+H • Ctrl+Alt+U • F5",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = ColorGradeHelper.CyanBrush
        };
        AddSettingRow(
            Loc.T("⌨️ Global Kısayollar", "⌨️ Global Hotkeys"),
            Loc.T("Ctrl+Alt+H: HUD Gizle/Göster • Ctrl+Alt+U: Tıklama Kilidini Aç • F5: Yenile", "Ctrl+Alt+H: Toggle HUDs • Ctrl+Alt+U: Unlock Overlays • F5: Refresh"),
            hkText);

        // 9. Click-through unlock (when active)
        if (_clickThroughCount > 0)
        {
            var unlockBtn = MakeBtn(Loc.T($"🔓 HUD Kilidini Aç ({_clickThroughCount})", $"🔓 Unlock HUDs ({_clickThroughCount})"), true, () =>
            {
                _onUnlockOverlays();
                Close();
            });
            AddSettingRow(
                Loc.T("👻 Tıklama Geçirgen Overlay Açık", "👻 Click-Through Overlays Active"),
                Loc.T("Tüm saydam oyun içi HUD pencerelerinin tıklama kilidini geri açar.", "Restores mouse interaction on all transparent game overlays."),
                unlockBtn);
        }

        // 8. JSON Profile Backup
        var profPanel = new StackPanel { Orientation = Orientation.Horizontal };
        var expBtn = MakeBtn(Loc.T("📤 Dışa Aktar", "📤 Export JSON"), false, () => _onExportProfile());
        expBtn.Margin = new Thickness(0, 0, 6, 0);
        var impBtn = MakeBtn(Loc.T("📥 İçe Aktar", "📥 Import JSON"), false, () => { _onImportProfile(); Close(); });
        profPanel.Children.Add(expBtn);
        profPanel.Children.Add(impBtn);
        AddSettingRow(
            Loc.T("💾 Profil Dışa / İçe Aktar", "💾 Profile Export / Import"),
            Loc.T("Kart düzeni, uyarılar, oyun kuralları ve özel HUD ayarlarını yedekleyin.", "Backup or restore card layout, alerts, game rules and custom HUDs."),
            profPanel);
    }

    private void RenderGameHudTab()
    {
        var intro = new TextBlock
        {
            Text = Loc.T(
                "Belirlediğiniz .exe oyunu/uygulaması çalıştığında seçili özel HUD penceresi otomatik açılır, en üste sabitlenir ve okuma hızı yükselir; kapandığında geri alınır.",
                "When a matched .exe starts, the chosen HUD auto-launches pinned on top with boosted polling, then closes cleanly when the process exits."),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            Foreground = ColorGradeHelper.MutedBrush,
            Margin = new Thickness(0, 0, 0, 10)
        };
        _bodyPanel.Children.Add(intro);

        if (_settings.GameHudRules.Count == 0)
        {
            _bodyPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Henüz kural eklenmedi.", "No rules configured yet."),
                FontStyle = FontStyles.Italic,
                Foreground = ColorGradeHelper.MutedBrush,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }
        else
        {
            for (int i = 0; i < _settings.GameHudRules.Count; i++)
            {
                int idx = i;
                var r = _settings.GameHudRules[i];
                var hud = _settings.CustomHuds.FirstOrDefault(h => h.Id == r.DashboardId);
                string hudName = hud != null ? $"{hud.Icon} {hud.Name}" : r.DashboardId;

                var row = new Border
                {
                    Background = CreateFrozen(0x0E, 0x15, 0x25),
                    BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var txt = new TextBlock
                {
                    Text = $"{r.ProcessName}  →  {hudName}  ({r.BoostPollingMs} ms)",
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    Foreground = ColorGradeHelper.CyanBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var delBtn = MakeBtn("✕", false, () =>
                {
                    _settings.GameHudRules.RemoveAt(idx);
                    _onSaveGameRules(_settings.GameHudRules);
                    RenderActiveTab();
                });
                Grid.SetColumn(delBtn, 1);
                g.Children.Add(txt);
                g.Children.Add(delBtn);
                row.Child = g;
                _bodyPanel.Children.Add(row);
            }
        }

        // Inline Add Form
        var formBox = new Border
        {
            Background = CreateFrozen(0x11, 0x16, 0x22),
            BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 6, 0, 0)
        };
        var fGrid = new Grid();
        fGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        fGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        fGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.8, GridUnitType.Star) });
        fGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var procBox = new TextBox { Text = "cs2.exe", Margin = new Thickness(0, 0, 6, 0), ToolTip = Loc.T("Örn: cs2.exe, valorant.exe", "e.g. cs2.exe") };
        var hudCombo = new ComboBox { Margin = new Thickness(0, 0, 6, 0) };
        foreach (var h in _settings.CustomHuds)
            hudCombo.Items.Add(new ComboBoxItem { Content = $"{h.Icon} {h.Name}", Tag = h.Id });
        if (hudCombo.Items.Count > 0) hudCombo.SelectedIndex = 0;

        var rateCombo = new ComboBox { Margin = new Thickness(0, 0, 6, 0) };
        rateCombo.Items.Add(new ComboBoxItem { Content = "500 ms", Tag = 500 });
        rateCombo.Items.Add(new ComboBoxItem { Content = "1000 ms", Tag = 1000 });
        rateCombo.SelectedIndex = 0;

        var addBtn = MakeBtn("+ " + Loc.T("Kural Ekle", "Add Rule"), true, () =>
        {
            string proc = procBox.Text.Trim();
            string dashId = (hudCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            int boostMs = (rateCombo.SelectedItem as ComboBoxItem)?.Tag is int m ? m : 500;
            if (string.IsNullOrWhiteSpace(proc) || string.IsNullOrWhiteSpace(dashId)) return;
            _settings.GameHudRules.Add(new GameHudRule { ProcessName = proc, DashboardId = dashId, BoostPollingMs = boostMs, Enabled = true });
            _onSaveGameRules(_settings.GameHudRules);
            RenderActiveTab();
        });

        Grid.SetColumn(procBox, 0);
        Grid.SetColumn(hudCombo, 1);
        Grid.SetColumn(rateCombo, 2);
        Grid.SetColumn(addBtn, 3);
        fGrid.Children.Add(procBox);
        fGrid.Children.Add(hudCombo);
        fGrid.Children.Add(rateCombo);
        fGrid.Children.Add(addBtn);
        formBox.Child = fGrid;
        _bodyPanel.Children.Add(formBox);
    }

    private void RenderCardsTab()
    {
        foreach (var card in _cards)
        {
            var c = card;
            if (!_settings.CardSettings.TryGetValue(c.CardId, out var cfg))
            {
                cfg = new CardLayoutSetting { CardId = c.CardId };
                _settings.CardSettings[c.CardId] = cfg;
            }

            var box = new Border
            {
                Background = CreateFrozen(0x0E, 0x15, 0x25),
                BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var visCheck = new CheckBox
            {
                Content = c.CardId.ToUpperInvariant(),
                IsChecked = !cfg.IsHidden,
                FontFamily = new FontFamily("Consolas"),
                FontWeight = FontWeights.Bold,
                Foreground = ColorGradeHelper.CyanBrush
            };
            visCheck.Checked += (_, _) => { cfg.IsHidden = false; c.Visibility = Visibility.Visible; _onCardSettingsChanged(); };
            visCheck.Unchecked += (_, _) => { cfg.IsHidden = true; c.Visibility = Visibility.Collapsed; _onCardSettingsChanged(); };

            var threshStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            threshStack.Children.Add(new TextBlock
            {
                Text = Loc.T("Eşik:", "Alert >= "),
                Foreground = ColorGradeHelper.MutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            var threshBox = new TextBox
            {
                Width = 48,
                Text = ((int)cfg.CriticalThreshold).ToString(CultureInfo.InvariantCulture),
                TextAlignment = TextAlignment.Center,
                Padding = new Thickness(3, 2, 3, 2),
                FontFamily = new FontFamily("Consolas")
            };
            threshBox.LostFocus += (_, _) =>
            {
                if (float.TryParse(threshBox.Text.Trim(), out float val))
                {
                    cfg.CriticalThreshold = Math.Clamp(val, 10, 200);
                    c.CriticalThreshold = cfg.CriticalThreshold;
                    _onCardSettingsChanged();
                }
            };
            threshStack.Children.Add(threshBox);

            var soundCheck = new CheckBox
            {
                Content = Loc.T("🔔 Sesli Alarm", "🔔 Sound Alert"),
                IsChecked = cfg.AudioAlertEnabled
            };
            soundCheck.Checked += (_, _) => { cfg.AudioAlertEnabled = true; c.AudioAlertEnabled = true; _onCardSettingsChanged(); };
            soundCheck.Unchecked += (_, _) => { cfg.AudioAlertEnabled = false; c.AudioAlertEnabled = false; _onCardSettingsChanged(); };

            Grid.SetColumn(visCheck, 0);
            Grid.SetColumn(threshStack, 1);
            Grid.SetColumn(soundCheck, 2);
            grid.Children.Add(visCheck);
            grid.Children.Add(threshStack);
            grid.Children.Add(soundCheck);
            box.Child = grid;
            _bodyPanel.Children.Add(box);
        }

        var resetBtn = MakeBtn("↺ " + Loc.T("Tüm Kart Düzenini Varsayılana Sıfırla", "Reset All Card Layout & Alerts"), false, () =>
        {
            _onResetAllCards();
            RenderActiveTab();
        });
        resetBtn.HorizontalAlignment = HorizontalAlignment.Right;
        resetBtn.Margin = new Thickness(0, 8, 0, 14);
        _bodyPanel.Children.Add(resetBtn);

        // Oturum Uyarı Geçmişi (Son 20)
        var histHeader = new Grid { Margin = new Thickness(0, 4, 0, 6) };
        histHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        histHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        histHeader.Children.Add(new TextBlock
        {
            Text = Loc.T($"🔥 Oturum Uyarı Geçmişi (Son 20 • {_alertHistory.Count})", $"🔥 Session Alert History (Last 20 • {_alertHistory.Count})"),
            FontSize = 12.5,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (_alertHistory.Count > 0)
        {
            var clearHistBtn = MakeBtn(Loc.T("Temizle", "Clear"), false, () =>
            {
                _onClearAlertHistory();
                RenderActiveTab();
            });
            Grid.SetColumn(clearHistBtn, 1);
            histHeader.Children.Add(clearHistBtn);
        }
        _bodyPanel.Children.Add(histHeader);

        if (_alertHistory.Count == 0)
        {
            _bodyPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Bu oturumda eşik aşımı kaydedilmedi.", "No threshold breaches recorded in this session."),
                FontStyle = FontStyles.Italic,
                Foreground = ColorGradeHelper.MutedBrush,
                Margin = new Thickness(0, 2, 0, 6)
            });
        }
        else
        {
            foreach (var entry in _alertHistory)
            {
                var hBox = new Border
                {
                    Background = CreateFrozen(0x18, 0x0F, 0x16),
                    BorderBrush = CreateFrozen(0x4C, 0x1D, 0x24),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 5, 10, 5),
                    Margin = new Thickness(0, 0, 0, 4),
                    Child = new TextBlock
                    {
                        Text = $"{entry.Timestamp:HH:mm:ss}  •  {entry.CardId.ToUpperInvariant()}  •  {entry.Value:F1} >= {entry.Threshold:F0}",
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 11.5,
                        Foreground = ColorGradeHelper.RoseBrush
                    }
                };
                _bodyPanel.Children.Add(hBox);
            }
        }
    }

    private void AddSettingRow(string title, string desc, UIElement rightControl)
    {
        var card = new Border
        {
            Background = CreateFrozen(0x0E, 0x15, 0x25),
            BorderBrush = CreateFrozen(0x1E, 0x29, 0x3B),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(13, 10, 13, 10),
            Margin = new Thickness(0, 0, 0, 8)
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
        left.Children.Add(new TextBlock
        {
            Text = desc,
            FontSize = 11,
            Foreground = ColorGradeHelper.MutedBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });

        Grid.SetColumn(left, 0);
        Grid.SetColumn(rightControl, 1);
        if (rightControl is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(left);
        g.Children.Add(rightControl);
        card.Child = g;
        _bodyPanel.Children.Add(card);
    }

    private static Button MakeBtn(string text, bool active, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            Padding = new Thickness(10, 5, 10, 5),
            FontSize = 11.5,
            FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
            Background = active ? CreateFrozen(0x08, 0x91, 0xB2) : CreateFrozen(0x1E, 0x29, 0x3B),
            Foreground = active ? Brushes.White : CreateFrozen(0xE2, 0xE8, 0xF0),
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
