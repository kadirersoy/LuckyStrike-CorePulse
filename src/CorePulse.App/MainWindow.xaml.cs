using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CorePulse.App.UI;
using CorePulse.App.UI.Controls;
using CorePulse.App.Windows;
using CorePulse.Core.Models;
using CorePulse.Core.Services;
using Microsoft.Win32;

namespace CorePulse.App;

public partial class MainWindow : Window
{
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr changeInfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;
    private const int WM_GETMINMAXINFO = 0x0024;
    private const int WM_HOTKEY = 0x0312;
    private const int WM_QUERYENDSESSION = 0x0011;
    private const int WM_ENDSESSION = 0x0016;
    private const uint MSGFLT_ALLOW = 1;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint VK_H = 0x48;
    private const uint VK_U = 0x55;
    private const int HOTKEY_TOGGLE_HUD = 9001;
    private const int HOTKEY_UNLOCK_HUD = 9002;

    private const double BaseMinWidthDip = 360.0;
    private const double BaseMinHeightDip = 440.0;
    private const double FloorMinWidthDip = 220.0;
    private const double FloorMinHeightDip = 280.0;

    private readonly LiveHardwareMonitor _liveMonitor;
    private readonly ConfigService _configService = new();
    private readonly AutoStandbyCleanerService _autoStandbyCleaner = new();
    private readonly TelemetryCsvLogger _csvLogger = new();
    private readonly ProcessMonitorService _processMonitor = new();
    private readonly System.Timers.Timer _gameWatcherTimer;
    private readonly object _gameWatcherLock = new();
    private readonly HashSet<string> _activeGameDashboards = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PopoutHudWindow> _openPopouts = new();
    private readonly DispatcherTimer _toastTimer;
    private readonly List<AlertHistoryEntry> _alertHistory = new();
    private readonly object _benchmarkLock = new();
    private readonly BenchmarkSessionState _benchmarkSession = new();

    private AppSettings _appSettings;
    private Dictionary<string, CardLayoutSetting>? _editSnapshot;
    private NativeTrayIcon? _trayIcon;
    private UpdateCheckResult? _lastUpdateResult;
    private IReadOnlyDictionary<string, SensorWebValue>? _lastTelemetrySnapshot;
    private IntPtr _hotkeysRegisteredHwnd;
    private int? _preGamePollingMs;
    private volatile int _openPopoutCount;
    private volatile bool _benchmarkRunning;
    private bool _isMonitorSubscribed;
    private bool _isExplicitExit;
    private bool _isEditMode;
    private bool _isCustomView;
    private bool _pawnBannerDismissed;

    public MainWindow()
    {
        InitializeComponent();

        _appSettings = _configService.LoadSettings();
        Loc.CurrentLang = _appSettings.Language;

        if (_appSettings.MainWindowPlacement is { } wp)
        {
            WindowChromeHelper.RestoreWindowPlacementSafely(this, wp.Left, wp.Top, wp.Width, wp.Height, wp.IsMaximized);
        }

        _liveMonitor = new LiveHardwareMonitor();
        _liveMonitor.LogAction = msg => RollingFileLogger.Warn(msg);
        _liveMonitor.SetPollingInterval(_appSettings.PollingIntervalMs);
        _liveMonitor.SetHistoryRetentionMinutes(_appSettings.HistoryRetentionMinutes);

        _autoStandbyCleaner.StandbyAutoPurged += OnAutoStandbyPurged;
        _autoStandbyCleaner.Configure(_appSettings.AutoStandbyCleanEnabled, _appSettings.AutoStandbyFreeThresholdPercent);
        WindowsStartupService.SyncWithSetting(_appSettings.StartWithWindows);

        _gameWatcherTimer = new System.Timers.Timer(3000) { AutoReset = true };
        _gameWatcherTimer.Elapsed += (_, _) => EvaluateGameHudRules();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBanner.Visibility = Visibility.Collapsed;
        };

        BuildStandardDashboardCards();
        RenderCustomHudsManagerList();
        ApplyLocalizationToChrome();
        ApplyZoom(_appSettings.UiZoomFactor, saveToConfig: false);
        SyncGameWatcherTimer();

        SourceInitialized += (_, _) =>
        {
            var helper = new WindowInteropHelper(this);
            EnsureTrayAndHook(helper.Handle);
            SyncMinWindowSizeToZoom();
        };

        Loaded += (_, _) =>
        {
            UpdateMonitorRunningState();
            SyncFooterMeta();
        };
        Closing += MainWindow_Closing;
        StateChanged += MainWindow_StateChanged;
        IsVisibleChanged += (_, _) => UpdateMonitorRunningState();

        // Çerçeve içi Ctrl/Alt + Scroll zoom ve Ctrl+0 sıfırlama
        PreviewMouseWheel += MainWindow_PreviewMouseWheel;
        PreviewKeyDown += MainWindow_PreviewKeyDown;

