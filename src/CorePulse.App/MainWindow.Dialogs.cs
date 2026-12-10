using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using CorePulse.App.UI;
using CorePulse.App.UI.Controls;
using CorePulse.Core.Services;
using Microsoft.Win32;

namespace CorePulse.App;

public partial class MainWindow
{
    private Window? _thresholdDialog;
    private Window? _updateDialog;
    private bool _pawnInstalling;

    private static string T(string tr, string en) => Loc.T(tr, en);

    private void ShowTrayContextMenu()
    {
        Dispatcher.Invoke(() =>
        {
            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero) SetForegroundWindow(helper.Handle);

            var snapshot = MemoryOptimizer.GetMemoryListSnapshot();
            double totalGb = snapshot.TotalPhysicalBytes > 0 ? snapshot.TotalPhysicalBytes / 1073741824.0 : 0;
            int currentThreshold = _appSettings.AutoStandbyFreeThresholdPercent;
            bool isAutoEnabled = _appSettings.AutoStandbyCleanEnabled;

            var menu = new ContextMenu();

            var itemShow = new MenuItem { Header = T("📊 Göster / Aç", "📊 Show / Open") };
            itemShow.Click += (_, _) => ShowAndRestoreWindow();

            var itemRam = new MenuItem { Header = T("⚡ Standby Bellek Temizle", "⚡ Purge Standby Memory") };
            itemRam.Click += (_, _) => PurgeStandbyFromUi();

            string autoStatusText = isAutoEnabled ? T("Açık", "On") : T("Kapalı", "Off");
            var itemAutoToggle = new MenuItem
            {
                Header = T($"🔄 Otomatik Standby Temizliği: {autoStatusText} (<%{currentThreshold})", $"🔄 Auto Standby Cleaner: {autoStatusText} (<{currentThreshold}%)"),
                IsCheckable = true,
                IsChecked = isAutoEnabled
            };
            itemAutoToggle.Click += (_, _) => SaveAutoStandbySettings(!isAutoEnabled, currentThreshold);

            string thresholdHeader = totalGb > 0
                ? T($"🎯 Otomatik Temizlik Eşiği: <%{currentThreshold} (~{totalGb * currentThreshold / 100.0:F1} GB)", $"🎯 Auto Clean Threshold: <{currentThreshold}% (~{totalGb * currentThreshold / 100.0:F1} GB)")
                : T($"🎯 Otomatik Temizlik Eşiği: <%{currentThreshold}", $"🎯 Auto Clean Threshold: <{currentThreshold}%");
            var itemThresholdMenu = new MenuItem { Header = thresholdHeader };

            if (totalGb > 0)
            {
                double freeGb = snapshot.FreeAndZeroBytes / 1073741824.0;
                double standbyGb = snapshot.StandbyBytes / 1073741824.0;
                itemThresholdMenu.Items.Add(new MenuItem
                {
                    Header = T($"Boş RAM: %{snapshot.FreePercentOfTotal:F1} ({freeGb:F1} GB) • Standby: {standbyGb:F1} GB", $"Free RAM: {snapshot.FreePercentOfTotal:F1}% ({freeGb:F1} GB) • Standby: {standbyGb:F1} GB"),
                    IsEnabled = false
                });
                itemThresholdMenu.Items.Add(new Separator());
            }

            bool isPreset = false;
            foreach (int pct in new[] { 3, 5, 10, 15, 20 })
            {
                if (pct == currentThreshold) isPreset = true;
                int selPct = pct;
                string label = totalGb > 0
                    ? T($"%{selPct}  (Boş RAM < ~{totalGb * selPct / 100.0:F1} GB)", $"{selPct}%  (Free RAM < ~{totalGb * selPct / 100.0:F1} GB)")
                    : $"%{selPct}";
                var pItem = new MenuItem { Header = label, IsCheckable = true, IsChecked = currentThreshold == selPct };
                pItem.Click += (_, _) =>
                {
                    SaveAutoStandbySettings(_appSettings.AutoStandbyCleanEnabled, selPct, notifyToast: false);
                    ShowToast(T($"Otomatik Standby eşiği <%{selPct} olarak kaydedildi ✓", $"Auto Standby threshold saved as <{selPct}% ✓"));
                };
                itemThresholdMenu.Items.Add(pItem);
            }

            if (!isPreset)
            {
                itemThresholdMenu.Items.Add(new MenuItem
                {
                    Header = T($"%{currentThreshold} (Özel)", $"{currentThreshold}% (Custom)"),
                    IsCheckable = true,
                    IsChecked = true
                });
            }

            itemThresholdMenu.Items.Add(new Separator());
            var itemCustomThreshold = new MenuItem { Header = T("✏️ Özel Yüzde Gir (%1 - %50)...", "✏️ Custom Percentage (1% - 50%)...") };
            itemCustomThreshold.Click += (_, _) => ShowAutoStandbyThresholdDialog();
            itemThresholdMenu.Items.Add(itemCustomThreshold);

            // Arka plan & polling & tarihçe & tepsi ikonu
            bool bgEnabled = _appSettings.BackgroundTelemetryEnabled;
            var itemBgTelemetry = new MenuItem
            {
                Header = T($"📡 Arka Planda Veri Topla: {(bgEnabled ? "Açık" : "Kapalı")}", $"📡 Background Telemetry: {(bgEnabled ? "On" : "Off")}"),
                IsCheckable = true,
                IsChecked = bgEnabled
            };
            itemBgTelemetry.Click += (_, _) => SaveBackgroundTelemetrySetting(!bgEnabled);

            int curPoll = _appSettings.PollingIntervalMs;
            var itemPollingMenu = new MenuItem { Header = T($"⏱️ Yenileme Hızı ({(curPoll < 1000 ? $"{curPoll} ms" : $"{curPoll / 1000} sn")})", $"⏱️ Polling Rate ({(curPoll < 1000 ? $"{curPoll} ms" : $"{curPoll / 1000}s")})") };
            foreach (int pMs in new[] { 500, 1000, 2000, 5000 })
            {
                int sel = pMs;
                var pi = new MenuItem { Header = sel < 1000 ? $"{sel} ms" : $"{sel / 1000} {T("sn", "s")}", IsCheckable = true, IsChecked = curPoll == sel };
                pi.Click += (_, _) => SavePollingIntervalSetting(sel);
                itemPollingMenu.Items.Add(pi);
            }

            int curRet = _appSettings.HistoryRetentionMinutes;
            var itemRetMenu = new MenuItem { Header = T($"📈 Geçmiş Saklama ({curRet} dk)", $"📈 History Retention ({curRet}m)") };
            foreach (int m in new[] { 1, 5, 15, 30, 60, 120 })
            {
                int mins = m;
                var ri = new MenuItem { Header = $"{mins} " + T("dk", "min"), IsCheckable = true, IsChecked = curRet == mins };
                ri.Click += (_, _) => SaveHistoryRetentionSetting(mins);
                itemRetMenu.Items.Add(ri);
            }

            string curTrayMode = _appSettings.TrayIconMode ?? "logo";
            var itemTrayModeMenu = new MenuItem { Header = T("🌡️ Tepsi İkonu", "🌡️ Tray Icon") };
            foreach (var (mKey, mLabel) in new[]
            {
                ("logo", "CorePulse Logo"),
                ("cpu_temp", T("Canlı CPU Sıcaklık (°C)", "Live CPU Temp (°C)")),
                ("gpu_temp", T("Canlı GPU Sıcaklık (°C)", "Live GPU Temp (°C)")),
                ("cpu_usage", T("Canlı CPU Kullanım (%)", "Live CPU Usage (%)")),
                ("ram_usage", T("Canlı RAM Kullanım (%)", "Live RAM Usage (%)"))
            })
            {
                string sm = mKey;
                var mi = new MenuItem { Header = mLabel, IsCheckable = true, IsChecked = string.Equals(curTrayMode, sm, StringComparison.OrdinalIgnoreCase) };
                mi.Click += (_, _) => SaveTrayIconModeSetting(sm);
                itemTrayModeMenu.Items.Add(mi);
            }

            var itemBench = new MenuItem
            {
                Header = _benchmarkRunning
                    ? T("⏹️ Benchmark Oturumunu Durdur & Raporla", "⏹️ Stop Benchmark & Copy Report")
                    : T("⏱️ Benchmark Oturumu Başlat", "⏱️ Start Benchmark Session"),
                IsCheckable = true,
                IsChecked = _benchmarkRunning
            };
            itemBench.Click += (_, _) => ToggleBenchmarkSession();

            bool startWithWin = _appSettings.StartWithWindows;
            var itemStartup = new MenuItem
            {
                Header = T($"🚀 Windows ile Başlat: {(startWithWin ? "Açık" : "Kapalı")}", $"🚀 Start with Windows: {(startWithWin ? "On" : "Off")}"),
                IsCheckable = true,
                IsChecked = startWithWin
            };
            itemStartup.Click += (_, _) => SaveStartWithWindowsSetting(!startWithWin);

            var itemLogs = new MenuItem { Header = T("📂 Log Klasörünü Aç", "📂 Open Log Folder") };
            itemLogs.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{RollingFileLogger.Instance.LogDirectory}\"") { UseShellExecute = true }); }
                catch { }
            };

            var itemExit = new MenuItem { Header = T("✕ Çıkış", "✕ Exit") };
            itemExit.Click += (_, _) => RealExitApplication();

            menu.Items.Add(itemShow);
            int ctCount = _openPopouts.Count(w => w.IsClickThrough);
            if (ctCount > 0)
            {
                var itemUnlock = new MenuItem { Header = T($"🔓 Overlay Kilidini Aç ({ctCount})", $"🔓 Unlock Click-Through HUDs ({ctCount})") };
                itemUnlock.Click += (_, _) => UnlockAllClickThroughPopouts();
                menu.Items.Add(itemUnlock);
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(itemRam);
            menu.Items.Add(itemAutoToggle);
            menu.Items.Add(itemThresholdMenu);
            menu.Items.Add(new Separator());
            menu.Items.Add(itemBgTelemetry);
            menu.Items.Add(itemPollingMenu);
            menu.Items.Add(itemRetMenu);
            menu.Items.Add(itemTrayModeMenu);
            menu.Items.Add(itemBench);
            menu.Items.Add(itemStartup);
            menu.Items.Add(itemLogs);
            menu.Items.Add(new Separator());
            menu.Items.Add(itemExit);

            menu.IsOpen = true;
        });
    }

    private void ShowSingleCardQuickConfig(HardwareCardControl card)
    {
        var cfg = EnsureCardSetting(card.CardId);
        var bgDark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(13, 19, 31));
        var surfaceBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
        var borderSlate = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
        var cyan = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 211, 238));

        var dlg = new Window
        {
            Title = T($"Kart Ayarları: {card.CardId}", $"Card Settings: {card.CardId}"),
            Width = 340,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            Background = bgDark,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = IsVisible ? this : null
        };

        var box = new StackPanel { Margin = new Thickness(16) };
        box.Children.Add(new TextBlock { Text = $"⚙️ {card.CardId.ToUpperInvariant()}", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = cyan, Margin = new Thickness(0, 0, 0, 10) });

        var hideChk = new CheckBox { Content = T("Bu kartı standart görünümde gizle", "Hide this card in standard view"), IsChecked = cfg.IsHidden, Margin = new Thickness(0, 0, 0, 8) };
        var threshRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        threshRow.Children.Add(new TextBlock { Text = T("Kritik Eşik (>=): ", "Critical Threshold (>=): "), Foreground = System.Windows.Media.Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center });
        var threshBox = new TextBox { Width = 54, Text = ((int)cfg.CriticalThreshold).ToString(), TextAlignment = TextAlignment.Center };
        threshRow.Children.Add(threshBox);
        var alertChk = new CheckBox { Content = T("🔔 Kritik eşikte sesli alarm çal", "🔔 Sound alert on critical threshold"), IsChecked = cfg.AudioAlertEnabled, Margin = new Thickness(0, 0, 0, 14) };

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = CreateDarkDialogButton(T("İptal", "Cancel"), surfaceBg, System.Windows.Media.Brushes.LightGray, borderSlate, new Thickness(1));
        cancelBtn.Width = 76; cancelBtn.Height = 28; cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.Click += (_, _) => dlg.Close();

        var saveBtn = CreateDarkDialogButton(T("Kaydet", "Save"), cyan, bgDark, cyan, new Thickness(0));
        saveBtn.Width = 86; saveBtn.Height = 28; saveBtn.FontWeight = FontWeights.Bold;
        saveBtn.Click += (_, _) =>
        {
            cfg.IsHidden = hideChk.IsChecked == true;
            if (float.TryParse(threshBox.Text.Trim(), out float th))
                cfg.CriticalThreshold = Math.Clamp(th, 10, 200);
            cfg.AudioAlertEnabled = alertChk.IsChecked == true;

            card.CriticalThreshold = cfg.CriticalThreshold;
            card.AudioAlertEnabled = cfg.AudioAlertEnabled;
            card.Visibility = cfg.IsHidden ? Visibility.Collapsed : Visibility.Visible;
            if (!_isEditMode) _configService.SaveSettings(_appSettings);
            dlg.Close();
        };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(saveBtn);

        box.Children.Add(hideChk);
        box.Children.Add(threshRow);
        box.Children.Add(alertChk);
        box.Children.Add(btnRow);
        dlg.Content = new Border { Background = bgDark, BorderBrush = cyan, BorderThickness = new Thickness(1), Child = box };
        dlg.ShowDialog();
    }

    private void ShowAutoStandbyThresholdDialog()
    {
        if (_thresholdDialog != null) { _thresholdDialog.Activate(); return; }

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
            Title = T("CorePulse - Otomatik Standby Eşiği", "CorePulse - Auto Standby Threshold"),
            Width = 380,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            Background = bgDark,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        if (Icon != null) dlg.Icon = Icon;
        _thresholdDialog = dlg;
        dlg.Closed += (_, _) => _thresholdDialog = null;

        var titleText = new TextBlock { Text = T("⚡ Otomatik Standby Bellek Temizliği", "⚡ Auto Standby Memory Cleaner"), Foreground = textLight, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var closeBtn = CreateDarkDialogButton("✕", surfaceBg, textMuted, borderSlate, new Thickness(0));
        closeBtn.Width = 26; closeBtn.Height = 24;
        closeBtn.Click += (_, _) => dlg.Close();

        var headerGrid = new Grid { Margin = new Thickness(16, 12, 12, 10) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleText, 0); Grid.SetColumn(closeBtn, 1);
        headerGrid.Children.Add(titleText); headerGrid.Children.Add(closeBtn);

        var headerBorder = new Border { Background = bgDark, BorderBrush = borderSlate, BorderThickness = new Thickness(0, 0, 0, 1), Child = headerGrid };
        headerBorder.MouseLeftButtonDown += (_, args) => { if (args.LeftButton == System.Windows.Input.MouseButtonState.Pressed) try { dlg.DragMove(); } catch { } };

        var pctInput = new TextBox { Text = _appSettings.AutoStandbyFreeThresholdPercent.ToString(), Width = 90, Height = 32, FontSize = 14, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, MaxLength = 2 };
        var previewText = new TextBlock { FontSize = 11.5, Foreground = cyanAccent, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) };

        void UpdatePreview()
        {
            if (int.TryParse(pctInput.Text.Trim(), out int val) && val >= AutoStandbyCleanerService.MinThresholdPercent && val <= AutoStandbyCleanerService.MaxThresholdPercent)
            {
                previewText.Foreground = cyanAccent;
                previewText.Text = totalGb > 0
                    ? T($"Boş RAM < %{val} (~{totalGb * val / 100.0:F2} GB / {totalGb:F1} GB) olduğunda otomatik temizlenir.", $"Automatically cleans when Free RAM < {val}% (~{totalGb * val / 100.0:F2} GB / {totalGb:F1} GB).")
                    : T($"Boş RAM < %{val} olduğunda otomatik temizlenir.", $"Automatically cleans when Free RAM < {val}%.");
            }
            else
            {
                previewText.Foreground = errorBrush;
                previewText.Text = T("Lütfen 1 ile 50 arasında bir tam sayı girin.", "Please enter a whole number between 1 and 50.");
            }
        }
        pctInput.TextChanged += (_, _) => UpdatePreview();
        UpdatePreview();

        var enableCheckbox = new CheckBox { Content = T("Otomatik Standby temizliğini etkinleştir", "Enable automatic Standby cleaning"), IsChecked = _appSettings.AutoStandbyCleanEnabled, Margin = new Thickness(0, 0, 0, 14) };
        var cancelBtn = CreateDarkDialogButton(T("İptal", "Cancel"), surfaceBg, textLight, borderSlate, new Thickness(1));
        cancelBtn.Width = 86; cancelBtn.Height = 30; cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.Click += (_, _) => dlg.Close();

        var saveBtn = CreateDarkDialogButton(T("Kaydet", "Save"), cyanHover, bgDark, cyanHover, new Thickness(0));
        saveBtn.Width = 96; saveBtn.Height = 30; saveBtn.FontWeight = FontWeights.Bold;
        saveBtn.Click += (_, _) =>
        {
            if (!int.TryParse(pctInput.Text.Trim(), out int val) || val < AutoStandbyCleanerService.MinThresholdPercent || val > AutoStandbyCleanerService.MaxThresholdPercent)
            {
                UpdatePreview(); pctInput.Focus(); return;
            }
            bool en = enableCheckbox.IsChecked == true;
            SaveAutoStandbySettings(en, val, notifyToast: false);
            ShowToast(T($"Otomatik Standby ayarı kaydedildi (<%{val}) ✓", $"Auto Standby setting saved (<{val}%) ✓"));
            dlg.Close();
        };

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        btns.Children.Add(cancelBtn); btns.Children.Add(saveBtn);

        var body = new StackPanel { Margin = new Thickness(16) };
        body.Children.Add(new TextBlock { Text = T("Tetikleme Eşiği (%1 - %50):", "Trigger Threshold (1% - 50%):"), Foreground = textLight, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) });
        body.Children.Add(pctInput);
        body.Children.Add(previewText);
        body.Children.Add(enableCheckbox);
        body.Children.Add(btns);

        var root = new StackPanel();
        root.Children.Add(headerBorder);
        root.Children.Add(body);
        dlg.Content = new Border { Background = bgDark, BorderBrush = cyanAccent, BorderThickness = new Thickness(1), Child = root };
        dlg.Show();
    }

    private void ShowUpdateDialog()
    {
        if (_updateDialog != null) { _updateDialog.Activate(); return; }

        var currentVer = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(2, 0, 2, 0);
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
            Background = bgDark,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        if (Icon != null) dlg.Icon = Icon;

        var cts = new CancellationTokenSource();
        _updateDialog = dlg;
        dlg.Closed += (_, _) => { try { cts.Cancel(); cts.Dispose(); } catch { } _updateDialog = null; };

        var titleText = new TextBlock { Text = T("🚀 CorePulse Güncelleme Merkezi", "🚀 CorePulse Update Center"), Foreground = textLight, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var closeBtn = CreateDarkDialogButton("✕", surfaceBg, textMuted, borderSlate, new Thickness(0));
        closeBtn.Width = 26; closeBtn.Height = 24;
        closeBtn.Click += (_, _) => dlg.Close();

        var headerGrid = new Grid { Margin = new Thickness(16, 12, 12, 10) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleText, 0); Grid.SetColumn(closeBtn, 1);
        headerGrid.Children.Add(titleText); headerGrid.Children.Add(closeBtn);

        var headerBorder = new Border { Background = bgDark, BorderBrush = borderSlate, BorderThickness = new Thickness(0, 0, 0, 1), Child = headerGrid };
        headerBorder.MouseLeftButtonDown += (_, args) => { if (args.LeftButton == System.Windows.Input.MouseButtonState.Pressed) try { dlg.DragMove(); } catch { } };

        var infoText = new TextBlock { Text = $"{T("Mevcut Sürüm", "Current Version")}: {currentVerText}   •   {T("Paket Türü", "Package Type")}: {(isMsi ? T("MSI Kurulum", "MSI Setup") : "Portable")}", Foreground = textMuted, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
        var statusText = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = textLight, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        var notesBox = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 160, Background = surfaceBg, Foreground = textLight, BorderBrush = borderSlate, BorderThickness = new Thickness(1), Padding = new Thickness(10), FontSize = 11.5, Margin = new Thickness(0, 0, 0, 10) };
        var progressBar = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed, Background = surfaceBg, Foreground = cyanAccent, BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 0, 6) };
        var progressLabel = new TextBlock { FontSize = 11, Foreground = cyanAccent, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };

        var btnCheck = CreateDarkDialogButton(T("🔄 Yeniden Kontrol Et", "🔄 Check Again"), surfaceBg, textLight, borderSlate, new Thickness(1));
        btnCheck.Height = 30; btnCheck.Padding = new Thickness(12, 0, 12, 0); btnCheck.Margin = new Thickness(0, 0, 8, 0);

        var btnAction = CreateDarkDialogButton(isMsi ? T("⬇️ İndir ve Güncelle", "⬇️ Download & Update") : T("⬇️ Portable ZIP İndir", "⬇️ Download Portable ZIP"), primaryBtnBg, System.Windows.Media.Brushes.White, primaryBtnBg, new Thickness(0));
        btnAction.Height = 30; btnAction.Padding = new Thickness(14, 0, 14, 0); btnAction.FontWeight = FontWeights.Bold; btnAction.Visibility = Visibility.Collapsed; btnAction.Margin = new Thickness(0, 0, 8, 0);

        string? downloadedFilePath = null;
        var btnOpenFolder = CreateDarkDialogButton(T("📂 Klasörü Aç", "📂 Open Folder"), surfaceBg, greenBrush, borderSlate, new Thickness(1));
        btnOpenFolder.Height = 30; btnOpenFolder.Padding = new Thickness(12, 0, 12, 0); btnOpenFolder.Visibility = Visibility.Collapsed;
        btnOpenFolder.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(downloadedFilePath) && File.Exists(downloadedFilePath))
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{downloadedFilePath}\"") { UseShellExecute = true }); } catch { }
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
                statusText.Text = T($"Yeni sürüm mevcut: v{r.LatestVersion} (Mevcut: v{r.CurrentVersion})", $"New version available: v{r.LatestVersion} (Current: v{r.CurrentVersion})");
                notesBox.Text = string.IsNullOrWhiteSpace(r.ReleaseNotes) ? r.ReleaseUrl : r.ReleaseNotes;
                btnAction.Visibility = !string.IsNullOrWhiteSpace(isMsi ? r.MsiDownloadUrl : r.PortableDownloadUrl) ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                statusText.Foreground = greenBrush;
                statusText.Text = T($"Uygulamanız güncel: v{r.CurrentVersion}", $"Your app is up to date: v{r.CurrentVersion}");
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
                SyncFooterMeta();
            }
            catch (OperationCanceledException) { }
            finally { btnCheck.IsEnabled = true; btnAction.IsEnabled = true; }
        }

        btnCheck.Click += async (_, _) => await RunCheckAsync();
        btnAction.Click += async (_, _) =>
        {
            var r = _lastUpdateResult;
            if (r == null || !r.UpdateAvailable) return;
            string? url = isMsi ? r.MsiDownloadUrl : r.PortableDownloadUrl;
            string fileName = isMsi ? (r.MsiFileName ?? $"CorePulse_v{r.LatestVersion}_Setup.msi") : (r.PortableFileName ?? $"CorePulse_v{r.LatestVersion}_Portable.zip");
            if (string.IsNullOrWhiteSpace(url)) return;

            string destPath;
            if (isMsi)
            {
                string updatesDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CorePulse", "Updates");
                destPath = Path.Combine(updatesDir, fileName);
            }
            else
            {
                var sfd = new SaveFileDialog { Title = T("Portable ZIP Kayıt Konumu", "Save Portable ZIP"), FileName = fileName, Filter = "ZIP Archive (*.zip)|*.zip", DefaultExt = ".zip" };
                if (sfd.ShowDialog(dlg) != true || string.IsNullOrWhiteSpace(sfd.FileName)) return;
                destPath = sfd.FileName;
            }

            btnCheck.IsEnabled = false; btnAction.IsEnabled = false;
            progressBar.Visibility = Visibility.Visible; progressLabel.Visibility = Visibility.Visible;
            try
            {
                var progress = new Progress<double>(pct => { progressBar.Value = pct; progressLabel.Text = T($"İndiriliyor: %{pct:F0}", $"Downloading: {pct:F0}%"); });
                await UpdateService.DownloadFileAsync(url, destPath, progress, cts.Token);
                downloadedFilePath = destPath;
                if (isMsi)
                {
                    try { using var rk = Registry.CurrentUser.CreateSubKey(@"Software\LuckyStrike\CorePulse"); rk?.SetValue("ReopenVisibleAfterUpdate", 1, RegistryValueKind.DWord); } catch { }
                    var msiProc = Process.Start(new ProcessStartInfo("msiexec.exe", $"/i \"{destPath}\" /passive /norestart") { UseShellExecute = false });
                    if (msiProc == null) throw new InvalidOperationException(T("msiexec başlatılamadı.", "Failed to start msiexec."));
                    dlg.Close();
                    RealExitApplication(forceProcessExit: true);
                    return;
                }
                progressLabel.Foreground = greenBrush;
                progressLabel.Text = T($"İndirme tamamlandı: {destPath}", $"Download complete: {destPath}");
                btnOpenFolder.Visibility = Visibility.Visible;
                ShowToast(T("Portable güncelleme indirildi ✓", "Portable update downloaded ✓"));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                RollingFileLogger.Error("Güncelleme indirme hatası", ex);
                progressLabel.Foreground = redBrush;
                progressLabel.Text = T($"İndirme hatası: {ex.Message}", $"Download error: {ex.Message}");
            }
            finally { btnCheck.IsEnabled = true; btnAction.IsEnabled = true; }
        };

        var buttonsPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttonsPanel.Children.Add(btnCheck);
        buttonsPanel.Children.Add(btnAction);
        buttonsPanel.Children.Add(btnOpenFolder);

        var bodyStack = new StackPanel { Margin = new Thickness(16, 14, 16, 16) };
        bodyStack.Children.Add(infoText); bodyStack.Children.Add(statusText); bodyStack.Children.Add(notesBox);
        bodyStack.Children.Add(progressBar); bodyStack.Children.Add(progressLabel); bodyStack.Children.Add(buttonsPanel);

        var rootStack = new StackPanel();
        rootStack.Children.Add(headerBorder); rootStack.Children.Add(bodyStack);
        dlg.Content = new Border { Background = bgDark, BorderBrush = cyanAccent, BorderThickness = new Thickness(1), Child = rootStack };
        dlg.KeyDown += (_, args) => { if (args.Key == System.Windows.Input.Key.Escape) dlg.Close(); };
        RenderResult(_lastUpdateResult);
        dlg.Show();
        _ = RunCheckAsync();
    }

    private async Task InstallPawnIoDriverAsync()
    {
        if (_pawnInstalling) return;
        _pawnInstalling = true;
        BtnInstallPawnIo.IsEnabled = false;
        BtnInstallPawnIo.Content = T("İndiriliyor ve kuruluyor...", "Downloading & installing...");
        try
        {
            var result = await PawnIoDriverService.InstallLatestAsync(
                Loc.IsEn,
                status => Dispatcher.BeginInvoke(() => BtnInstallPawnIo.Content = status));
            if (result.Success)
            {
                _liveMonitor.ReinitializeHardware();
                ShowToast(result.Message);
                PawnIoBanner.Visibility = Visibility.Collapsed;
            }
            else
            {
                ShowToast(result.Message);
            }
        }
        catch (Exception ex)
        {
            RollingFileLogger.Error("PawnIO kurulum hatası", ex);
            ShowToast(T($"PawnIO kurulum hatası: {ex.Message}", $"PawnIO setup error: {ex.Message}"));
        }
        finally
        {
            _pawnInstalling = false;
            BtnInstallPawnIo.IsEnabled = true;
            BtnInstallPawnIo.Content = T("Sürücüyü Kur", "Install Driver");
        }
    }

    private void ExportProfileToFile()
    {
        try
        {
            var sfd = new SaveFileDialog
            {
                Title = T("CorePulse Profilini Dışa Aktar", "Export CorePulse Profile"),
                FileName = $"corepulse_profile_{DateTime.Now:yyyyMMdd}.json",
                Filter = "JSON File (*.json)|*.json",
                DefaultExt = ".json"
            };
            if (sfd.ShowDialog(this) != true) return;
            var json = JsonSerializer.Serialize(_appSettings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(sfd.FileName, json);
            ShowToast(T("Profil dışa aktarıldı ✓", "Profile exported ✓"));
        }
        catch (Exception ex)
        {
            RollingFileLogger.Error("Profil dışa aktarma hatası", ex);
            ShowToast(T($"Profil kaydedilemedi: {ex.Message}", $"Profile export error: {ex.Message}"));
        }
    }

    private void ImportProfileFromFile()
    {
        try
        {
            var ofd = new OpenFileDialog
            {
                Title = T("CorePulse Profilini İçe Aktar", "Import CorePulse Profile"),
                Filter = "JSON File (*.json)|*.json"
            };
            if (ofd.ShowDialog(this) != true) return;
            var raw = File.ReadAllText(ofd.FileName);
            var imported = JsonSerializer.Deserialize<CorePulse.Core.Models.AppSettings>(raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (imported == null) throw new InvalidDataException("Empty profile.");

            _appSettings.PollingIntervalMs = ConfigService.NormalizePollingInterval(imported.PollingIntervalMs);
            _appSettings.HistoryRetentionMinutes = ConfigService.NormalizeHistoryRetentionMinutes(imported.HistoryRetentionMinutes);
            _appSettings.UiZoomFactor = ConfigService.NormalizeUiZoomFactor(imported.UiZoomFactor);
            _appSettings.TrayIconMode = ConfigService.NormalizeTrayIconMode(imported.TrayIconMode);
            _appSettings.CardSettings = imported.CardSettings ?? _appSettings.CardSettings;
            _appSettings.CustomHuds = imported.CustomHuds ?? _appSettings.CustomHuds;
            _appSettings.GameHudRules = imported.GameHudRules ?? _appSettings.GameHudRules;
            _configService.SaveSettings(_appSettings);

            _liveMonitor.SetPollingInterval(_appSettings.PollingIntervalMs);
            _liveMonitor.SetHistoryRetentionMinutes(_appSettings.HistoryRetentionMinutes);
            ApplyZoom(_appSettings.UiZoomFactor, saveToConfig: false);
            ApplyCardSettingsAndOrder();
            RenderCustomHudsManagerList();
            SyncGameWatcherTimer();
            ShowToast(T("Profil başarıyla içe aktarıldı ✓", "Profile imported successfully ✓"));
        }
        catch (Exception ex)
        {
            RollingFileLogger.Error("Profil içe aktarma hatası", ex);
            ShowToast(T($"Profil içe aktarma hatası: {ex.Message}", $"Profile import error: {ex.Message}"));
        }
    }

    private void CopySessionSummaryToClipboard()
    {
        var t = _lastTelemetrySnapshot;
        if (t == null)
        {
            ShowToast(T("Henüz sensör verisi yok.", "No sensor data yet."));
            return;
        }

        string Val(string k) => t.TryGetValue(k, out var sv) && sv.Value != "—"
            ? (string.IsNullOrEmpty(sv.Unit) ? sv.Value : $"{sv.Value} {sv.Unit}")
            : "—";

        string Pk(string k, string unit) => _sessionPeaks.TryGetValue(k, out var pr)
            ? $"{pr.Min:F1}{unit} / {pr.Max:F1}{unit}"
            : "—";

        var lines = new[]
        {
            $"## CorePulse v2.1.0 — {T("Oturum Telemetri Özeti", "Session Telemetry Summary")}",
            $"- **CPU:** {Val("hw_cpu_name")} | {Val("cpu_temp")} | {Val("cpu_usage")} | {Val("cpu_clock")} | {Val("cpu_power")} (Peak: {Pk("cpu_temp", "°C")} / {Pk("cpu_power", "W")})",
            $"- **GPU:** {Val("hw_gpu_name")} | {Val("gpu_temp")} | {Val("gpu_usage")} | {Val("gpu_power")} (Peak: {Pk("gpu_temp", "°C")} / {Pk("gpu_power", "W")})",
            $"- **RAM:** {Val("hw_ram_name")} | {Val("ram_used")} / {Val("ram_usage")} | {Val("ram_temp")}",
            $"- **Timestamp:** {DateTime.Now:yyyy-MM-dd HH:mm:ss}"
        };

        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            ShowToast(T("Oturum özeti panoya kopyalandı ✓", "Session summary copied to clipboard ✓"));
        }
        catch (Exception ex)
        {
            RollingFileLogger.Warn($"Panoya kopyalama uyarısı: {ex.Message}");
        }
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
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        template.VisualTree = bd;

        var defHover = hoverBg ?? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
        var hTrig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hTrig.Setters.Add(new Setter(Border.BackgroundProperty, defHover, "bd"));
        template.Triggers.Add(hTrig);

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
}
