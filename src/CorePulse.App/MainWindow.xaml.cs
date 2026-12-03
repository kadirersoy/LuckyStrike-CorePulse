using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using CorePulse.Core.Models;
using CorePulse.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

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

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;
    private const int WM_GETMINMAXINFO = 0x0024;
    private const int WM_QUERYENDSESSION = 0x0011;
    private const int WM_ENDSESSION = 0x0016;
    private const uint MSGFLT_ALLOW = 1;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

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
    private Window? _updateDialog;
    private UpdateCheckResult? _lastUpdateResult;
    private bool _startupUpdateChecked;
    private bool _isTrayInitialized;
    private bool _isWebViewInitialized;
    private bool _isMonitorSubscribed;
    private bool _isWebViewReady;
    private bool _isExplicitExit;
    private bool _isInstallingPawnIo;
    private int _openPopoutCount;
    private HwndSource? _hwndSource;

    private string T(string tr, string en) => string.Equals(_appSettings.Language, "en", StringComparison.OrdinalIgnoreCase) ? en : tr;

    public MainWindow()
    {
        InitializeComponent();

        Log("Application constructor initialized.");
        _appSettings = _configService.LoadSettings();
        _liveMonitor = new LiveHardwareMonitor { LogAction = Log };

        _autoStandbyCleaner.StandbyAutoPurged += OnAutoStandbyPurged;
        _autoStandbyCleaner.Configure(_appSettings.AutoStandbyCleanEnabled, _appSettings.AutoStandbyFreeThresholdPercent);
        WindowsStartupService.SyncWithSetting(_appSettings.StartWithWindows);

        SourceInitialized += (_, _) =>
        {
            var helper = new WindowInteropHelper(this);
            EnsureTrayAndHook(helper.Handle);
        };
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        StateChanged += MainWindow_StateChanged;

        _ = CheckForUpdatesOnStartupAsync();
    }

    public void InitializeInTrayOnly()
    {
        var helper = new WindowInteropHelper(this);
        IntPtr hwnd = helper.EnsureHandle();
        EnsureTrayAndHook(hwnd);
        UpdateMonitorRunningState();
    }

    public void ForceExitFromSystem()
    {
        Dispatcher.Invoke(RealExitApplication);
    }

    private void UpdateMonitorRunningState()
    {
        if (_isExplicitExit)
        {
            _liveMonitor.Stop();
            return;
        }

        if (!_isMonitorSubscribed)
        {
            _isMonitorSubscribed = true;
            _liveMonitor.TelemetryUpdated += OnTelemetryUpdated;
        }

        bool shouldRun = IsVisible || _openPopoutCount > 0 || _appSettings.BackgroundTelemetryEnabled;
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

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootBorder.Padding = new Thickness(0);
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

        UpdateMonitorRunningState();
        Log("LiveHardwareMonitor state synchronized.");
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
        if (_appSettings.AutoStandbyCleanEnabled)
        {
            return T(
                $"CorePulse - Oto Standby: Açık (<%{_appSettings.AutoStandbyFreeThresholdPercent})",
                $"CorePulse - Auto Standby: On (<{_appSettings.AutoStandbyFreeThresholdPercent}%)");
        }
        return T("CorePulse - Donanım İzleme Merkezi", "CorePulse - Hardware Monitoring Center");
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
                ? T($"Otomatik Standby temizliği açıldı (Boş RAM < %{clamped}) ✓", $"Auto Standby cleaner enabled (Free RAM < {clamped}%) ✓")
                : T("Otomatik Standby temizliği kapatıldı", "Auto Standby cleaner disabled");
            SendToastToWeb(msg);
        }
    }

    private void SaveBackgroundTelemetrySetting(bool enabled)
    {
        _appSettings = _configService.LoadSettings();
        _appSettings.BackgroundTelemetryEnabled = enabled;
        _configService.SaveSettings(_appSettings);

        UpdateMonitorRunningState();
        SendFooterMetaToWeb();

        string msg = enabled
            ? T("Arka plan veri toplama açıldı ✓", "Background telemetry collector enabled ✓")
            : T("Arka plan veri toplama kapatıldı (tepside uyku)", "Background telemetry collector disabled (sleeps in tray)");
        SendToastToWeb(msg);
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

        SendToastToWeb(enabled
            ? T("Windows ile otomatik başlatma açıldı ✓", "Start with Windows enabled ✓")
            : T("Windows ile otomatik başlatma kapatıldı", "Start with Windows disabled"));
    }

    private void SaveLanguageSetting(string lang)
    {
        string normalized = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "tr";
        _appSettings = _configService.LoadSettings();
        _appSettings.Language = normalized;
        _configService.SaveSettings(_appSettings);

        _trayIcon?.UpdateTooltip(GetTrayTooltipText());
        SendFooterMetaToWeb();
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

    private static void HandleWmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
    {
        if (hwnd == IntPtr.Zero || lParam == IntPtr.Zero) return;
        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return;

        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo)) return;

        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        RECT rcWork = monitorInfo.rcWork;
        RECT rcMonitor = monitorInfo.rcMonitor;
        mmi.ptMaxPosition.X = Math.Abs(rcWork.Left - rcMonitor.Left);
        mmi.ptMaxPosition.Y = Math.Abs(rcWork.Top - rcMonitor.Top);
        mmi.ptMaxSize.X = Math.Abs(rcWork.Right - rcWork.Left);
        mmi.ptMaxSize.Y = Math.Abs(rcWork.Bottom - rcWork.Top);
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            HandleWmGetMinMaxInfo(hwnd, lParam);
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

            UpdateMonitorRunningState();
            SendHistorySnapshotToWeb();
            SendFooterMetaToWeb();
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

            var itemShow = new MenuItem { Header = T("📊 Göster / Aç", "📊 Show / Open") };
            itemShow.Click += (_, _) => ShowAndRestoreWindow();

            var itemRam = new MenuItem { Header = T("⚡ Standby Bellek Temizle", "⚡ Purge Standby Memory") };
            itemRam.Click += (_, _) =>
            {
                var res = MemoryOptimizer.PurgeStandbyMemory();
                SendToastToWeb(res.Message);
            };

            string autoStatusText = isAutoEnabled ? T("Açık", "On") : T("Kapalı", "Off");
            var itemAutoToggle = new MenuItem
            {
                Header = T($"🔄 Otomatik Standby Temizliği: {autoStatusText} (<%{currentThreshold})", $"🔄 Auto Standby Cleaner: {autoStatusText} (<{currentThreshold}%)"),
                IsCheckable = true,
                IsChecked = isAutoEnabled
            };
            itemAutoToggle.Click += (_, _) =>
            {
                SaveAutoStandbySettings(!isAutoEnabled, currentThreshold);
            };

            string thresholdHeader = totalGb > 0
                ? T($"🎯 Otomatik Temizlik Eşiği: <%{currentThreshold} (~{totalGb * currentThreshold / 100.0:F1} GB)", $"🎯 Auto Clean Threshold: <{currentThreshold}% (~{totalGb * currentThreshold / 100.0:F1} GB)")
                : T($"🎯 Otomatik Temizlik Eşiği: <%{currentThreshold}", $"🎯 Auto Clean Threshold: <{currentThreshold}%");
            var itemThresholdMenu = new MenuItem { Header = thresholdHeader };

            if (totalGb > 0)
            {
                double freeGb = snapshot.FreeAndZeroBytes / 1073741824.0;
                double standbyGb = snapshot.StandbyBytes / 1073741824.0;
                var infoItem = new MenuItem
                {
                    Header = T($"Boş RAM: %{snapshot.FreePercentOfTotal:F1} ({freeGb:F1} GB) • Standby: {standbyGb:F1} GB", $"Free RAM: {snapshot.FreePercentOfTotal:F1}% ({freeGb:F1} GB) • Standby: {standbyGb:F1} GB"),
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
                    ? T($"%{selectedPct}  (Boş RAM < ~{totalGb * selectedPct / 100.0:F1} GB)", $"{selectedPct}%  (Free RAM < ~{totalGb * selectedPct / 100.0:F1} GB)")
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
                    SendToastToWeb(T($"Otomatik Standby eşiği <%{selectedPct} olarak kaydedildi ✓", $"Auto Standby threshold saved as <{selectedPct}% ✓"));
                };
                itemThresholdMenu.Items.Add(presetItem);
            }

            if (!isPreset)
            {
                string customLabel = totalGb > 0
                    ? T($"%{currentThreshold}  (Özel • Boş RAM < ~{totalGb * currentThreshold / 100.0:F1} GB)", $"{currentThreshold}%  (Custom • Free RAM < ~{totalGb * currentThreshold / 100.0:F1} GB)")
                    : T($"%{currentThreshold}  (Özel)", $"{currentThreshold}%  (Custom)");
                var customCurrentItem = new MenuItem
                {
                    Header = customLabel,
                    IsCheckable = true,
                    IsChecked = true
                };
                itemThresholdMenu.Items.Add(customCurrentItem);
            }

            itemThresholdMenu.Items.Add(new Separator());

            var itemCustomThreshold = new MenuItem { Header = T("✏️ Özel Yüzde Gir (%1 - %50)...", "✏️ Custom Percentage (1% - 50%)...") };
            itemCustomThreshold.Click += (_, _) => ShowAutoStandbyThresholdDialog();
            itemThresholdMenu.Items.Add(itemCustomThreshold);

            bool bgEnabled = _appSettings.BackgroundTelemetryEnabled;
            string bgStatusText = bgEnabled ? T("Açık", "On") : T("Kapalı", "Off");
            var itemBgTelemetry = new MenuItem
            {
                Header = T($"📡 Arka Planda Veri Topla: {bgStatusText}", $"📡 Background Telemetry: {bgStatusText}"),
                IsCheckable = true,
                IsChecked = bgEnabled
            };
            itemBgTelemetry.Click += (_, _) =>
            {
                SaveBackgroundTelemetrySetting(!bgEnabled);
            };

            bool startWithWindows = _appSettings.StartWithWindows;
            string startupStatusText = startWithWindows ? T("Açık", "On") : T("Kapalı", "Off");
            var itemStartWithWindows = new MenuItem
            {
                Header = T($"🚀 Windows ile Başlat: {startupStatusText}", $"🚀 Start with Windows: {startupStatusText}"),
                IsCheckable = true,
                IsChecked = startWithWindows
            };
            itemStartWithWindows.Click += (_, _) =>
            {
                SaveStartWithWindowsSetting(!startWithWindows);
            };

            var itemExit = new MenuItem { Header = T("✕ Çıkış", "✕ Exit") };
            itemExit.Click += (_, _) => RealExitApplication();

            menu.Items.Add(itemShow);
            menu.Items.Add(new Separator());
            menu.Items.Add(itemRam);
            menu.Items.Add(itemAutoToggle);
            menu.Items.Add(itemThresholdMenu);
            menu.Items.Add(new Separator());
            menu.Items.Add(itemBgTelemetry);
            menu.Items.Add(itemStartWithWindows);
            menu.Items.Add(new Separator());
            menu.Items.Add(itemExit);

            menu.IsOpen = true;
        });
    }

    private static Button CreateDarkDialogButton(
        string content,
        System.Windows.Media.Brush bg,
        System.Windows.Media.Brush fg,
        System.Windows.Media.Brush borderBrush,
        Thickness borderThickness,
        System.Windows.Media.Brush? hoverBg = null)
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border), "bd");
        borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(contentFactory);
        template.VisualTree = borderFactory;

        var defaultHoverBg = hoverBg ?? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, defaultHoverBg, "bd"));
        template.Triggers.Add(hoverTrigger);

        var pressedTrigger = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressedTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85, "bd"));
        template.Triggers.Add(pressedTrigger);

        var disabledBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
        var disabledBorder = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
        var disabledFg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139));
        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(Border.BackgroundProperty, disabledBg, "bd"));
        disabledTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, disabledBorder, "bd"));
        disabledTrigger.Setters.Add(new Setter(Border.OpacityProperty, 0.65, "bd"));
        disabledTrigger.Setters.Add(new Setter(Control.ForegroundProperty, disabledFg));
        template.Triggers.Add(disabledTrigger);

        return new Button
        {
            Content = content,
            Background = bg,
            Foreground = fg,
            BorderBrush = borderBrush,
            BorderThickness = borderThickness,
            Template = template,
            Cursor = System.Windows.Input.Cursors.Hand
        };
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

        var closeBtn = CreateDarkDialogButton("✕", surfaceBg, textMuted, borderSlate, new Thickness(0));
        closeBtn.Width = 26;
        closeBtn.Height = 24;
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

        var cancelBtn = CreateDarkDialogButton("İptal", surfaceBg, textLight, borderSlate, new Thickness(1));
        cancelBtn.Width = 86;
        cancelBtn.Height = 30;
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.Click += (_, _) => dlg.Close();

        var cyanSaveHover = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 211, 238));
        var saveBtn = CreateDarkDialogButton("Kaydet", cyanHover, bgDark, cyanHover, new Thickness(0), cyanSaveHover);
        saveBtn.Width = 96;
        saveBtn.Height = 30;
        saveBtn.FontWeight = FontWeights.Bold;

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

    private void RealExitApplication(bool forceProcessExit = false)
    {
        if (_isExplicitExit) return;
        _isExplicitExit = true;
        try { _thresholdDialog?.Close(); } catch { }
        try { _updateDialog?.Close(); } catch { }
        _autoStandbyCleaner.Dispose();
        _trayIcon?.Dispose();
        _liveMonitor.Stop();
        _liveMonitor.Dispose();
        System.Windows.Application.Current.Shutdown();
        if (forceProcessExit)
        {
            Environment.Exit(0);
        }
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        if (_startupUpdateChecked) return;
        _startupUpdateChecked = true;

        try
        {
            await Task.Delay(2000).ConfigureAwait(false);
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 3, 4, 0);
            _lastUpdateResult = await UpdateService.CheckLatestReleaseAsync(ver).ConfigureAwait(false);
            SendFooterMetaToWeb();
        }
        catch { }
    }

    private void ShowUpdateDialog()
    {
        if (_updateDialog != null)
        {
            _updateDialog.Activate();
            return;
        }

        var currentVer = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 3, 4, 0);
        string currentVerText = $"v{currentVer.Major}.{currentVer.Minor}.{Math.Max(0, currentVer.Build)}";
        bool isMsi = UpdateService.IsMsiInstalled();

        var bgDark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 12, 20));
        var surfaceBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
        var borderSlate = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
        var textLight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240));
        var textMuted = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
        var cyanAccent = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 211, 238));
        var greenBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 211, 153));
        var redBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 113, 113));
        var primaryBtnBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 145, 178));

        var dlg = new Window
        {
            Title = T("CorePulse - Sürüm & Güncelleme", "CorePulse - Version & Updates"),
            Width = 480,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = false,
            Background = bgDark,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

        if (Icon != null) dlg.Icon = Icon;

        var cts = new CancellationTokenSource();
        _updateDialog = dlg;
        dlg.Closed += (_, _) =>
        {
            try { cts.Cancel(); cts.Dispose(); } catch { }
            _updateDialog = null;
        };

        var titleText = new TextBlock
        {
            Text = T("🚀 CorePulse Güncelleme Merkezi", "🚀 CorePulse Update Center"),
            Foreground = textLight,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        var closeBtn = CreateDarkDialogButton("✕", surfaceBg, textMuted, borderSlate, new Thickness(0));
        closeBtn.Width = 26;
        closeBtn.Height = 24;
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

        var infoText = new TextBlock
        {
            Text = $"{T("Mevcut Sürüm", "Current Version")}: {currentVerText}   •   {T("Paket Türü", "Package Type")}: {(isMsi ? T("MSI Kurulum", "MSI Setup") : "Portable")}",
            Foreground = textMuted,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var statusText = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = textLight,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };

        var notesBox = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 160,
            Background = surfaceBg,
            Foreground = textLight,
            BorderBrush = borderSlate,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 10)
        };

        var progressBar = new ProgressBar
        {
            Height = 8,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Visibility = Visibility.Collapsed,
            Background = surfaceBg,
            Foreground = cyanAccent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 6)
        };

        var progressLabel = new TextBlock
        {
            FontSize = 11,
            Foreground = cyanAccent,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var btnCheck = CreateDarkDialogButton(
            T("🔄 Yeniden Kontrol Et", "🔄 Check Again"),
            surfaceBg,
            textLight,
            borderSlate,
            new Thickness(1));
        btnCheck.Height = 30;
        btnCheck.Padding = new Thickness(12, 0, 12, 0);
        btnCheck.Margin = new Thickness(0, 0, 8, 0);

        var primaryHoverBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(6, 182, 212));
        var btnAction = CreateDarkDialogButton(
            isMsi ? T("⬇️ İndir ve Güncelle", "⬇️ Download & Update") : T("⬇️ Portable ZIP İndir", "⬇️ Download Portable ZIP"),
            primaryBtnBg,
            System.Windows.Media.Brushes.White,
            primaryBtnBg,
            new Thickness(0),
            primaryHoverBg);
        btnAction.Height = 30;
        btnAction.Padding = new Thickness(14, 0, 14, 0);
        btnAction.FontWeight = FontWeights.Bold;
        btnAction.Visibility = Visibility.Collapsed;
        btnAction.Margin = new Thickness(0, 0, 8, 0);

        string? downloadedFilePath = null;
        var btnOpenFolder = CreateDarkDialogButton(
            T("📂 Klasörü Aç", "📂 Open Folder"),
            surfaceBg,
            greenBrush,
            borderSlate,
            new Thickness(1));
        btnOpenFolder.Height = 30;
        btnOpenFolder.Padding = new Thickness(12, 0, 12, 0);
        btnOpenFolder.Visibility = Visibility.Collapsed;
        btnOpenFolder.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(downloadedFilePath) && File.Exists(downloadedFilePath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{downloadedFilePath}\"") { UseShellExecute = true });
                }
                catch { }
            }
        };

        void RenderResult(UpdateCheckResult? r)
        {
            if (r == null)
            {
                statusText.Foreground = textMuted;
                statusText.Text = T("GitHub sürümü kontrol ediliyor...", "Checking GitHub latest release...");
                notesBox.Text = string.Empty;
                btnAction.Visibility = Visibility.Collapsed;
                return;
            }

            if (!r.Success)
            {
                statusText.Foreground = textMuted;
                statusText.Text = T($"Sürüm kontrol edilemedi: {r.ErrorMessage}", $"Update check failed: {r.ErrorMessage}");
                notesBox.Text = r.ReleaseNotes;
                btnAction.Visibility = Visibility.Collapsed;
            }
            else if (r.UpdateAvailable)
            {
                statusText.Foreground = redBrush;
                statusText.Text = T(
                    $"Yeni sürüm mevcut: v{r.LatestVersion} (Mevcut: v{r.CurrentVersion})",
                    $"New version available: v{r.LatestVersion} (Current: v{r.CurrentVersion})");
                notesBox.Text = string.IsNullOrWhiteSpace(r.ReleaseNotes) ? r.ReleaseUrl : r.ReleaseNotes;

                string? dlUrl = isMsi ? r.MsiDownloadUrl : r.PortableDownloadUrl;
                btnAction.Visibility = !string.IsNullOrWhiteSpace(dlUrl) ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                statusText.Foreground = greenBrush;
                statusText.Text = T(
                    $"Uygulamanız güncel: v{r.CurrentVersion}",
                    $"Your app is up to date: v{r.CurrentVersion}");
                notesBox.Text = string.IsNullOrWhiteSpace(r.ReleaseNotes) ? r.ReleaseUrl : r.ReleaseNotes;
                btnAction.Visibility = Visibility.Collapsed;
            }
        }

        async Task RunCheckAsync()
        {
            btnCheck.IsEnabled = false;
            btnAction.IsEnabled = false;
            statusText.Foreground = textMuted;
            statusText.Text = T("GitHub üzerinden son sürüm kontrol ediliyor...", "Checking latest release on GitHub...");
            try
            {
                _lastUpdateResult = await UpdateService.CheckLatestReleaseAsync(currentVer, cts.Token);
                RenderResult(_lastUpdateResult);
                SendFooterMetaToWeb();
            }
            catch (OperationCanceledException) { }
            finally
            {
                btnCheck.IsEnabled = true;
                btnAction.IsEnabled = true;
            }
        }

        btnCheck.Click += async (_, _) => await RunCheckAsync();

        btnAction.Click += async (_, _) =>
        {
            var r = _lastUpdateResult;
            if (r == null || !r.UpdateAvailable) return;

            string? url = isMsi ? r.MsiDownloadUrl : r.PortableDownloadUrl;
            string fileName = isMsi
                ? (r.MsiFileName ?? $"CorePulse_v{r.LatestVersion}_Setup.msi")
                : (r.PortableFileName ?? $"CorePulse_v{r.LatestVersion}_Portable.zip");

            if (string.IsNullOrWhiteSpace(url)) return;

            string destPath;
            if (isMsi)
            {
                string updatesDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CorePulse", "Updates");
                destPath = Path.Combine(updatesDir, fileName);
            }
            else
            {
                var sfd = new SaveFileDialog
                {
                    Title = T("Portable ZIP Kayıt Konumu", "Save Portable ZIP"),
                    FileName = fileName,
                    Filter = "ZIP Archive (*.zip)|*.zip",
                    DefaultExt = ".zip"
                };
                if (sfd.ShowDialog(dlg) != true || string.IsNullOrWhiteSpace(sfd.FileName))
                    return;
                destPath = sfd.FileName;
            }

            btnCheck.IsEnabled = false;
            btnAction.IsEnabled = false;
            btnOpenFolder.Visibility = Visibility.Collapsed;
            progressBar.Visibility = Visibility.Visible;
            progressLabel.Visibility = Visibility.Visible;
            progressBar.Value = 0;
            progressLabel.Text = T("İndiriliyor: %0", "Downloading: 0%");

            try
            {
                var progress = new Progress<double>(pct =>
                {
                    progressBar.Value = pct;
                    progressLabel.Text = T($"İndiriliyor: %{pct:F0}", $"Downloading: {pct:F0}%");
                });

                await UpdateService.DownloadFileAsync(url, destPath, progress, cts.Token);
                downloadedFilePath = destPath;

                if (isMsi)
                {
                    progressLabel.Text = T("Uygulama kapatılıp güncelleme kuruluyor...", "Closing app and installing update...");
                    try
                    {
                        using var regKey = Registry.CurrentUser.CreateSubKey(@"Software\LuckyStrike\CorePulse");
                        regKey?.SetValue("ReopenVisibleAfterUpdate", 1, RegistryValueKind.DWord);
                    }
                    catch { }

                    Process.Start(new ProcessStartInfo("msiexec.exe", $"/i \"{destPath}\" /passive /norestart")
                    {
                        UseShellExecute = false
                    });
                    dlg.Close();
                    RealExitApplication(forceProcessExit: true);
                    return;
                }
                else
                {
                    progressLabel.Foreground = greenBrush;
                    progressLabel.Text = T($"İndirme tamamlandı: {destPath}", $"Download complete: {destPath}");
                    btnOpenFolder.Visibility = Visibility.Visible;
                    SendToastToWeb(T("Portable güncelleme indirildi ✓", "Portable update downloaded ✓"));
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                progressLabel.Foreground = redBrush;
                progressLabel.Text = T($"İndirme hatası: {ex.Message}", $"Download error: {ex.Message}");
            }
            finally
            {
                btnCheck.IsEnabled = true;
                btnAction.IsEnabled = true;
            }
        };

        var buttonsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttonsPanel.Children.Add(btnCheck);
        buttonsPanel.Children.Add(btnAction);
        buttonsPanel.Children.Add(btnOpenFolder);

        var bodyStack = new StackPanel { Margin = new Thickness(16, 14, 16, 16) };
        bodyStack.Children.Add(infoText);
        bodyStack.Children.Add(statusText);
        bodyStack.Children.Add(notesBox);
        bodyStack.Children.Add(progressBar);
        bodyStack.Children.Add(progressLabel);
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

        RenderResult(_lastUpdateResult);
        dlg.KeyDown += (_, args) => { if (args.Key == System.Windows.Input.Key.Escape) dlg.Close(); };

        dlg.Show();
        dlg.Activate();

        _ = RunCheckAsync();
    }

    private static void MigrateLegacyWebViewDataIfNeeded(string targetFolder)
    {
        try
        {
            if (Directory.Exists(targetFolder)) return;
            string legacyFolder = Path.Combine(Path.GetTempPath(), "CorePulse_WV2");
            if (!Directory.Exists(legacyFolder)) return;

            CopyDirectoryBestEffort(legacyFolder, targetFolder);
        }
        catch { }
    }

    private static void CopyDirectoryBestEffort(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            try
            {
                string destFile = Path.Combine(destDir, Path.GetFileName(file));
                File.Copy(file, destFile, overwrite: false);
            }
            catch { }
        }
        foreach (string subDir in Directory.GetDirectories(sourceDir))
        {
            try
            {
                string destSub = Path.Combine(destDir, Path.GetFileName(subDir));
                CopyDirectoryBestEffort(subDir, destSub);
            }
            catch { }
        }
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            Log("InitializeWebViewAsync started.");
            var dataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CorePulse",
                "WebView2");
            MigrateLegacyWebViewDataIfNeeded(dataFolder);
            Directory.CreateDirectory(dataFolder);

            _webViewEnv = await CoreWebView2Environment.CreateAsync(null, dataFolder);
            await MainWebView.EnsureCoreWebView2Async(_webViewEnv);
            Log("EnsureCoreWebView2Async finished.");

            MainWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            MainWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
