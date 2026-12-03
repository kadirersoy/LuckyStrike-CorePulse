using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using CorePulse.Core.Models;
using CorePulse.Core.Services;
using Microsoft.Web.WebView2.Core;

namespace CorePulse.App;

public partial class MainWindow : Window
{
    // ==================== WIN32 WINDOW DRAG P/INVOKE ====================
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr changeInfo);

    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;
    private const int WM_QUERYENDSESSION = 0x0011;
    private const int WM_ENDSESSION = 0x0016;
    private const uint MSGFLT_ALLOW = 1;

    // ==================== FIELDS ====================
    public static void Log(string msg)
    {
        System.Diagnostics.Debug.WriteLine(msg);
    }

    private readonly LiveHardwareMonitor _liveMonitor;
    private readonly ConfigService _configService = new();
    private readonly AutoStandbyCleanerService _autoStandbyCleaner = new();
    private AppSettings _appSettings;
    private NativeTrayIcon? _trayIcon;
    private CoreWebView2Environment? _webViewEnv;
    private Window? _thresholdDialog;
    private bool _isTrayInitialized;
    private bool _isWebViewInitialized;
    private bool _isMonitorStarted;
    private bool _isWebViewReady;
    private bool _isExplicitExit;
    private HwndSource? _hwndSource;

    public MainWindow()
    {
        InitializeComponent();

        Log("Application constructor initialized.");
        _appSettings = _configService.LoadSettings();
        _liveMonitor = new LiveHardwareMonitor { LogAction = Log };

        _autoStandbyCleaner.StandbyAutoPurged += OnAutoStandbyPurged;
        _autoStandbyCleaner.Configure(_appSettings.AutoStandbyCleanEnabled, _appSettings.AutoStandbyFreeThresholdPercent);
        WindowsStartupService.SyncWithSetting(_appSettings.StartWithWindows);

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        StateChanged += MainWindow_StateChanged;
    }

    public void InitializeInTrayOnly()
    {
        var helper = new WindowInteropHelper(this);
        IntPtr hwnd = helper.EnsureHandle();
        EnsureTrayAndHook(hwnd);
    }

    public void ForceExitFromSystem()
    {
        Dispatcher.Invoke(RealExitApplication);
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootBorder.Padding = new Thickness(7);
            RootBorder.BorderThickness = new Thickness(0);
        }
        else
        {
            RootBorder.Padding = new Thickness(0);
            RootBorder.BorderThickness = new Thickness(1);
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Log("MainWindow_Loaded called.");
        var helper = new WindowInteropHelper(this);
        EnsureTrayAndHook(helper.Handle);

        if (!_isWebViewInitialized)
        {
            _isWebViewInitialized = true;
            await InitializeWebViewAsync();
        }

        if (!_isMonitorStarted)
        {
            _isMonitorStarted = true;
            _liveMonitor.TelemetryUpdated += OnTelemetryUpdated;
            _liveMonitor.Start();
            Log("LiveHardwareMonitor started.");
        }
    }

    private void EnsureTrayAndHook(IntPtr hwnd)
    {
        if (_isTrayInitialized || hwnd == IntPtr.Zero)
            return;

        _isTrayInitialized = true;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        // Yükseltici (MSI / Restart Manager) düşük ayrıcalıklı süreçten dahi temiz kapatma sinyali gönderebilsin
        try
        {
            ChangeWindowMessageFilterEx(hwnd, WM_QUERYENDSESSION, MSGFLT_ALLOW, IntPtr.Zero);
            ChangeWindowMessageFilterEx(hwnd, WM_ENDSESSION, MSGFLT_ALLOW, IntPtr.Zero);
        }
        catch { }

        InitializeTrayIcon(hwnd);

        if (_trayIcon != null && !_trayIcon.IsCreated)
        {
            _ = RetryCreateTrayIconAsync();
        }
    }

    private async Task RetryCreateTrayIconAsync()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            await Task.Delay(2000);
            if (_isExplicitExit || _trayIcon == null || _trayIcon.IsCreated)
                return;

            Dispatcher.Invoke(() => _trayIcon?.Recreate());
        }
    }

    private void InitializeTrayIcon(IntPtr hwnd)
    {
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (!File.Exists(iconPath))
        {
            iconPath = Path.Combine(AppContext.BaseDirectory, "app.ico");
        }

        _trayIcon = new NativeTrayIcon(hwnd, iconPath, GetTrayTooltipText());
        _trayIcon.LeftClicked += ShowAndRestoreWindow;
        _trayIcon.RightClicked += ShowTrayContextMenu;
    }

    private string GetTrayTooltipText()
    {
        return _appSettings.AutoStandbyCleanEnabled
            ? $"CorePulse - Oto Standby Temizliği: Açık (<%{_appSettings.AutoStandbyFreeThresholdPercent})"
            : "CorePulse - Donanım İzleme Merkezi";
    }

    private void SaveAutoStandbySettings(bool enabled, int thresholdPercent, bool notifyWebToast = true)
    {
        int clamped = Math.Clamp(
            thresholdPercent,
            AutoStandbyCleanerService.MinThresholdPercent,
            AutoStandbyCleanerService.MaxThresholdPercent);

        _appSettings = _configService.LoadSettings();
        _appSettings.AutoStandbyCleanEnabled = enabled;
        _appSettings.AutoStandbyFreeThresholdPercent = clamped;
        _configService.SaveSettings(_appSettings);

        _autoStandbyCleaner.Configure(enabled, clamped);
        _trayIcon?.UpdateTooltip(GetTrayTooltipText());
        SendFooterMetaToWeb();

        if (notifyWebToast)
        {
            string msg = enabled
                ? $"Otomatik Standby temizliği açıldı (Boş RAM < %{clamped}) ✓"
                : "Otomatik Standby temizliği kapatıldı";
            SendToastToWeb(msg);
        }
    }

    private void SaveStartWithWindowsSetting(bool enabled)
    {
        var result = WindowsStartupService.SetEnabled(enabled);
        if (!result.Success)
        {
            SendToastToWeb(result.Message);
            return;
        }

        _appSettings = _configService.LoadSettings();
        _appSettings.StartWithWindows = enabled;
        _configService.SaveSettings(_appSettings);

        SendToastToWeb(result.Message);
    }

    private void OnAutoStandbyPurged(string message, long freedBytes, MemoryListSnapshot snapshot)
    {
        Log($"[AutoStandby] {message} (Boş RAM: %{snapshot.FreePercentOfTotal:F1})");
        Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible)
            {
                SendToastToWeb($"Otomatik {message}");
            }
        });
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_trayIcon != null && msg == NativeTrayIcon.WM_TRAYICON)
        {
            _trayIcon.HandleMessage(msg, lParam);
            handled = true;
        }
        else if (_trayIcon != null && NativeTrayIcon.WM_TASKBARCREATED != 0 && msg == (int)NativeTrayIcon.WM_TASKBARCREATED)
        {
            _trayIcon.Recreate();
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

    public void ShowAndRestoreWindow()
    {
        Dispatcher.Invoke(() =>
        {
            if (!IsVisible)
            {
                Show();
            }
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
            {
                SetForegroundWindow(helper.Handle);
            }

            bool prevTopmost = Topmost;
            Topmost = true;
            Activate();
            Topmost = prevTopmost;
            Focus();
        });
    }

    private void ShowTrayContextMenu()
    {
        Dispatcher.Invoke(() =>
        {
            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
            {
                SetForegroundWindow(helper.Handle);
            }

            var snapshot = MemoryOptimizer.GetMemoryListSnapshot();
            double totalGb = snapshot.TotalPhysicalBytes > 0 ? snapshot.TotalPhysicalBytes / 1073741824.0 : 0;
            int currentThreshold = _appSettings.AutoStandbyFreeThresholdPercent;
            bool isAutoEnabled = _appSettings.AutoStandbyCleanEnabled;

            var menu = new ContextMenu();

            var itemShow = new MenuItem { Header = "📊 Göster / Aç" };
            itemShow.Click += (_, _) => ShowAndRestoreWindow();

            var itemRam = new MenuItem { Header = "⚡ Standby Bellek Temizle" };
            itemRam.Click += (_, _) =>
            {
                var res = MemoryOptimizer.PurgeStandbyMemory();
                SendToastToWeb(res.Message);
            };

            string autoStatusText = isAutoEnabled ? "Açık" : "Kapalı";
            var itemAutoToggle = new MenuItem
            {
                Header = $"🔄 Otomatik Standby Temizliği: {autoStatusText} (<%{currentThreshold})",
                IsCheckable = true,
                IsChecked = isAutoEnabled
            };
            itemAutoToggle.Click += (_, _) =>
            {
                SaveAutoStandbySettings(!isAutoEnabled, currentThreshold);
            };

            string thresholdHeader = totalGb > 0
                ? $"🎯 Otomatik Temizlik Eşiği: <%{currentThreshold} (~{totalGb * currentThreshold / 100.0:F1} GB)"
                : $"🎯 Otomatik Temizlik Eşiği: <%{currentThreshold}";
            var itemThresholdMenu = new MenuItem { Header = thresholdHeader };

            if (totalGb > 0)
            {
                double freeGb = snapshot.FreeAndZeroBytes / 1073741824.0;
                double standbyGb = snapshot.StandbyBytes / 1073741824.0;
                var infoItem = new MenuItem
                {
                    Header = $"Boş RAM: %{snapshot.FreePercentOfTotal:F1} ({freeGb:F1} GB) • Standby: {standbyGb:F1} GB",
                    IsEnabled = false
                };
                itemThresholdMenu.Items.Add(infoItem);
                itemThresholdMenu.Items.Add(new Separator());
            }

            int[] presets = { 3, 5, 10, 15, 20 };
            bool isPreset = false;
            foreach (int pct in presets)
            {
                if (pct == currentThreshold) isPreset = true;
                int selectedPct = pct;
                string label = totalGb > 0
                    ? $"%{selectedPct}  (Boş RAM < ~{totalGb * selectedPct / 100.0:F1} GB)"
                    : $"%{selectedPct}";
                var presetItem = new MenuItem
                {
                    Header = label,
                    IsCheckable = true,
                    IsChecked = (currentThreshold == selectedPct)
                };
                presetItem.Click += (_, _) =>
                {
                    SaveAutoStandbySettings(_appSettings.AutoStandbyCleanEnabled, selectedPct, notifyWebToast: false);
                    SendToastToWeb($"Otomatik Standby eşiği <%{selectedPct} olarak kaydedildi ✓");
                };
                itemThresholdMenu.Items.Add(presetItem);
            }

            if (!isPreset)
            {
                string customLabel = totalGb > 0
                    ? $"%{currentThreshold}  (Özel • Boş RAM < ~{totalGb * currentThreshold / 100.0:F1} GB)"
                    : $"%{currentThreshold}  (Özel)";
                var customCurrentItem = new MenuItem
                {
                    Header = customLabel,
                    IsCheckable = true,
                    IsChecked = true
                };
                itemThresholdMenu.Items.Add(customCurrentItem);
            }

            itemThresholdMenu.Items.Add(new Separator());

            var itemCustomThreshold = new MenuItem { Header = "✏️ Özel Yüzde Gir (%1 - %50)..." };
            itemCustomThreshold.Click += (_, _) => ShowAutoStandbyThresholdDialog();
            itemThresholdMenu.Items.Add(itemCustomThreshold);

            bool startWithWindows = _appSettings.StartWithWindows;
            string startupStatusText = startWithWindows ? "Açık" : "Kapalı";
            var itemStartWithWindows = new MenuItem
            {
                Header = $"🚀 Windows ile Başlat: {startupStatusText}",
                IsCheckable = true,
                IsChecked = startWithWindows
            };
            itemStartWithWindows.Click += (_, _) =>
            {
                SaveStartWithWindowsSetting(!startWithWindows);
            };

            var itemExit = new MenuItem { Header = "✕ Çıkış" };
            itemExit.Click += (_, _) => RealExitApplication();

            menu.Items.Add(itemShow);
            menu.Items.Add(new Separator());
            menu.Items.Add(itemRam);
            menu.Items.Add(itemAutoToggle);
            menu.Items.Add(itemThresholdMenu);
            menu.Items.Add(new Separator());
            menu.Items.Add(itemStartWithWindows);
            menu.Items.Add(new Separator());
            menu.Items.Add(itemExit);

            menu.IsOpen = true;
        });
    }

    private void ShowAutoStandbyThresholdDialog()
    {
        if (_thresholdDialog != null)
        {
            _thresholdDialog.Activate();
            return;
        }

        var snapshot = MemoryOptimizer.GetMemoryListSnapshot();
        double totalGb = snapshot.TotalPhysicalBytes > 0 ? snapshot.TotalPhysicalBytes / 1073741824.0 : 0;

        var bgDark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 12, 20));
        var surfaceBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
        var borderSlate = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
        var textLight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240));
        var textMuted = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
        var cyanAccent = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 211, 238));
        var cyanHover = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(6, 182, 212));
        var errorBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 113, 113));

        var dlg = new Window
        {
            Title = "CorePulse - Otomatik Standby Eşiği",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = false,
            Background = bgDark,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

        if (Icon != null)
        {
            dlg.Icon = Icon;
        }

        _thresholdDialog = dlg;
        dlg.Closed += (_, _) => _thresholdDialog = null;

        var titleText = new TextBlock
        {
            Text = "⚡ Otomatik Standby Bellek Temizliği",
            Foreground = textLight,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        var closeBtn = new Button
        {
            Content = "✕",
            Width = 26,
            Height = 24,
            Background = surfaceBg,
            Foreground = textMuted,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        closeBtn.Click += (_, _) => dlg.Close();

        var headerGrid = new Grid { Margin = new Thickness(16, 12, 12, 10) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleText, 0);
        Grid.SetColumn(closeBtn, 1);
        headerGrid.Children.Add(titleText);
        headerGrid.Children.Add(closeBtn);

        var headerBorder = new Border
        {
            Background = bgDark,
            BorderBrush = borderSlate,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = headerGrid
        };
        headerBorder.MouseLeftButtonDown += (_, args) =>
        {
            if (args.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
            {
                try { dlg.DragMove(); } catch { }
            }
        };

        var descText = new TextBlock
        {
            Text = "Boş (Free) RAM, toplam fiziksel belleğin belirlediğiniz yüzdesinin altına düştüğünde yalnızca Standby (önbelleğe alınmış) RAM sessizce temizlenir.",
            Foreground = textMuted,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var inputLabel = new TextBlock
        {
            Text = "Tetikleme Eşiği (Toplam RAM yüzdesi, %1 - %50):",
            Foreground = textLight,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(0, 0, 0, 6)
        };

        var pctInput = new TextBox
        {
            Text = _appSettings.AutoStandbyFreeThresholdPercent.ToString(),
            Width = 90,
            Height = 32,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = surfaceBg,
            Foreground = cyanAccent,
            CaretBrush = cyanAccent,
            BorderBrush = borderSlate,
            BorderThickness = new Thickness(1),
            MaxLength = 2
        };

        var pctSymbol = new TextBlock
        {
            Text = "%",
            Foreground = textLight,
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };

        var inputRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 8)
        };
        inputRow.Children.Add(pctInput);
        inputRow.Children.Add(pctSymbol);

        var previewText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = cyanAccent,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };

        void UpdatePreview()
        {
            if (int.TryParse(pctInput.Text.Trim(), out int val) &&
                val >= AutoStandbyCleanerService.MinThresholdPercent &&
                val <= AutoStandbyCleanerService.MaxThresholdPercent)
            {
                previewText.Foreground = cyanAccent;
                previewText.Text = totalGb > 0
                    ? $"Boş RAM < %{val} (~{totalGb * val / 100.0:F2} GB / {totalGb:F1} GB) olduğunda otomatik temizlenir."
                    : $"Boş RAM < %{val} olduğunda otomatik temizlenir.";
            }
            else
            {
                previewText.Foreground = errorBrush;
                previewText.Text = "Lütfen 1 ile 50 arasında bir tam sayı girin.";
            }
        }

        pctInput.TextChanged += (_, _) => UpdatePreview();
        UpdatePreview();

        var enableCheckbox = new CheckBox
        {
            Content = "Otomatik Standby temizliğini etkinleştir",
            IsChecked = _appSettings.AutoStandbyCleanEnabled,
            Foreground = textLight,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 16)
        };

        var cancelBtn = new Button
        {
            Content = "İptal",
            Width = 86,
            Height = 30,
            Background = surfaceBg,
            Foreground = textLight,
            BorderBrush = borderSlate,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 8, 0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        cancelBtn.Click += (_, _) => dlg.Close();

        var saveBtn = new Button
        {
            Content = "Kaydet",
            Width = 96,
            Height = 30,
            Background = cyanHover,
            Foreground = bgDark,
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        void TrySave()
        {
            if (!int.TryParse(pctInput.Text.Trim(), out int val) ||
                val < AutoStandbyCleanerService.MinThresholdPercent ||
                val > AutoStandbyCleanerService.MaxThresholdPercent)
            {
                UpdatePreview();
                pctInput.Focus();
                pctInput.SelectAll();
                return;
            }

            bool isEnabled = enableCheckbox.IsChecked == true;
            SaveAutoStandbySettings(isEnabled, val, notifyWebToast: false);
            string statusStr = isEnabled ? "Açık" : "Kapalı";
            SendToastToWeb($"Otomatik Standby ayarı kaydedildi: {statusStr} (<%{val}) ✓");
            dlg.Close();
        }

        saveBtn.Click += (_, _) => TrySave();

        dlg.KeyDown += (_, args) =>
        {
            if (args.Key == System.Windows.Input.Key.Escape)
            {
                dlg.Close();
            }
            else if (args.Key == System.Windows.Input.Key.Enter)
            {
                TrySave();
            }
        };

        var buttonsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttonsPanel.Children.Add(cancelBtn);
        buttonsPanel.Children.Add(saveBtn);

        var bodyStack = new StackPanel { Margin = new Thickness(16, 14, 16, 16) };
        bodyStack.Children.Add(descText);
        bodyStack.Children.Add(inputLabel);
        bodyStack.Children.Add(inputRow);
        bodyStack.Children.Add(previewText);
        bodyStack.Children.Add(enableCheckbox);
        bodyStack.Children.Add(buttonsPanel);

        var rootStack = new StackPanel();
        rootStack.Children.Add(headerBorder);
        rootStack.Children.Add(bodyStack);

        dlg.Content = new Border
        {
            Background = bgDark,
            BorderBrush = cyanAccent,
            BorderThickness = new Thickness(1),
            Child = rootStack
        };

        dlg.Loaded += (_, _) =>
        {
            pctInput.Focus();
            pctInput.SelectAll();
        };

        dlg.Show();
        dlg.Activate();
    }

    private void RealExitApplication()
    {
        if (_isExplicitExit) return;
        _isExplicitExit = true;
        try { _thresholdDialog?.Close(); } catch { }
        _autoStandbyCleaner.Dispose();
        _trayIcon?.Dispose();
        _liveMonitor.Stop();
        _liveMonitor.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            Log("InitializeWebViewAsync started.");
            var dataFolder = Path.Combine(Path.GetTempPath(), "CorePulse_WV2");
            _webViewEnv = await CoreWebView2Environment.CreateAsync(null, dataFolder);
            await MainWebView.EnsureCoreWebView2Async(_webViewEnv);
            Log("EnsureCoreWebView2Async finished.");

            MainWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            MainWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            MainWebView.CoreWebView2.Settings.AreDevToolsEnabled = true;

            MainWebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            MainWebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;

            MainWebView.CoreWebView2.NavigationCompleted += (s, e) =>
            {
                Log($"NavigationCompleted: IsSuccess={e.IsSuccess}, WebErrorStatus={e.WebErrorStatus}");
                _isWebViewReady = true;
                SendFooterMetaToWeb();
                _liveMonitor.CollectAndBroadcast();
            };

            string htmlPath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html");
            if (!File.Exists(htmlPath))
            {
                string altPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\tests\corepulse_modular_ui.html"));
                if (File.Exists(altPath)) htmlPath = altPath;
            }

            Log($"Navigating to: {htmlPath} (Exists: {File.Exists(htmlPath)})");
            if (File.Exists(htmlPath))
            {
                MainWebView.CoreWebView2.Navigate(new Uri(htmlPath).AbsoluteUri);
            }
        }
        catch (Exception ex)
        {
            Log($"WebView2 exception: {ex}");
            MessageBox.Show($"WebView2 başlatma hatası: {ex.Message}", "CorePulse Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            double winW = e.WindowFeatures.HasSize && e.WindowFeatures.Width > 150 ? e.WindowFeatures.Width : 480;
            double winH = e.WindowFeatures.HasSize && e.WindowFeatures.Height > 120 ? e.WindowFeatures.Height + 38 : 360;

            var bgDark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 12, 20));
            var borderSlate = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
            var btnBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
            var btnHover = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
            var btnCloseHover = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(159, 18, 57));
            var textLight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240));
            var textMuted = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
            var cyanAccent = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 211, 238));

            var popWebView = new Microsoft.Web.WebView2.Wpf.WebView2
            {
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 8, 12, 20),
                Margin = new Thickness(1)
            };

            var popWin = new Window
            {
                Title = "CorePulse - Canlı HUD",
                Width = winW,
                Height = winH,
                MinWidth = 240,
                MinHeight = 160,
                Background = bgDark,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };

            System.Windows.Shell.WindowChrome.SetWindowChrome(popWin, new System.Windows.Shell.WindowChrome
            {
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(6),
                UseAeroCaptionButtons = false
            });

            // Custom Dark Theme Title Bar matching CorePulse Main Header
            var titleText = new TextBlock
            {
                Text = "CorePulse - Canlı HUD",
                Foreground = textLight,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var badgeDot = new System.Windows.Shapes.Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = cyanAccent,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            var leftTitleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 8, 0)
            };
            leftTitleStack.Children.Add(badgeDot);
            leftTitleStack.Children.Add(titleText);

            Border CreateCaptionButton(string symbol, string tooltip, System.Windows.Media.Brush hoverBrush, Action onClick)
            {
                var lbl = new TextBlock
                {
                    Text = symbol,
                    Foreground = textMuted,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var btnBorder = new Border
                {
                    Width = 26,
                    Height = 24,
                    CornerRadius = new CornerRadius(6),
                    Background = btnBg,
                    Margin = new Thickness(2, 0, 2, 0),
                    ToolTip = tooltip,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Child = lbl
                };
                btnBorder.MouseEnter += (_, _) =>
                {
                    btnBorder.Background = hoverBrush;
                    lbl.Foreground = System.Windows.Media.Brushes.White;
                };
                btnBorder.MouseLeave += (_, _) =>
                {
                    btnBorder.Background = btnBg;
                    lbl.Foreground = textMuted;
                };
                btnBorder.MouseLeftButtonDown += (_, args) =>
                {
                    args.Handled = true;
                    onClick();
                };
                return btnBorder;
            }

            var rightButtonsStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(4, 0, 8, 0)
            };
            rightButtonsStack.Children.Add(CreateCaptionButton("—", "Simge Durumuna Küçült", btnHover, () => popWin.WindowState = WindowState.Minimized));
            rightButtonsStack.Children.Add(CreateCaptionButton("▢", "Ekranı Kapla / Geri Yükle", btnHover, () =>
            {
                popWin.WindowState = popWin.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            }));
            rightButtonsStack.Children.Add(CreateCaptionButton("✕", "Kapat", btnCloseHover, () => popWin.Close()));

            var headerGrid = new Grid { Background = bgDark, Height = 36 };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(leftTitleStack, 0);
            Grid.SetColumn(rightButtonsStack, 1);
            headerGrid.Children.Add(leftTitleStack);
            headerGrid.Children.Add(rightButtonsStack);

            var headerBorder = new Border
            {
                Background = bgDark,
                BorderBrush = borderSlate,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = headerGrid
            };

            headerBorder.MouseLeftButtonDown += (_, args) =>
            {
                if (args.ClickCount == 2)
                {
                    popWin.WindowState = popWin.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                }
                else if (args.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
                {
                    try { popWin.DragMove(); } catch { }
                }
            };

            var rootGrid = new Grid { Background = bgDark };
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(headerBorder, 0);
            Grid.SetRow(popWebView, 1);
            rootGrid.Children.Add(headerBorder);
            rootGrid.Children.Add(popWebView);

            popWin.Content = new Border
            {
                Background = bgDark,
                BorderBrush = borderSlate,
                BorderThickness = new Thickness(1),
                Child = rootGrid
            };

            if (Icon != null)
            {
                popWin.Icon = Icon;
            }

            popWin.Show();

            await popWebView.EnsureCoreWebView2Async(_webViewEnv);
            popWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            popWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            popWebView.CoreWebView2.DocumentTitleChanged += (s2, e2) =>
            {
                if (!string.IsNullOrWhiteSpace(popWebView.CoreWebView2.DocumentTitle))
                {
                    popWin.Title = popWebView.CoreWebView2.DocumentTitle;
                    titleText.Text = popWebView.CoreWebView2.DocumentTitle;
                }
            };

            e.NewWindow = popWebView.CoreWebView2;
            e.Handled = true;
        }
        catch (Exception ex)
        {
            Log($"OnNewWindowRequested error: {ex.Message}");
            e.Handled = false;
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("action", out var actionProp))
            {
                var action = actionProp.GetString();
                Log($"OnWebMessageReceived action: {action}");
                switch (action)
                {
                    case "minimize":
                        Dispatcher.Invoke(() => { WindowState = WindowState.Minimized; });
                        break;
                    case "maximize":
                        Dispatcher.Invoke(() => { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; });
                        break;
                    case "close":
                        // Requirement 5: X kapatınca sadece açık pencereyi kapatır, saatin yanında icon kalır
                        Dispatcher.Invoke(() => { Hide(); });
                        break;
                    case "drag":
                        Dispatcher.Invoke(() =>
                        {
                            if (WindowState != WindowState.Maximized)
                            {
                                var helper = new WindowInteropHelper(this);
                                ReleaseCapture();
                                SendMessage(helper.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
                            }
                        });
                        break;
                    case "clearStandbyRam":
                        var res = MemoryOptimizer.PurgeStandbyMemory();
                        SendToastToWeb(res.Message);
                        break;
                    case "ready":
                        _isWebViewReady = true;
                        SendFooterMetaToWeb();
                        _liveMonitor.CollectAndBroadcast();
                        break;
                    case "log":
                        if (root.TryGetProperty("text", out var textProp))
                            Log($"[JS] {textProp.GetString()}");
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            Log($"OnWebMessageReceived error: {ex.Message}");
        }
    }

    private void SendFooterMetaToWeb()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_isWebViewReady || MainWebView?.CoreWebView2 == null)
                return;

            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            string verText = ver != null ? $"v{ver.Major}.{ver.Minor}.{ver.Build}" : "v1.2.4";
            var payload = JsonSerializer.Serialize(new
            {
                version = verText,
                autoStandbyEnabled = _appSettings.AutoStandbyCleanEnabled,
                autoStandbyThreshold = _appSettings.AutoStandbyFreeThresholdPercent
            });
            MainWebView.CoreWebView2.ExecuteScriptAsync($"if(window.updateFooterMeta) window.updateFooterMeta({payload});");
        });
    }

    private void SendToastToWeb(string message)
    {
        Dispatcher.Invoke(() =>
        {
            if (_isWebViewReady && MainWebView.CoreWebView2 != null)
            {
                var script = $"showToast({JsonSerializer.Serialize(message)});";
                MainWebView.CoreWebView2.ExecuteScriptAsync(script);
            }
        });
    }

    private void OnTelemetryUpdated(Dictionary<string, SensorWebValue> telemetry)
    {
        try
        {
            var json = JsonSerializer.Serialize(telemetry);

            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (!_isWebViewReady || MainWebView?.CoreWebView2 == null)
                        return;

                    MainWebView.CoreWebView2.PostWebMessageAsJson(json);
                }
                catch (Exception ex)
                {
                    Log($"Dispatch to WebView2 error: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            Log($"OnTelemetryUpdated serialization error: {ex.Message}");
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExplicitExit)
        {
            e.Cancel = true;
            Hide(); // Requirement 5: Sadece pencereyi gizle, saatin yanındaki tray ikonu açık kalır
        }
        else
        {
            _autoStandbyCleaner.Dispose();
            _trayIcon?.Dispose();
            _liveMonitor.Stop();
            _liveMonitor.Dispose();
        }
    }
}