        _ = CheckForUpdatesOnStartupAsync();
    }

    public void InitializeInTrayOnly()
    {
        var helper = new WindowInteropHelper(this);
        EnsureTrayAndHook(helper.Handle);
        UpdateMonitorRunningState();
    }

    private void EnsureTrayAndHook(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;

        var source = HwndSource.FromHwnd(hwnd);
        source?.RemoveHook(WndProc);
        source?.AddHook(WndProc);

        if (NativeTrayIcon.WM_TASKBARCREATED != 0)
            ChangeWindowMessageFilterEx(hwnd, NativeTrayIcon.WM_TASKBARCREATED, MSGFLT_ALLOW, IntPtr.Zero);

        if (_trayIcon == null)
        {
            string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            _trayIcon = new NativeTrayIcon(hwnd, icoPath, GetTrayTooltipText());
            _trayIcon.LeftClicked += () => ShowAndRestoreWindow();
            _trayIcon.RightClicked += () => ShowTrayContextMenu();
        }

        if (_hotkeysRegisteredHwnd != hwnd)
        {
            if (_hotkeysRegisteredHwnd != IntPtr.Zero)
            {
                UnregisterHotKey(_hotkeysRegisteredHwnd, HOTKEY_TOGGLE_HUD);
                UnregisterHotKey(_hotkeysRegisteredHwnd, HOTKEY_UNLOCK_HUD);
            }
            RegisterHotKey(hwnd, HOTKEY_TOGGLE_HUD, MOD_CONTROL | MOD_ALT, VK_H);
            RegisterHotKey(hwnd, HOTKEY_UNLOCK_HUD, MOD_CONTROL | MOD_ALT, VK_U);
            _hotkeysRegisteredHwnd = hwnd;
        }
    }

    private string GetTrayTooltipText() => _appSettings.AutoStandbyCleanEnabled
        ? T($"CorePulse - Oto Standby: Açık (<%{_appSettings.AutoStandbyFreeThresholdPercent})", $"CorePulse - Auto Standby: On (<{_appSettings.AutoStandbyFreeThresholdPercent}%)")
        : T("CorePulse - Canlı Donanım İzleyici", "CorePulse - Live Hardware Monitor");

    private void UpdateMonitorRunningState()
    {
        if (_isExplicitExit) return;

        if (!_isMonitorSubscribed)
        {
            _isMonitorSubscribed = true;
            _liveMonitor.TelemetryUpdated += OnTelemetryUpdated;
        }

        bool shouldRun = IsVisible ||
                         _openPopoutCount > 0 ||
                         _benchmarkRunning ||
                         _appSettings.BackgroundTelemetryEnabled ||
                         !string.Equals(_appSettings.TrayIconMode, "logo", StringComparison.OrdinalIgnoreCase);

        if (shouldRun)
        {
            _liveMonitor.Start();
            _liveMonitor.CollectAndBroadcast();
        }
        else
        {
            _liveMonitor.Stop();
        }
    }

    private void OnTelemetryUpdated(Dictionary<string, SensorWebValue> telemetry)
    {
        _lastTelemetrySnapshot = telemetry;
        try
        {
            if (_csvLogger.IsRecording)
            {
                _csvLogger.WriteSample(telemetry);
                if (_csvLogger.SampleCount % 10 == 1)
                    Dispatcher.BeginInvoke(SyncFooterMeta);
            }

            if (_benchmarkRunning)
            {
                RecordBenchmarkSample(telemetry);
            }

            string trayMode = _appSettings.TrayIconMode ?? "logo";
            if (!string.Equals(trayMode, "logo", StringComparison.OrdinalIgnoreCase) && _trayIcon != null)
            {
                string modeNorm = ConfigService.NormalizeTrayIconMode(trayMode);
                bool isPct = modeNorm is "cpu_usage" or "ram_usage";
                string key = modeNorm;
                string label = modeNorm switch
                {
                    "gpu_temp" => "GPU",
                    "cpu_usage" => "CPU",
                    "ram_usage" => "RAM",
                    _ => "CPU"
                };
                string unit = isPct ? "%" : "°C";
                int? numInt = null;
                if (telemetry.TryGetValue(key, out var tv) &&
                    double.TryParse(tv.Value?.Replace("%", "").Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedNum))
                {
                    numInt = (int)Math.Round(parsedNum);
                }
                Dispatcher.BeginInvoke(() =>
                {
                    _trayIcon?.UpdateDynamicNumberIcon(numInt, isPct);
                    _trayIcon?.UpdateTooltip(numInt.HasValue ? $"CorePulse • {label}: {numInt}{unit}" : $"CorePulse • {label}: —");
                });
            }

            // Gizliyken ve açık HUD yoksa UI çizim/dispatch yükünü tamamen atla!
            if (!IsVisible && _openPopoutCount == 0)
                return;

            Dispatcher.BeginInvoke(() =>
            {
                if (_isExplicitExit) return;
                if (IsVisible) UpdateDashboardCards(telemetry);
                foreach (var hud in _openPopouts) hud.UpdateTelemetry(telemetry);
            });
        }
        catch (Exception ex)
        {
            RollingFileLogger.Error("OnTelemetryUpdated hatası", ex);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            WindowChromeHelper.HandleWmGetMinMaxInfo(hwnd, lParam, this);
            handled = true;
            return IntPtr.Zero;
        }
        if (_trayIcon != null && msg == NativeTrayIcon.WM_TRAYICON)
        {
            _trayIcon.HandleMessage(msg, lParam);
            handled = true;
        }
        else if (_trayIcon != null && NativeTrayIcon.WM_TASKBARCREATED != 0 && msg == (int)NativeTrayIcon.WM_TASKBARCREATED)
        {
            _trayIcon.Recreate();
        }
        else if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HOTKEY_TOGGLE_HUD)
            {
                TogglePopoutHudsVisibility();
                handled = true;
            }
            else if (id == HOTKEY_UNLOCK_HUD)
            {
                UnlockAllClickThroughPopouts();
                handled = true;
            }
        }
        else if (msg == WM_QUERYENDSESSION)
        {
            handled = true;
            return new IntPtr(1);
        }
        else if (msg == WM_ENDSESSION && wParam != IntPtr.Zero)
        {
            handled = true;
            RealExitApplication();
        }
        return IntPtr.Zero;
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        bool max = WindowState == WindowState.Maximized;
        RootBorder.BorderThickness = new Thickness(max ? 0 : 1);
        RootGrid.Margin = new Thickness(max ? 0 : 4);
    }

    private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == ModifierKeys.Alt)
        {
            e.Handled = true;
            double delta = e.Delta > 0 ? 0.08 : -0.08;
            ApplyZoom(_appSettings.UiZoomFactor + delta, saveToConfig: true);
        }
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.D0 || e.Key == Key.NumPad0))
        {
            e.Handled = true;
            ApplyZoom(1.0, saveToConfig: true);
        }
        else if (e.Key == Key.F5)
        {
            e.Handled = true;
            _ = Task.Run(() => _liveMonitor.CollectAndBroadcast());
            ShowToast(T("Sensörler yenilendi ✓", "Sensors refreshed ✓"));
        }
    }

    private void ApplyZoom(double zoom, bool saveToConfig)
    {
        double clamped = ConfigService.NormalizeUiZoomFactor(zoom);
        _appSettings.UiZoomFactor = clamped;
        ViewportZoomTransform.ScaleX = clamped;
        ViewportZoomTransform.ScaleY = clamped;
        SyncMinWindowSizeToZoom();

        if (Math.Abs(clamped - 1.0) >= 0.01)
        {
            FooterZoomBadge.Visibility = Visibility.Visible;
            FooterZoomBadge.Content = $"{Math.Round(clamped * 100)}%";
        }
        else
        {
            FooterZoomBadge.Visibility = Visibility.Collapsed;
        }

        if (saveToConfig)
        {
            _configService.SaveSettings(_appSettings);
        }
    }

    private void SyncMinWindowSizeToZoom()
    {
        double z = Math.Clamp(_appSettings.UiZoomFactor, 0.55, 1.50);
        double reqW = Math.Ceiling(BaseMinWidthDip * z);
        double reqH = Math.Ceiling(BaseMinHeightDip * z);
        WindowChromeHelper.ClampToCurrentMonitorWorkArea(this, reqW, reqH, FloorMinWidthDip, FloorMinHeightDip);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        SyncMinWindowSizeToZoom();
    }

    // ==================== HEADER & FOOTER ACTIONS ====================
    private void AppHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        else if (e.LeftButton == MouseButtonState.Pressed && WindowState != WindowState.Maximized)
        {
            var helper = new WindowInteropHelper(this);
            ReleaseCapture();
            SendMessage(helper.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnMaximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void BtnClose_Click(object sender, RoutedEventArgs e) => Hide();

    private void BtnGlobalLock_Click(object sender, RoutedEventArgs e)
    {
        if (_isEditMode)
        {
            CommitEditMode(save: true);
        }
        else
        {
            _editSnapshot = _appSettings.CardSettings.ToDictionary(
                kv => kv.Key,
                kv => new CardLayoutSetting
                {
                    CardId = kv.Value.CardId,
                    IsHidden = kv.Value.IsHidden,
                    SpanMode = kv.Value.SpanMode,
                    SortOrder = kv.Value.SortOrder,
                    CriticalThreshold = kv.Value.CriticalThreshold,
                    AudioAlertEnabled = kv.Value.AudioAlertEnabled
                },
                StringComparer.OrdinalIgnoreCase);

            _isEditMode = true;
            SyncEditModeUi();
        }
    }

    private void BtnSaveLayout_Click(object sender, RoutedEventArgs e) => CommitEditMode(save: true);

    private void BtnCancelLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_editSnapshot != null)
        {
            _appSettings.CardSettings = _editSnapshot;
            ApplyCardSettingsAndOrder();
        }
        CommitEditMode(save: false);
        ShowToast(T("Düzen değişiklikleri iptal edildi", "Layout changes cancelled"));
    }

    private void CommitEditMode(bool save)
    {
        _isEditMode = false;
        _editSnapshot = null;
        if (save)
        {
            _configService.SaveSettings(_appSettings);
            ShowToast(T("Kart düzeni kaydedildi ✓", "Card layout saved ✓"));
        }
        SyncEditModeUi();
    }

    private void SyncEditModeUi()
    {
        UnlockActionsPanel.Visibility = _isEditMode ? Visibility.Visible : Visibility.Collapsed;
        BtnGlobalLock.Content = _isEditMode ? T("🔓 Düzenleniyor", "🔓 Editing") : T("🔒 Kilitli", "🔒 Locked");
        foreach (var card in _allStandardCards)
            card.SetEditMode(_isEditMode);
    }

    private void BtnViewToggle_Click(object sender, RoutedEventArgs e)
    {
        _isCustomView = !_isCustomView;
        StandardCardsGrid.Visibility = _isCustomView ? Visibility.Collapsed : Visibility.Visible;
        CustomHudManagerPanel.Visibility = _isCustomView ? Visibility.Visible : Visibility.Collapsed;
        BtnViewToggle.Content = _isCustomView ? T("🎛️ Özel HUD", "🎛️ Custom HUD") : T("📊 Standart", "📊 Standard");
        if (_isCustomView) RenderCustomHudsManagerList();
    }

    private void BtnCustomizeApp_Click(object sender, RoutedEventArgs e)
    {
        int ctCount = _openPopouts.Count(p => p.IsClickThrough);
        var win = new SettingsWindow(
            _appSettings,
            _csvLogger,
            _allStandardCards,
            ctCount,
            _alertHistory,
            () => _benchmarkRunning,
            SavePollingIntervalSetting,
            SaveHistoryRetentionSetting,
            SaveTrayIconModeSetting,
            ToggleCsvLogging,
            ToggleBenchmarkSession,
            ClearAlertHistory,
            CopySessionSummaryToClipboard,
            ResetSessionPeaks,
            UnlockAllClickThroughPopouts,
            ExportProfileToFile,
            ImportProfileFromFile,
            SaveGameHudRules,
            () => { _configService.SaveSettings(_appSettings); StandardCardsGrid.InvalidateMeasure(); },
            ResetAllCardsToDefaults)
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void BtnLangToggle_Click(object sender, RoutedEventArgs e)
    {
        string next = Loc.IsEn ? "tr" : "en";
        Loc.CurrentLang = next;
        _appSettings.Language = next;
        _configService.SaveSettings(_appSettings);

        ApplyLocalizationToChrome();
        ApplyLocalizedCardLabels();
        RenderCustomHudsManagerList();
        SyncFooterMeta();
        if (_lastTelemetrySnapshot != null) UpdateDashboardCards(_lastTelemetrySnapshot);
        _trayIcon?.UpdateTooltip(GetTrayTooltipText());
    }

    private void ApplyLocalizationToChrome()
    {
        BtnLangToggle.Content = $"🌐 {Loc.CurrentLang.ToUpperInvariant()}";
        BtnGlobalLock.Content = _isEditMode ? T("🔓 Düzenleniyor", "🔓 Editing") : T("🔒 Kilitli", "🔒 Locked");
        BtnSaveLayout.Content = T("💾 Kaydet", "💾 Save");
        BtnCancelLayout.Content = T("✕ Vazgeç", "✕ Cancel");
        BtnViewToggle.Content = _isCustomView ? T("🎛️ Özel HUD", "🎛️ Custom HUD") : T("📊 Standart", "📊 Standard");
        BtnCustomizeApp.Content = T("⚙️ Özelleştir", "⚙️ Customize");
        PawnBannerTitle.Text = T("Gelişmiş Donanım Sensörleri Devre Dışı: ", "Advanced Hardware Sensors Disabled: ");
        PawnBannerDesc.Text = T("CPU sıcaklığı, fan devirleri, anakart sıcaklıkları ve voltaj sensörleri için imzalı PawnIO sürücüsü gereklidir.", "Signed PawnIO driver is required for CPU temps, fan RPMs, motherboard sensors, and voltages.");
        BtnInstallPawnIo.Content = T("Sürücüyü Kur", "Install Driver");
        BtnCreateCustomHud.Content = T("➕ Yeni Özel HUD Oluştur", "➕ New Custom HUD");
        CustomHudViewTitle.Text = T("🎛️ Özel Pop-Out HUD Yönetimi", "🎛️ Custom Pop-Out HUD Manager");
        CustomHudViewSub.Text = T("İstediğiniz metriklerle yüzen saydam HUD pencereleri oluşturup ekrana sabitleyin.", "Create floating translucent HUD overlays with your preferred hardware metrics.");
    }

    private void BtnCsvRecIndicator_Click(object sender, RoutedEventArgs e) => ToggleCsvLogging();
    private void BtnUnlockOverlay_Click(object sender, RoutedEventArgs e) => UnlockAllClickThroughPopouts();
    private void FooterZoomBadge_Click(object sender, RoutedEventArgs e) => ApplyZoom(1.0, saveToConfig: true);
    private void FooterVersion_Click(object sender, RoutedEventArgs e) => ShowUpdateDialog();
    private async void BtnInstallPawnIo_Click(object sender, RoutedEventArgs e) => await InstallPawnIoDriverAsync();
    private void BtnDismissPawnIo_Click(object sender, RoutedEventArgs e) { _pawnBannerDismissed = true; PawnIoBanner.Visibility = Visibility.Collapsed; }

    private void BtnCreateCustomHud_Click(object sender, RoutedEventArgs e)
    {
        var ed = new CustomHudEditorWindow { Owner = this };
        if (ed.ShowDialog() == true && ed.ResultHud != null)
        {
            _appSettings.CustomHuds.Add(ed.ResultHud);
            _configService.SaveSettings(_appSettings);
            RenderCustomHudsManagerList();
            ShowToast(T("Özel HUD kaydedildi ✓", "Custom HUD saved ✓"));
        }
    }

    // ==================== CUSTOM HUD MANAGER & POPOUT ====================
    private void RenderCustomHudsManagerList()
    {
        CustomHudsWrapPanel.Children.Clear();
        foreach (var hud in _appSettings.CustomHuds)
        {
            var item = hud;
            var card = new Border
            {
                Width = 310,
                Background = new SolidColorBrush(Color.FromRgb(17, 22, 34)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 12, 12)
            };

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = $"{item.Icon} {item.Name}",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });
            stack.Children.Add(new TextBlock
            {
                Text = $"{item.SensorKeys.Count} " + T("metrik • ", "metrics • ") + item.Style.ToUpperInvariant(),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = ColorGradeHelper.MutedBrush,
                Margin = new Thickness(0, 3, 0, 10)
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var openBtn = new Button
            {
                Content = T("↗️ HUD Aç", "↗️ Open HUD"),
                Style = Application.Current.FindResource("DarkPillButtonStyle") as Style,
                Background = new SolidColorBrush(Color.FromRgb(8, 145, 178)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 6, 0)
            };
            openBtn.Click += (_, _) => OpenPopoutHud(item.Id, autoPin: false);

            var editBtn = new Button
            {
                Content = "✏️",
                Style = Application.Current.FindResource("DarkPillButtonStyle") as Style,
                Margin = new Thickness(0, 0, 6, 0)
            };
            editBtn.Click += (_, _) =>
            {
                var ed = new CustomHudEditorWindow(item) { Owner = this };
                if (ed.ShowDialog() == true && ed.ResultHud != null)
                {
                    int idx = _appSettings.CustomHuds.IndexOf(item);
                    if (idx >= 0) _appSettings.CustomHuds[idx] = ed.ResultHud;
                    _configService.SaveSettings(_appSettings);
                    RenderCustomHudsManagerList();
                }
            };

            var delBtn = new Button
            {
                Content = "🗑️",
                Style = Application.Current.FindResource("DarkPillButtonStyle") as Style
            };
            delBtn.Click += (_, _) =>
            {
                _appSettings.CustomHuds.Remove(item);
                _configService.SaveSettings(_appSettings);
                RenderCustomHudsManagerList();
            };

            actions.Children.Add(openBtn);
            actions.Children.Add(editBtn);
            actions.Children.Add(delBtn);
            stack.Children.Add(actions);
            card.Child = stack;
            CustomHudsWrapPanel.Children.Add(card);
        }
    }

    private void OpenPopoutHud(string hudId, bool autoPin)
    {
        var existing = _openPopouts.FirstOrDefault(w => string.Equals(w.HudId, hudId, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var cfg = _appSettings.CustomHuds.FirstOrDefault(h => string.Equals(h.Id, hudId, StringComparison.OrdinalIgnoreCase));
        if (cfg == null) return;

        var pop = new PopoutHudWindow(cfg, autoPin, updatedCfg =>
        {
            _configService.SaveSettings(_appSettings);
        });
        if (Icon != null) pop.Icon = Icon;
        pop.ClickThroughChanged += (_, _) => SyncFooterMeta();
        pop.Closed += (_, _) =>
        {
            _openPopouts.Remove(pop);
            _openPopoutCount = _openPopouts.Count;
            SyncFooterMeta();
            UpdateMonitorRunningState();
        };

        _openPopouts.Add(pop);
        _openPopoutCount = _openPopouts.Count;
        pop.Show();
        if (_lastTelemetrySnapshot != null) pop.UpdateTelemetry(_lastTelemetrySnapshot);
        UpdateMonitorRunningState();
    }

    // ==================== CARD SETTINGS, REORDER & RESET ====================
    private CardLayoutSetting EnsureCardSetting(string cardId)
    {
        if (!_appSettings.CardSettings.TryGetValue(cardId, out var cfg))
        {
            cfg = new CardLayoutSetting { CardId = cardId, SortOrder = _allStandardCards.Count };
            _appSettings.CardSettings[cardId] = cfg;
        }
        return cfg;
    }

    private bool IsUserHidden(string cardId) =>
        _appSettings.CardSettings.TryGetValue(cardId, out var cfg) && cfg.IsHidden;

    private void MoveCardOrder(HardwareCardControl card, int delta)
    {
        int curIdx = StandardCardsGrid.Children.IndexOf(card);
        if (curIdx < 0) return;

        int target = curIdx + delta;
        while (target >= 0 && target < StandardCardsGrid.Children.Count && StandardCardsGrid.Children[target].Visibility == Visibility.Collapsed)
            target += delta;

        if (target < 0 || target >= StandardCardsGrid.Children.Count) return;

        StandardCardsGrid.Children.RemoveAt(curIdx);
        StandardCardsGrid.Children.Insert(target, card);

        for (int i = 0; i < StandardCardsGrid.Children.Count; i++)
        {
            if (StandardCardsGrid.Children[i] is HardwareCardControl hc)
                EnsureCardSetting(hc.CardId).SortOrder = i;
        }
        StandardCardsGrid.InvalidateMeasure();
    }

    private void ApplyCardSettingsAndOrder()
    {
        var ordered = _allStandardCards
            .OrderBy(c => _appSettings.CardSettings.TryGetValue(c.CardId, out var cfg) ? cfg.SortOrder : int.MaxValue)
            .ToList();

        StandardCardsGrid.Children.Clear();
        for (int i = 0; i < ordered.Count; i++)
        {
            var card = ordered[i];
            if (_appSettings.CardSettings.TryGetValue(card.CardId, out var cfg))
            {
                card.SetSpanMode(cfg.SpanMode, notify: false);
                card.CriticalThreshold = cfg.CriticalThreshold;
                card.AudioAlertEnabled = cfg.AudioAlertEnabled;
                if (cfg.IsHidden) card.Visibility = Visibility.Collapsed;
            }
            StandardCardsGrid.Children.Add(card);
        }
        StandardCardsGrid.InvalidateMeasure();
    }

    private void ResetAllCardsToDefaults()
    {
        _appSettings.CardSettings.Clear();
        _configService.SaveSettings(_appSettings);
        foreach (var card in _allStandardCards)
        {
            card.SetSpanMode(1, notify: false);
            card.CriticalThreshold = 85f;
            card.AudioAlertEnabled = false;
            card.Visibility = Visibility.Visible;
        }
        StandardCardsGrid.InvalidateMeasure();
        if (_lastTelemetrySnapshot != null) UpdateDashboardCards(_lastTelemetrySnapshot);
        ShowToast(T("Tüm kart ayarları sıfırlandı ✓", "All card settings reset ✓"));
    }

    // ==================== MODALS & SETTINGS PERSISTENCE ====================
    private void OpenChartDetailModal(string groupKey)
    {
        var win = new ChartDetailWindow(
            _liveMonitor,
            groupKey,
            SaveHistoryRetentionSetting,
            CopySessionSummaryToClipboard)
        {
            Owner = this
        };
        win.Show();
    }

    private void OpenTopProcessesModal(string tab)
    {
        var win = new TopProcessesWindow(_processMonitor, tab) { Owner = this };
        win.Show();
    }

    private void PurgeStandbyFromUi()
    {
        var res = MemoryOptimizer.PurgeStandbyMemory(Loc.IsEn);
        ShowToast(res.Message);
    }

    private void SaveAutoStandbySettings(bool enabled, int thresholdPercent, bool notifyToast = true)
    {
        int clamped = Math.Clamp(thresholdPercent, AutoStandbyCleanerService.MinThresholdPercent, AutoStandbyCleanerService.MaxThresholdPercent);
        _appSettings.AutoStandbyCleanEnabled = enabled;
        _appSettings.AutoStandbyFreeThresholdPercent = clamped;
        _configService.SaveSettings(_appSettings);
        _autoStandbyCleaner.Configure(enabled, clamped);
        _trayIcon?.UpdateTooltip(GetTrayTooltipText());
        SyncFooterMeta();
        if (notifyToast)
        {
            ShowToast(enabled
                ? T($"Otomatik Standby temizliği açıldı (Boş RAM < %{clamped}) ✓", $"Auto Standby cleaner enabled (Free RAM < {clamped}%) ✓")
                : T("Otomatik Standby temizliği kapatıldı", "Auto Standby cleaner disabled"));
        }
    }

    private void SaveStartWithWindowsSetting(bool enabled)
    {
        _appSettings.StartWithWindows = enabled;
        _configService.SaveSettings(_appSettings);
        WindowsStartupService.SyncWithSetting(enabled);
        ShowToast(enabled ? T("Windows ile başlatma açıldı ✓", "Start with Windows enabled ✓") : T("Windows ile başlatma kapatıldı", "Start with Windows disabled"));
    }

    private void SaveBackgroundTelemetrySetting(bool enabled)
    {
        _appSettings.BackgroundTelemetryEnabled = enabled;
        _configService.SaveSettings(_appSettings);
        UpdateMonitorRunningState();
        ShowToast(enabled ? T("Arka plan veri toplama açıldı ✓", "Background telemetry enabled ✓") : T("Arka plan veri toplama kapatıldı (tepside %0 CPU)", "Background telemetry disabled (0% CPU in tray)"));
    }

    private void SavePollingIntervalSetting(int intervalMs)
    {
        int normalized = ConfigService.NormalizePollingInterval(intervalMs);
        _appSettings.PollingIntervalMs = normalized;
        _configService.SaveSettings(_appSettings);
        _liveMonitor.SetPollingInterval(normalized);
        SyncFooterMeta();
        string lbl = normalized < 1000 ? $"{normalized} ms" : $"{normalized / 1000} {T("sn", "s")}";
        ShowToast(T($"Yenileme hızı: {lbl} ✓", $"Polling rate: {lbl} ✓"));
    }

    private void SaveHistoryRetentionSetting(int minutes)
    {
        int normalized = ConfigService.NormalizeHistoryRetentionMinutes(minutes);
        _appSettings.HistoryRetentionMinutes = normalized;
        _configService.SaveSettings(_appSettings);
        _liveMonitor.SetHistoryRetentionMinutes(normalized);
        ShowToast(T($"Tarihsel veri saklama süresi: {normalized} dk ✓", $"History window: {normalized} min ✓"));
    }

    private void SaveTrayIconModeSetting(string mode)
    {
        string normalized = ConfigService.NormalizeTrayIconMode(mode);
        _appSettings.TrayIconMode = normalized;
        _configService.SaveSettings(_appSettings);

        if (normalized == "logo")
        {
            _trayIcon?.SetLogoMode();
            _trayIcon?.UpdateTooltip(GetTrayTooltipText());
        }
        UpdateMonitorRunningState();
        SyncFooterMeta();
        ShowToast(T($"Tepsi ikonu: {normalized} ✓", $"Tray icon: {normalized} ✓"));
    }

    private void SaveGameHudRules(List<GameHudRule> rules)
    {
        lock (_gameWatcherLock)
        {
            _appSettings.GameHudRules = rules ?? new List<GameHudRule>();
        }
        _configService.SaveSettings(_appSettings);
        SyncGameWatcherTimer();
        ShowToast(T("Oyun / uygulama HUD kuralları kaydedildi ✓", "Game / app HUD rules saved ✓"));
    }

    private void SyncGameWatcherTimer()
    {
        bool hasEnabled;
        lock (_gameWatcherLock)
        {
            hasEnabled = _appSettings.GameHudRules.Any(r => r.Enabled && !string.IsNullOrWhiteSpace(r.ProcessName));
            if (!hasEnabled || _isExplicitExit)
            {
                if (_gameWatcherTimer.Enabled) _gameWatcherTimer.Stop();
                _activeGameDashboards.Clear();
                RestorePreGamePollingIfNeeded();
                return;
            }
        }
        if (!_gameWatcherTimer.Enabled) _gameWatcherTimer.Start();
    }

    private void RestorePreGamePollingIfNeeded()
    {
        if (_preGamePollingMs.HasValue)
        {
            int restoreMs = _preGamePollingMs.Value;
            _preGamePollingMs = null;
            if (_liveMonitor.PollingIntervalMs != restoreMs) _liveMonitor.SetPollingInterval(restoreMs);
        }
    }

    private void EvaluateGameHudRules()
    {
        if (_isExplicitExit) return;
        List<GameHudRule> rules;
        lock (_gameWatcherLock)
        {
            rules = _appSettings.GameHudRules
                .Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.ProcessName) && !string.IsNullOrWhiteSpace(r.DashboardId))
                .ToList();
        }
        if (rules.Count == 0) return;

        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try { if (!string.IsNullOrWhiteSpace(p.ProcessName)) running.Add(p.ProcessName); }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
        }
        catch { return; }

        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int? boostTarget = null;
        foreach (var r in rules)
        {
            string clean = r.ProcessName.Trim();
            if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) clean = clean[..^4];
            if (running.Contains(clean))
            {
                matched.Add(r.DashboardId);
                int b = ConfigService.NormalizePollingInterval(r.BoostPollingMs);
                if (!boostTarget.HasValue || b < boostTarget.Value) boostTarget = b;
            }
        }

        List<string> toOpen;
        List<string> toClose;
        lock (_gameWatcherLock)
        {
            if (matched.Count > 0 && boostTarget.HasValue)
            {
                _preGamePollingMs ??= _liveMonitor.PollingIntervalMs;
                if (_liveMonitor.PollingIntervalMs != boostTarget.Value) _liveMonitor.SetPollingInterval(boostTarget.Value);
            }
            else
            {
                RestorePreGamePollingIfNeeded();
            }

            toOpen = matched.Except(_activeGameDashboards).ToList();
            toClose = _activeGameDashboards.Except(matched).ToList();
            if (toOpen.Count == 0 && toClose.Count == 0) return;

            _activeGameDashboards.Clear();
            foreach (var d in matched) _activeGameDashboards.Add(d);
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_isExplicitExit) return;
            foreach (var d in toOpen) OpenPopoutHud(d, autoPin: true);
            foreach (var d in toClose)
            {
                var pop = _openPopouts.FirstOrDefault(w => string.Equals(w.HudId, d, StringComparison.OrdinalIgnoreCase));
                pop?.Close();
            }
        });
    }

    private void ToggleCsvLogging()
    {
        if (_csvLogger.IsRecording)
        {
            int count = _csvLogger.SampleCount;
            string? path = _csvLogger.CurrentFilePath;
            _csvLogger.Stop();
            SyncFooterMeta();
            ShowToast(T($"CSV kaydı durduruldu ({count} örnek): {Path.GetFileName(path)}", $"CSV logging stopped ({count} samples)"));
            return;
        }

        var sfd = new SaveFileDialog
        {
            Title = T("CSV Telemetri Kayıt Konumu", "Save CSV Telemetry Log"),
            FileName = $"CorePulse_Telemetry_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            Filter = "CSV (*.csv)|*.csv",
            DefaultExt = ".csv"
        };
        if (sfd.ShowDialog(this) != true || string.IsNullOrWhiteSpace(sfd.FileName)) return;

        try
        {
            _csvLogger.Start(sfd.FileName);
            SyncFooterMeta();
            ShowToast(T($"CSV kaydı başlatıldı: {Path.GetFileName(sfd.FileName)}", $"CSV logging started: {Path.GetFileName(sfd.FileName)}"));
        }
        catch (Exception ex)
        {
            RollingFileLogger.Error("CSV kayıt başlatma hatası", ex);
            ShowToast(T($"CSV başlatılamadı: {ex.Message}", $"CSV error: {ex.Message}"));
        }
    }

    private void UnlockAllClickThroughPopouts()
    {
        foreach (var w in _openPopouts.ToList()) w.SetClickThrough(false);
        SyncFooterMeta();
        ShowToast(T("Overlay kilidi açıldı ✓", "Click-through overlays unlocked ✓"));
    }

    private void OnAutoStandbyPurged(string message, long freedBytes, MemoryListSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible) ShowToast(T($"Otomatik {message}", $"Auto {message}"));
        });
    }

    private void SyncFooterMeta()
    {
        Dispatcher.BeginInvoke(() =>
        {
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            string verText = ver != null ? $"v{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : "v2.1.0";
            FooterVersionBtn.Content = verText;

            if (_lastUpdateResult is { Success: true } ur)
            {
                if (ur.UpdateAvailable)
                {
                    FooterVersionBtn.Foreground = ColorGradeHelper.RoseBrush;
                    FooterUpdateBadge.Visibility = Visibility.Visible;
                    FooterUpdateBadge.Content = T($"⬆ Güncelle (v{ur.LatestVersion})", $"⬆ Update (v{ur.LatestVersion})");
                }
                else
                {
                    FooterVersionBtn.Foreground = ColorGradeHelper.EmeraldBrush;
                    FooterUpdateBadge.Visibility = Visibility.Collapsed;
                }
            }

            if (_appSettings.AutoStandbyCleanEnabled)
            {
                FooterAutoRamSep.Visibility = Visibility.Visible;
                FooterAutoRamBadge.Visibility = Visibility.Visible;
                FooterAutoRamBadge.Text = T($"Oto RAM <%{_appSettings.AutoStandbyFreeThresholdPercent}", $"Auto RAM <{_appSettings.AutoStandbyFreeThresholdPercent}%");
            }
            else
            {
                FooterAutoRamSep.Visibility = Visibility.Collapsed;
                FooterAutoRamBadge.Visibility = Visibility.Collapsed;
            }

            if (_csvLogger.IsRecording)
            {
                BtnCsvRecIndicator.Visibility = Visibility.Visible;
                BtnCsvRecIndicator.Content = $"🔴 REC ({_csvLogger.SampleCount})";
            }
            else
            {
                BtnCsvRecIndicator.Visibility = Visibility.Collapsed;
            }

            int ctCount = _openPopouts.Count(w => w.IsClickThrough);
            if (ctCount > 0)
            {
                BtnUnlockOverlay.Visibility = Visibility.Visible;
                BtnUnlockOverlay.Content = T($"🔓 HUD Kilidi ({ctCount})", $"🔓 Unlock HUD ({ctCount})");
            }
            else
            {
                BtnUnlockOverlay.Visibility = Visibility.Collapsed;
            }
        });
    }

    private void ShowToast(string message)
    {
        Dispatcher.BeginInvoke(() =>
        {
            ToastBannerText.Text = message;
            ToastBanner.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        });
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            await Task.Delay(2000).ConfigureAwait(false);
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(2, 1, 0, 0);
            _lastUpdateResult = await UpdateService.CheckLatestReleaseAsync(ver).ConfigureAwait(false);
            SyncFooterMeta();
        }
        catch (Exception ex)
        {
            RollingFileLogger.Warn($"Başlangıç güncelleme kontrolü başarısız: {ex.Message}");
        }
    }

    public void ShowAndRestoreWindow()
    {
        Dispatcher.Invoke(() =>
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero) SetForegroundWindow(helper.Handle);
            Activate();
            UpdateMonitorRunningState();
        });
    }

    public void ForceExitFromSystem() => RealExitApplication(forceProcessExit: true);

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveMainWindowPlacement();
        if (!_isExplicitExit)
        {
            e.Cancel = true;
            Hide();
            UpdateMonitorRunningState();
        }
    }

    private void SaveMainWindowPlacement()
    {
        try
        {
            if (double.IsNaN(Width) || double.IsNaN(Height) || Width <= 0 || Height <= 0)
                return;

            bool isMax = WindowState == WindowState.Maximized;
            var rect = isMax && RestoreBounds != Rect.Empty && !double.IsNaN(RestoreBounds.Width)
                ? RestoreBounds
                : new Rect(Left, Top, Width, Height);

            if (double.IsNaN(rect.Left) || double.IsNaN(rect.Top) || rect.Width <= 0 || rect.Height <= 0)
                return;

            _appSettings.MainWindowPlacement = new WindowPlacement
            {
                Left = rect.Left,
                Top = rect.Top,
                Width = rect.Width,
                Height = rect.Height,
                IsMaximized = isMax
            };
            _configService.SaveSettings(_appSettings);
        }
        catch { }
    }

    private void TogglePopoutHudsVisibility()
    {
        if (_openPopouts.Count == 0)
        {
            if (_appSettings.CustomHuds.Count > 0)
            {
                OpenPopoutHud(_appSettings.CustomHuds[0].Id, autoPin: false);
                ShowToast(T("Özel HUD açıldı (Ctrl+Alt+H)", "Custom HUD opened (Ctrl+Alt+H)"));
            }
            return;
        }

        bool anyVisible = _openPopouts.Any(w => w.IsVisible);
        foreach (var w in _openPopouts.ToList())
        {
            if (anyVisible) w.Hide();
            else w.Show();
        }
        ShowToast(anyVisible
            ? T("HUD pencereleri gizlendi (Ctrl+Alt+H)", "HUD overlays hidden (Ctrl+Alt+H)")
            : T("HUD pencereleri gösterildi (Ctrl+Alt+H)", "HUD overlays shown (Ctrl+Alt+H)"));
    }

    private void OnCardAlertTriggered(string cardId, double value, float threshold)
    {
        _alertHistory.Insert(0, new AlertHistoryEntry(DateTime.Now, cardId, value, threshold));
        if (_alertHistory.Count > 20)
            _alertHistory.RemoveRange(20, _alertHistory.Count - 20);
    }

    private void ClearAlertHistory()
    {
        _alertHistory.Clear();
        ShowToast(T("Uyarı geçmişi temizlendi ✓", "Alert history cleared ✓"));
    }

    private void ToggleBenchmarkSession()
    {
        if (!_benchmarkRunning)
        {
            lock (_benchmarkLock) _benchmarkSession.Reset();
            _benchmarkRunning = true;
            UpdateMonitorRunningState();
            SyncFooterMeta();
            ShowToast(T("⏱️ Benchmark oturumu başlatıldı", "⏱️ Benchmark session started"));
            return;
        }

        _benchmarkRunning = false;
        UpdateMonitorRunningState();
        SyncFooterMeta();

        string report;
        lock (_benchmarkLock)
        {
            report = _benchmarkSession.BuildMarkdownReport();
        }

        try
        {
            Clipboard.SetText(report);
            ShowToast(T("📋 Benchmark raporu panoya kopyalandı ✓", "📋 Benchmark report copied to clipboard ✓"));
        }
        catch (Exception ex)
        {
            RollingFileLogger.Warn($"Benchmark raporu kopyalama uyarısı: {ex.Message}");
        }
    }

    private void RecordBenchmarkSample(IReadOnlyDictionary<string, SensorWebValue> t)
    {
        lock (_benchmarkLock)
        {
            _benchmarkSession.Record(t);
        }
    }

    private void RealExitApplication(bool forceProcessExit = false)
    {
        _isExplicitExit = true;
        try
        {
            SaveMainWindowPlacement();
            if (_hotkeysRegisteredHwnd != IntPtr.Zero)
            {
                UnregisterHotKey(_hotkeysRegisteredHwnd, HOTKEY_TOGGLE_HUD);
                UnregisterHotKey(_hotkeysRegisteredHwnd, HOTKEY_UNLOCK_HUD);
                _hotkeysRegisteredHwnd = IntPtr.Zero;
            }
            _gameWatcherTimer.Stop();
            _gameWatcherTimer.Dispose();
            foreach (var p in _openPopouts.ToList()) { try { p.Close(); } catch { } }
            _csvLogger.Dispose();
            _autoStandbyCleaner.Dispose();
            _liveMonitor.Stop();
            _liveMonitor.Dispose();
            _trayIcon?.Dispose();
            _trayIcon = null;
            RollingFileLogger.Instance.FlushSuppressed();
            Application.Current?.Shutdown();
        }
        catch { }

        if (forceProcessExit) Environment.Exit(0);
    }

    public sealed record AlertHistoryEntry(DateTime Timestamp, string CardId, double Value, float Threshold);

    private sealed class MetricAccumulator
    {
        public int Count;
        public double Min = double.MaxValue;
        public double Max = double.MinValue;
        public double Sum;

        public void Add(double val)
        {
            Count++;
            if (val < Min) Min = val;
            if (val > Max) Max = val;
            Sum += val;
        }

        public void Reset()
        {
            Count = 0;
            Min = double.MaxValue;
            Max = double.MinValue;
            Sum = 0;
        }

        public string FormatRow(string label, string unit, string fmt = "F1")
        {
            if (Count == 0) return string.Empty;
            double avg = Sum / Count;
            return $"| {label} | {Min.ToString(fmt, CultureInfo.InvariantCulture)} {unit} | {avg.ToString(fmt, CultureInfo.InvariantCulture)} {unit} | {Max.ToString(fmt, CultureInfo.InvariantCulture)} {unit} |";
        }
    }

    private sealed class BenchmarkSessionState
    {
        private DateTime _started = DateTime.Now;
        private int _samples;
        private readonly MetricAccumulator _cpuTemp = new();
        private readonly MetricAccumulator _cpuLoad = new();
        private readonly MetricAccumulator _cpuClock = new();
        private readonly MetricAccumulator _cpuPower = new();
        private readonly MetricAccumulator _gpuTemp = new();
        private readonly MetricAccumulator _gpuLoad = new();
        private readonly MetricAccumulator _gpuPower = new();
        private readonly MetricAccumulator _ramLoad = new();

        public void Reset()
        {
            _started = DateTime.Now;
            _samples = 0;
            _cpuTemp.Reset(); _cpuLoad.Reset(); _cpuClock.Reset(); _cpuPower.Reset();
            _gpuTemp.Reset(); _gpuLoad.Reset(); _gpuPower.Reset(); _ramLoad.Reset();
        }

        public void Record(IReadOnlyDictionary<string, SensorWebValue> t)
        {
            _samples++;
            TryAdd(t, "cpu_temp", _cpuTemp);
            TryAdd(t, "cpu_usage", _cpuLoad);
            TryAdd(t, "cpu_clock", _cpuClock);
            TryAdd(t, "cpu_power", _cpuPower);
            TryAdd(t, "gpu_temp", _gpuTemp);
            TryAdd(t, "gpu_usage", _gpuLoad);
            TryAdd(t, "gpu_power", _gpuPower);
            TryAdd(t, "ram_usage", _ramLoad);
        }

        private static void TryAdd(IReadOnlyDictionary<string, SensorWebValue> t, string key, MetricAccumulator acc)
        {
            if (t.TryGetValue(key, out var sv) && sv.Value != "—" && sv.Value != "--")
            {
                string clean = sv.Value.Trim().Replace("%", "").Replace(',', '.');
                if (double.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out double d))
                    acc.Add(d);
            }
        }

        public string BuildMarkdownReport()
        {
            var elapsed = DateTime.Now - _started;
            var lines = new List<string>
            {
                $"## CorePulse v2.1.0 — {Loc.T("Benchmark / Test Oturumu Raporu", "Benchmark Session Report")}",
                $"- **{Loc.T("Süre", "Duration")}:** {elapsed:hh\\:mm\\:ss} ({_samples} {Loc.T("örnek", "samples")})",
                "",
                $"| {Loc.T("Metrik", "Metric")} | Min | {Loc.T("Ort", "Avg")} | Max |",
                "|---|---:|---:|---:|"
            };
            void AddIfAny(string line) { if (!string.IsNullOrEmpty(line)) lines.Add(line); }
            AddIfAny(_cpuTemp.FormatRow("CPU Temp", "°C"));
            AddIfAny(_cpuLoad.FormatRow("CPU Load", "%"));
            AddIfAny(_cpuClock.FormatRow("CPU Clock", "MHz", "F0"));
            AddIfAny(_cpuPower.FormatRow("CPU Power", "W"));
            AddIfAny(_gpuTemp.FormatRow("GPU Temp", "°C"));
            AddIfAny(_gpuLoad.FormatRow("GPU Load", "%"));
            AddIfAny(_gpuPower.FormatRow("GPU Power", "W"));
            AddIfAny(_ramLoad.FormatRow("RAM Load", "%"));
            return string.Join(Environment.NewLine, lines);
        }
    }
}