#if DEBUG
            MainWebView.CoreWebView2.Settings.AreDevToolsEnabled = true;
#else
            MainWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
#endif

            MainWebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            MainWebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;

            MainWebView.CoreWebView2.NavigationCompleted += (s, e) =>
            {
                Log($"NavigationCompleted: IsSuccess={e.IsSuccess}, WebErrorStatus={e.WebErrorStatus}");
                _isWebViewReady = true;
                SendFooterMetaToWeb();
                SendHistorySnapshotToWeb();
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

            _openPopoutCount++;
            popWin.Closed += (_, _) =>
            {
                _openPopoutCount = Math.Max(0, _openPopoutCount - 1);
                UpdateMonitorRunningState();
            };

            popWin.SourceInitialized += (_, _) =>
            {
                var popHwnd = new WindowInteropHelper(popWin).Handle;
                var popSource = HwndSource.FromHwnd(popHwnd);
                popSource?.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if (msg == WM_GETMINMAXINFO)
                    {
                        HandleWmGetMinMaxInfo(h, lp);
                        handled = true;
                    }
                    return IntPtr.Zero;
                });
            };

            popWin.Show();
            UpdateMonitorRunningState();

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
                        Dispatcher.Invoke(() =>
                        {
                            Hide();
                            UpdateMonitorRunningState();
                        });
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
                    case "openUpdateDialog":
                        Dispatcher.Invoke(() => ShowUpdateDialog());
                        break;
                    case "installPawnIo":
                        _ = InstallPawnIoDriverAsync();
                        break;
                    case "setLanguage":
                        if (root.TryGetProperty("lang", out var langProp))
                        {
                            string newLang = langProp.GetString() ?? "tr";
                            Dispatcher.Invoke(() => SaveLanguageSetting(newLang));
                        }
                        break;
                    case "ready":
                        _isWebViewReady = true;
                        SendFooterMetaToWeb();
                        SendHistorySnapshotToWeb();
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
            string verText = ver != null ? $"v{ver.Major}.{ver.Minor}.{ver.Build}" : "v1.3.0";

            string updateStatus = "unknown";
            string latestVerText = verText;
            if (_lastUpdateResult is { Success: true } ur)
            {
                updateStatus = ur.UpdateAvailable ? "updateAvailable" : "upToDate";
                latestVerText = $"v{ur.LatestVersion}";
            }

            var payload = JsonSerializer.Serialize(new
            {
                version = verText,
                updateStatus,
                latestVersion = latestVerText,
                language = _appSettings.Language,
                backgroundTelemetryEnabled = _appSettings.BackgroundTelemetryEnabled,
                autoStandbyEnabled = _appSettings.AutoStandbyCleanEnabled,
                autoStandbyThreshold = _appSettings.AutoStandbyFreeThresholdPercent,
                pawnIoInstalled = _liveMonitor.IsKernelDriverAvailable
            });
            MainWebView.CoreWebView2.ExecuteScriptAsync($"if(window.updateFooterMeta) window.updateFooterMeta({payload});");
        });
    }

    private async Task InstallPawnIoDriverAsync()
    {
        if (_isInstallingPawnIo) return;
        _isInstallingPawnIo = true;
        bool isEn = string.Equals(_appSettings.Language, "en", StringComparison.OrdinalIgnoreCase);

        void NotifyWebState(string state, string msg)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_isWebViewReady && MainWebView?.CoreWebView2 != null)
                {
                    var sJson = JsonSerializer.Serialize(state);
                    var mJson = JsonSerializer.Serialize(msg);
                    MainWebView.CoreWebView2.ExecuteScriptAsync($"if(window.setPawnIoInstallState) window.setPawnIoInstallState({sJson}, {mJson});");
                }
            });
        }

        try
        {
            NotifyWebState("installing", T("PawnIO sürücüsü hazırlanıyor...", "Preparing PawnIO driver..."));

            var (ok, message) = await PawnIoDriverService.InstallLatestAsync(
                isEn,
                progress => NotifyWebState("installing", progress)).ConfigureAwait(false);

            if (ok)
            {
                await Task.Run(() => _liveMonitor.ReinitializeHardware()).ConfigureAwait(false);
                SendFooterMetaToWeb();
                string doneMsg = T("PawnIO sürücüsü kuruldu, donanım sensörleri aktif ✓", "PawnIO driver installed, hardware sensors active ✓");
                NotifyWebState("done", doneMsg);
                SendToastToWeb(doneMsg);
            }
            else
            {
                NotifyWebState("error", message);
                SendToastToWeb(message);
            }
        }
        catch (Exception ex)
        {
            string err = T($"PawnIO kurulumu başarısız: {ex.Message}", $"PawnIO installation failed: {ex.Message}");
            NotifyWebState("error", err);
            SendToastToWeb(err);
        }
        finally
        {
            _isInstallingPawnIo = false;
        }
    }

    private void SendHistorySnapshotToWeb()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_isWebViewReady || MainWebView?.CoreWebView2 == null)
                return;

            var hist = _liveMonitor.GetHistorySnapshot();
            if (hist.Count == 0) return;

            var payload = JsonSerializer.Serialize(hist);
            MainWebView.CoreWebView2.ExecuteScriptAsync($"if(window.applyTelemetryHistory) window.applyTelemetryHistory({payload});");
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
            UpdateMonitorRunningState();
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
