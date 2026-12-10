using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CorePulse.App.UI;
using CorePulse.App.UI.Controls;
using CorePulse.Core.Models;
using CorePulse.Core.Services;

namespace CorePulse.App;

public partial class MainWindow
{
    private readonly List<HardwareCardControl> _allStandardCards = new();
    private readonly Dictionary<string, HardwareCardControl> _cardById = new(StringComparer.OrdinalIgnoreCase);

    // CPU
    private HardwareCardControl _cpuCard = null!;
    private CircularGauge _cpuTempGauge = null!;
    private CircularGauge _cpuUsageGauge = null!;
    private MetricBarSlot _cpuClockBar = null!;
    private MetricBarSlot _cpuMaxCoreBar = null!;
    private MetricTileSlot _cpuHotCoreTile = null!;
    private MetricTileSlot _cpuPowerTile = null!;
    private SparklineStrip _cpuSpark = null!;

    // GPU
    private HardwareCardControl _gpuCard = null!;
    private CircularGauge _gpuTempGauge = null!;
    private CircularGauge _gpuUsageGauge = null!;
    private MetricBarSlot _gpuClockBar = null!;
    private MetricBarSlot _gpuVramBar = null!;
    private MetricTileSlot _gpuHotspotTile = null!;
    private MetricTileSlot _gpuPowerTile = null!;
    private SparklineStrip _gpuSpark = null!;

    // iGPU
    private HardwareCardControl _igpuCard = null!;
    private CircularGauge _igpuTempGauge = null!;
    private CircularGauge _igpuUsageGauge = null!;
    private MetricBarSlot _igpuClockBar = null!;
    private MetricBarSlot _igpuVramBar = null!;
    private MetricTileSlot _igpuPowerTile = null!;
    private MetricTileSlot _igpuMemClockTile = null!;
    private SparklineStrip _igpuSpark = null!;

    // RAM
    private HardwareCardControl _ramCard = null!;
    private CircularGauge _ramTempGauge = null!;
    private CircularGauge _ramUsageGauge = null!;
    private MetricBarSlot _ramUsedBar = null!;
    private MetricBarSlot _ramFreeBar = null!;
    private MetricTileSlot _ramFreqTile = null!;
    private MetricTileSlot _ramCommitTile = null!;
    private SparklineStrip _ramSpark = null!;

    // Cooling
    private HardwareCardControl _coolerCard = null!;
    private StackPanel _coolerBarsHost = null!;
    private readonly List<MetricBarSlot> _coolerFanBars = new();

    // Motherboard Temps
    private HardwareCardControl _mbTempsCard = null!;
    private MetricBarSlot _mbVrmBar = null!;
    private MetricBarSlot _mbChipsetBar = null!;
    private MetricBarSlot _mbPcieBar = null!;
    private MetricBarSlot _mbBoardBar = null!;

    // Motherboard Voltages
    private HardwareCardControl _mbVoltCard = null!;
    private readonly List<(string Key, string LabelTr, string LabelEn, MetricBarSlot Slot)> _mbVoltRows = new();

    // Storage 1..6
    private sealed class StorageCardSlotSet
    {
        public int Index { get; init; }
        public HardwareCardControl Card { get; init; } = null!;
        public CircularGauge TempGauge { get; init; } = null!;
        public CircularGauge UsageGauge { get; init; } = null!;
        public MetricBarSlot ReadBar { get; init; } = null!;
        public MetricBarSlot WriteBar { get; init; } = null!;
        public MetricTileSlot HealthTile { get; init; } = null!;
        public MetricTileSlot FreeTile { get; init; } = null!;
    }
    private readonly Dictionary<int, StorageCardSlotSet> _storageCards = new();

    // Network LAN & Wi-Fi
    private HardwareCardControl _lanCard = null!;
    private CircularGauge _lanDownGauge = null!;
    private CircularGauge _lanUpGauge = null!;
    private MetricBarSlot _lanPingBar = null!;
    private MetricBarSlot _lanPpsBar = null!;
    private MetricTileSlot _lanLossTile = null!;
    private MetricTileSlot _lanSpeedTile = null!;
    private SparklineStrip _lanSpark = null!;

    private HardwareCardControl _wifiCard = null!;
    private CircularGauge _wifiDownGauge = null!;
    private CircularGauge _wifiUpGauge = null!;
    private MetricBarSlot _wifiPingBar = null!;
    private MetricBarSlot _wifiPpsBar = null!;
    private MetricTileSlot _wifiSigTile = null!;
    private MetricTileSlot _wifiSpeedTile = null!;
    private SparklineStrip _wifiSpark = null!;

    // Session Min/Max peaks for sparkline badges & Markdown summary
    private sealed class PeakRecord
    {
        public double Min = double.MaxValue;
        public double Max = double.MinValue;
    }
    private readonly Dictionary<string, PeakRecord> _sessionPeaks = new(StringComparer.OrdinalIgnoreCase);

    private void BuildStandardDashboardCards()
    {
        _allStandardCards.Clear();
        _cardById.Clear();
        _storageCards.Clear();
        _mbVoltRows.Clear();
        StandardCardsGrid.Children.Clear();

        BuildCpuCard();
        BuildGpuCard();
        BuildIgpuCard();
        BuildRamCard();
        BuildCoolingCard();
        BuildMbTempsCard();
        BuildMbVoltagesCard();
        EnsureStorageCard(1, permanent: true);
        EnsureStorageCard(2, permanent: true);
        BuildLanCard();
        BuildWifiCard();

        ApplyCardSettingsAndOrder();
        ApplyLocalizedCardLabels();
    }

    private HardwareCardControl RegisterCard(string id, string catTr, string catEn, string defModel)
    {
        var card = new HardwareCardControl(id, Loc.T(catTr, catEn), defModel);
        card.SpanChanged += (c, span) =>
        {
            EnsureCardSetting(c.CardId).SpanMode = span;
            StandardCardsGrid.InvalidateMeasure();
            if (!_isEditMode) _configService.SaveSettings(_appSettings);
        };
        card.MoveRequested += (c, delta) => MoveCardOrder(c, delta);
        card.SettingsRequested += c => ShowSingleCardQuickConfig(c);
        card.AlertTriggered += OnCardAlertTriggered;

        _allStandardCards.Add(card);
        _cardById[id] = card;
        StandardCardsGrid.Children.Add(card);
        return card;
    }

    private void BuildCpuCard()
    {
        _cpuCard = RegisterCard("cpu", "İŞLEMCİ", "PROCESSOR", "CPU");
        _cpuCard.AddHeaderActionButton("📋", Loc.T("En Çok CPU Kullanan İşlemler", "Top CPU Processes"), () => OpenTopProcessesModal("cpu"));

        _cpuTempGauge = new CircularGauge(Loc.T("CPU Sıcaklık", "CPU Temp"));
        _cpuUsageGauge = new CircularGauge(Loc.T("CPU Kullanım", "CPU Usage"));
        _cpuCard.ContentPanel.Children.Add(MakeTwoColRow(_cpuTempGauge, _cpuUsageGauge));

        _cpuClockBar = new MetricBarSlot(Loc.T("Frekans", "Clock Speed"), showDot: false, showBar: true);
        _cpuMaxCoreBar = new MetricBarSlot(Loc.T("En Yoğun Çekirdek", "Peak Core Load"), showDot: false, showBar: true);
        _cpuCard.ContentPanel.Children.Add(_cpuClockBar);
        _cpuCard.ContentPanel.Children.Add(_cpuMaxCoreBar);

        _cpuHotCoreTile = new MetricTileSlot(Loc.T("En Sıcak Çekirdek", "Hottest Core"));
        _cpuPowerTile = new MetricTileSlot(Loc.T("Güç Tüketimi", "Power Draw"));
        _cpuCard.ContentPanel.Children.Add(MakeTwoColRow(_cpuHotCoreTile, _cpuPowerTile));

        _cpuSpark = new SparklineStrip("cpu_usage", Loc.T("Yük Trendi", "Load Trend"), ColorGradeHelper.EmeraldBrush);
        _cpuSpark.StripClicked += OpenChartDetailModal;
        _cpuSpark.ResetPeaksClicked += ResetSessionPeaks;
        _cpuCard.ContentPanel.Children.Add(_cpuSpark);
    }

    private void BuildGpuCard()
    {
        _gpuCard = RegisterCard("gpu", "EKRAN KARTI", "GRAPHICS (GPU)", "GPU");

        _gpuTempGauge = new CircularGauge(Loc.T("GPU Sıcaklık", "GPU Temp"));
        _gpuUsageGauge = new CircularGauge(Loc.T("GPU Kullanım", "GPU Usage"));
        _gpuCard.ContentPanel.Children.Add(MakeTwoColRow(_gpuTempGauge, _gpuUsageGauge));

        _gpuClockBar = new MetricBarSlot(Loc.T("Frekans", "Core Clock"), showDot: false, showBar: true);
        _gpuVramBar = new MetricBarSlot(Loc.T("VRAM Kullanımı", "VRAM Usage"), showDot: false, showBar: true);
        _gpuCard.ContentPanel.Children.Add(_gpuClockBar);
        _gpuCard.ContentPanel.Children.Add(_gpuVramBar);

        _gpuHotspotTile = new MetricTileSlot(Loc.T("Hotspot Sıcaklığı", "Hotspot Temp"));
        _gpuPowerTile = new MetricTileSlot(Loc.T("Güç Tüketimi", "Power Draw"));
        _gpuCard.ContentPanel.Children.Add(MakeTwoColRow(_gpuHotspotTile, _gpuPowerTile));

        _gpuSpark = new SparklineStrip("gpu_usage", Loc.T("Yük Trendi", "Load Trend"), ColorGradeHelper.CyanBrush);
        _gpuSpark.StripClicked += OpenChartDetailModal;
        _gpuSpark.ResetPeaksClicked += ResetSessionPeaks;
        _gpuCard.ContentPanel.Children.Add(_gpuSpark);
    }

    private void BuildIgpuCard()
    {
        _igpuCard = RegisterCard("igpu", "DAHİLİ GPU (iGPU)", "INTEGRATED GPU", "iGPU");
        _igpuCard.Visibility = Visibility.Collapsed;

        _igpuTempGauge = new CircularGauge(Loc.T("iGPU Sıcaklık", "iGPU Temp"));
        _igpuUsageGauge = new CircularGauge(Loc.T("iGPU Kullanım", "iGPU Usage"));
        _igpuCard.ContentPanel.Children.Add(MakeTwoColRow(_igpuTempGauge, _igpuUsageGauge));

        _igpuClockBar = new MetricBarSlot(Loc.T("iGPU Frekans", "iGPU Clock"));
        _igpuVramBar = new MetricBarSlot(Loc.T("Paylaşımlı VRAM", "Shared VRAM"));
        _igpuCard.ContentPanel.Children.Add(_igpuClockBar);
        _igpuCard.ContentPanel.Children.Add(_igpuVramBar);

        _igpuPowerTile = new MetricTileSlot(Loc.T("iGPU Güç", "iGPU Power"));
        _igpuMemClockTile = new MetricTileSlot(Loc.T("Bellek Frekansı", "Mem Clock"));
        _igpuCard.ContentPanel.Children.Add(MakeTwoColRow(_igpuPowerTile, _igpuMemClockTile));

        _igpuSpark = new SparklineStrip("igpu_usage", Loc.T("Yük Trendi", "Load Trend"), ColorGradeHelper.EmeraldBrush);
        _igpuSpark.StripClicked += OpenChartDetailModal;
        _igpuSpark.ResetPeaksClicked += ResetSessionPeaks;
        _igpuCard.ContentPanel.Children.Add(_igpuSpark);
    }

    private void BuildRamCard()
    {
        _ramCard = RegisterCard("ram", "BELLEK", "MEMORY", "RAM");
        _ramCard.AddHeaderActionButton("⚡", Loc.T("Standby Belleği Temizle", "Purge Standby Memory"), PurgeStandbyFromUi);
        _ramCard.AddHeaderActionButton("📋", Loc.T("En Çok RAM Kullanan İşlemler", "Top RAM Processes"), () => OpenTopProcessesModal("ram"));

        _ramTempGauge = new CircularGauge(Loc.T("RAM Sıcaklık", "RAM Temp"));
        _ramUsageGauge = new CircularGauge(Loc.T("RAM Kullanım", "RAM Usage"));
        _ramCard.ContentPanel.Children.Add(MakeTwoColRow(_ramTempGauge, _ramUsageGauge));

        _ramUsedBar = new MetricBarSlot(Loc.T("Kullanılan Bellek", "Used Memory"));
        _ramFreeBar = new MetricBarSlot(Loc.T("Boş Bellek", "Free Memory"));
        _ramCard.ContentPanel.Children.Add(_ramUsedBar);
        _ramCard.ContentPanel.Children.Add(_ramFreeBar);

        _ramFreqTile = new MetricTileSlot(Loc.T("Bellek Frekansı", "Memory Speed"));
        _ramCommitTile = new MetricTileSlot(Loc.T("Pagefile Kullanımı", "Commit Memory"));
        _ramCard.ContentPanel.Children.Add(MakeTwoColRow(_ramFreqTile, _ramCommitTile));

        _ramSpark = new SparklineStrip("ram_usage", Loc.T("RAM Trendi", "RAM Trend"), ColorGradeHelper.CyanBrush);
        _ramSpark.StripClicked += OpenChartDetailModal;
        _ramSpark.ResetPeaksClicked += ResetSessionPeaks;
        _ramCard.ContentPanel.Children.Add(_ramSpark);
    }

    private void BuildCoolingCard()
    {
        _coolerCard = RegisterCard("cooler", "SOĞUTMA & FANLAR", "COOLING & FANS", Loc.T("Fan Grubu", "Fan Group"));
        _coolerBarsHost = new StackPanel();
        _coolerCard.ContentPanel.Children.Add(_coolerBarsHost);
    }

    private void BuildMbTempsCard()
    {
        _mbTempsCard = RegisterCard("mb-temps", "ANAKART SICAKLIKLARI", "MOTHERBOARD TEMPS", "Anakart");
        _mbVrmBar = new MetricBarSlot("VRM (MOSFET)", showDot: true, showBar: false);
        _mbChipsetBar = new MetricBarSlot(Loc.T("Yonga Seti (Chipset)", "Chipset"), showDot: true, showBar: false);
        _mbPcieBar = new MetricBarSlot(Loc.T("PCIe Yuvası", "PCIe Slot"), showDot: true, showBar: false);
        _mbBoardBar = new MetricBarSlot(Loc.T("Sistem (PCB)", "System (PCB)"), showDot: true, showBar: false);
        _mbTempsCard.ContentPanel.Children.Add(_mbVrmBar);
        _mbTempsCard.ContentPanel.Children.Add(_mbChipsetBar);
        _mbTempsCard.ContentPanel.Children.Add(_mbPcieBar);
        _mbTempsCard.ContentPanel.Children.Add(_mbBoardBar);
    }

    private void BuildMbVoltagesCard()
    {
        _mbVoltCard = RegisterCard("mb-voltages", "ANAKART VOLTAJLARI & GÜÇ", "MOTHERBOARD VOLTAGES", "Voltaj & Güç Hatları");
        var defs = new[]
        {
            ("volt_12v", "+12V Hattı", "+12V Rail"),
            ("volt_5v", "+5V Hattı", "+5V Rail"),
            ("volt_33v", "+3.3V Hattı", "+3.3V Rail"),
            ("volt_vcore", "CPU VCore", "CPU VCore"),
            ("volt_soc", "CPU SoC", "CPU SoC"),
            ("volt_dram", "DRAM Voltajı", "DRAM Voltage"),
            ("sys_power", "Toplam Sistem Gücü", "Total System Power")
        };
        foreach (var (k, tr, en) in defs)
        {
            var bar = new MetricBarSlot(Loc.T(tr, en), showDot: true, showBar: false);
            _mbVoltRows.Add((k, tr, en, bar));
            _mbVoltCard.ContentPanel.Children.Add(bar);
        }
    }

    private StorageCardSlotSet EnsureStorageCard(int n, bool permanent)
    {
        if (_storageCards.TryGetValue(n, out var existing))
            return existing;

        var card = RegisterCard($"storage-{n}", $"DEPOLAMA {n}", $"STORAGE {n}", Loc.T($"Depolama Birimi {n}", $"Storage Unit {n}"));
        var tempG = new CircularGauge(Loc.T($"Disk {n} Sıcaklık", $"Drive {n} Temp"));
        var useG = new CircularGauge(Loc.T($"Disk {n} Kullanım", $"Drive {n} Usage"));
        card.ContentPanel.Children.Add(MakeTwoColRow(tempG, useG));

        var rBar = new MetricBarSlot(Loc.T("Okuma", "Read"));
        var wBar = new MetricBarSlot(Loc.T("Yazma", "Write"));
        card.ContentPanel.Children.Add(rBar);
        card.ContentPanel.Children.Add(wBar);

        var hTile = new MetricTileSlot(Loc.T("Sürücü Sağlığı", "Drive Health"));
        var fTile = new MetricTileSlot(Loc.T("Kalan Alan", "Free Space"));
        card.ContentPanel.Children.Add(MakeTwoColRow(hTile, fTile));

        var set = new StorageCardSlotSet
        {
            Index = n,
            Card = card,
            TempGauge = tempG,
            UsageGauge = useG,
            ReadBar = rBar,
            WriteBar = wBar,
            HealthTile = hTile,
            FreeTile = fTile
        };
        _storageCards[n] = set;
        if (!permanent)
        {
            ApplyCardSettingsAndOrder();
            card.SetEditMode(_isEditMode);
        }
        return set;
    }

    private void BuildLanCard()
    {
        _lanCard = RegisterCard("net-lan", "AĞ: ETHERNET", "NETWORK: ETHERNET", "Ethernet");

        _lanDownGauge = new CircularGauge(Loc.T("LAN İndirme", "LAN Download"));
        _lanUpGauge = new CircularGauge(Loc.T("LAN Yükleme", "LAN Upload"));
        _lanCard.ContentPanel.Children.Add(MakeTwoColRow(_lanDownGauge, _lanUpGauge));

        _lanPingBar = new MetricBarSlot(Loc.T("Gecikme (DNS)", "Latency (DNS)"));
        _lanPpsBar = new MetricBarSlot(Loc.T("Paket İletimi", "Packets / sec"));
        _lanCard.ContentPanel.Children.Add(_lanPingBar);
        _lanCard.ContentPanel.Children.Add(_lanPpsBar);

        _lanLossTile = new MetricTileSlot(Loc.T("Paket Kaybı", "Packet Loss"));
        _lanSpeedTile = new MetricTileSlot(Loc.T("Bağlantı Kapasitesi", "Link Speed"));
        _lanCard.ContentPanel.Children.Add(MakeTwoColRow(_lanLossTile, _lanSpeedTile));

        _lanSpark = new SparklineStrip("eth_down", Loc.T("LAN Hız", "LAN Speed"), ColorGradeHelper.CyanBrush);
        _lanSpark.StripClicked += OpenChartDetailModal;
        _lanSpark.ResetPeaksClicked += ResetSessionPeaks;
        _lanCard.ContentPanel.Children.Add(_lanSpark);
    }

    private void BuildWifiCard()
    {
        _wifiCard = RegisterCard("net-wifi", "AĞ: WI-FI", "NETWORK: WI-FI", "Wi-Fi");

        _wifiDownGauge = new CircularGauge(Loc.T("Wi-Fi İndirme", "Wi-Fi Download"));
        _wifiUpGauge = new CircularGauge(Loc.T("Wi-Fi Yükleme", "Wi-Fi Upload"));
        _wifiCard.ContentPanel.Children.Add(MakeTwoColRow(_wifiDownGauge, _wifiUpGauge));

        _wifiPingBar = new MetricBarSlot(Loc.T("Gecikme (DNS)", "Latency (DNS)"));
        _wifiPpsBar = new MetricBarSlot(Loc.T("Paket İletimi", "Packets / sec"));
        _wifiCard.ContentPanel.Children.Add(_wifiPingBar);
        _wifiCard.ContentPanel.Children.Add(_wifiPpsBar);

        _wifiSigTile = new MetricTileSlot(Loc.T("Sinyal Gücü", "Signal Quality"));
        _wifiSpeedTile = new MetricTileSlot(Loc.T("Bağlantı Kapasitesi", "Link Speed"));
        _wifiCard.ContentPanel.Children.Add(MakeTwoColRow(_wifiSigTile, _wifiSpeedTile));

        _wifiSpark = new SparklineStrip("wifi_down", Loc.T("Wi-Fi Hız", "Wi-Fi Speed"), ColorGradeHelper.CyanBrush);
        _wifiSpark.StripClicked += OpenChartDetailModal;
        _wifiSpark.ResetPeaksClicked += ResetSessionPeaks;
        _wifiCard.ContentPanel.Children.Add(_wifiSpark);
    }

    private void UpdateDashboardCards(IReadOnlyDictionary<string, SensorWebValue> t)
    {
        // Oturum tepe değerleri kaydı
        UpdateSessionPeaksFromTelemetry(t);

        // Görünür pencere yoksa UI elemanlarını boyayarak CPU harcama
        if (!IsVisible) return;

        // PawnIO banner durumu
        if (t.TryGetValue("driver_pawnio_installed", out var pawnVal) && !_pawnBannerDismissed)
        {
            bool installed = pawnVal.Value == "1";
            PawnIoBanner.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        }

        // 1. CPU
        if (TryStr(t, "hw_cpu_name", out var cpuName)) _cpuCard.SetModelTitle(cpuName);
        UpdateGauge(_cpuTempGauge, t, "cpu_temp");
        UpdateGauge(_cpuUsageGauge, t, "cpu_usage", t.TryGetValue("cpu_clock", out var clk) ? $"{clk.Value} MHz" : null);
        UpdateBar(_cpuClockBar, t, "cpu_clock");
        UpdateBar(_cpuMaxCoreBar, t, "cpu_max_core_load");
        UpdateTile(_cpuHotCoreTile, t, "cpu_hot_core");
        UpdateTile(_cpuPowerTile, t, "cpu_power");
        _cpuCard.EvaluateAlert(ParseDoubleOrNull(t, "cpu_temp"));
        _cpuSpark.UpdateSparkline(_liveMonitor.GetRecentValues("cpu_usage", 60), FormatDualPeak("cpu_temp", "°C", "cpu_power", "W"));

        // 2. GPU
        if (TryStr(t, "hw_gpu_name", out var gpuName)) _gpuCard.SetModelTitle(gpuName);
        UpdateGauge(_gpuTempGauge, t, "gpu_temp");
        UpdateGauge(_gpuUsageGauge, t, "gpu_usage", t.TryGetValue("gpu_clock", out var gclk) && gclk.Value != "—" ? $"{gclk.Value} MHz" : null);
        UpdateBar(_gpuClockBar, t, "gpu_clock");
        UpdateBar(_gpuVramBar, t, "gpu_vram_used");
        UpdateTile(_gpuHotspotTile, t, "gpu_hotspot");
        UpdateTile(_gpuPowerTile, t, "gpu_power");
        if (t.TryGetValue("gpu_fan_rpm", out var gf) && gf.Value != "—" && gf.Value != "--")
            _gpuCard.SetExtraPill($"🌀 {gf.Value} {gf.Unit} (%{Math.Round(gf.Percent)})", Loc.T("GPU Fan Devri", "GPU Fan Speed"));
        else
            _gpuCard.SetExtraPill(null);
        _gpuCard.EvaluateAlert(ParseDoubleOrNull(t, "gpu_temp"));
        _gpuSpark.UpdateSparkline(_liveMonitor.GetRecentValues("gpu_usage", 60), FormatDualPeak("gpu_temp", "°C", "gpu_power", "W"));

        // 3. iGPU (yalnızca ayrık iGPU varsa görünür)
        bool hasIgpu = t.TryGetValue("igpu_present", out var igp) && igp.Value == "1" && !IsUserHidden("igpu");
        _igpuCard.Visibility = hasIgpu ? Visibility.Visible : Visibility.Collapsed;
        if (hasIgpu)
        {
            if (TryStr(t, "hw_igpu_name", out var igpuName)) _igpuCard.SetModelTitle(igpuName);
            UpdateGauge(_igpuTempGauge, t, "igpu_temp");
            UpdateGauge(_igpuUsageGauge, t, "igpu_usage");
            UpdateBar(_igpuClockBar, t, "igpu_clock");
            UpdateBar(_igpuVramBar, t, "igpu_vram_used");
            UpdateTile(_igpuPowerTile, t, "igpu_power");
            UpdateTile(_igpuMemClockTile, t, "igpu_mem_clock");
            _igpuCard.EvaluateAlert(ParseDoubleOrNull(t, "igpu_temp"));
            _igpuSpark.UpdateSparkline(_liveMonitor.GetRecentValues("igpu_usage", 60), FormatSinglePeak("igpu_usage", "%", prefixPct: true));
        }

        // 4. RAM
        if (TryStr(t, "hw_ram_name", out var ramName)) _ramCard.SetModelTitle(LocalizeHwTitle(ramName));
        UpdateGauge(_ramTempGauge, t, "ram_temp");
        UpdateGauge(_ramUsageGauge, t, "ram_usage", t.TryGetValue("ram_used", out var ru) && ru.Value != "—" ? $"{ru.Value} GB" : null);
        UpdateBar(_ramUsedBar, t, "ram_used");
        UpdateBar(_ramFreeBar, t, "ram_free");
        UpdateTile(_ramFreqTile, t, "ram_freq");
        UpdateTile(_ramCommitTile, t, "ram_vdd");
        _ramCard.EvaluateAlert(ParseDoubleOrNull(t, "ram_usage"));
        string ramPeak = _sessionPeaks.ContainsKey("ram_temp")
            ? FormatSinglePeak("ram_temp", "°C")
            : FormatSinglePeak("ram_usage", "%", prefixPct: true);
        _ramSpark.UpdateSparkline(_liveMonitor.GetRecentValues("ram_usage", 60), ramPeak);

        // 5. Cooling & Dynamic Fans
        bool hasCooler = t.TryGetValue("cooler_has_data", out var chd) && chd.Value == "1" && !IsUserHidden("cooler");
        _coolerCard.Visibility = hasCooler ? Visibility.Visible : Visibility.Collapsed;
        if (hasCooler)
        {
            if (TryStr(t, "hw_cooler_name", out var coolerName)) _coolerCard.SetModelTitle(LocalizeHwTitle(coolerName));
            SyncCoolingFanRows(t);
        }

        // 6. Motherboard Temps
        bool hasMbTemps = t.TryGetValue("mb_temps_has_data", out var mbt) && mbt.Value == "1" && !IsUserHidden("mb-temps");
        _mbTempsCard.Visibility = hasMbTemps ? Visibility.Visible : Visibility.Collapsed;
        if (hasMbTemps)
        {
            if (TryStr(t, "hw_mb_name", out var mbName)) _mbTempsCard.SetModelTitle(mbName);
            UpdateBar(_mbVrmBar, t, "mb_vrm_temp");
            UpdateBar(_mbChipsetBar, t, "mb_chipset_temp");
            UpdateBar(_mbPcieBar, t, "mb_pcie_temp");
            UpdateBar(_mbBoardBar, t, "mb_board_temp");
            _mbTempsCard.EvaluateAlert(ParseDoubleOrNull(t, "mb_vrm_temp"));
        }

        // 7. Motherboard Voltages
        bool hasMbVolts = t.TryGetValue("mb_voltages_has_data", out var mbv) && mbv.Value == "1" && !IsUserHidden("mb-voltages");
        _mbVoltCard.Visibility = hasMbVolts ? Visibility.Visible : Visibility.Collapsed;
        if (hasMbVolts)
        {
            if (TryStr(t, "hw_volt_name", out var voltName)) _mbVoltCard.SetModelTitle(voltName);
            foreach (var (k, _, _, slot) in _mbVoltRows)
                UpdateBar(slot, t, k);
        }

        // 8. Storage 1..6
        bool hasDisk2 = t.TryGetValue("disk2_present", out var d2p) && d2p.Value == "1";
        int extraDisks = t.TryGetValue("disk_extra_count", out var dec) && int.TryParse(dec.Value, out int ec) ? Math.Clamp(ec, 0, 4) : 0;

        UpdateStorageCard(_storageCards[1], t, visible: !IsUserHidden("storage-1"));
        UpdateStorageCard(_storageCards[2], t, visible: hasDisk2 && !IsUserHidden("storage-2"));

        for (int n = 3; n <= 6; n++)
        {
            bool shouldExist = n <= 2 + extraDisks;
            if (shouldExist)
            {
                var set = EnsureStorageCard(n, permanent: false);
                UpdateStorageCard(set, t, visible: !IsUserHidden($"storage-{n}"));
            }
            else if (_storageCards.TryGetValue(n, out var extraSet))
            {
                extraSet.Card.Visibility = Visibility.Collapsed;
            }
        }

        // 9. LAN & Wi-Fi
        if (TryStr(t, "hw_eth_name", out var ethName)) _lanCard.SetModelTitle(ethName);
        UpdateGauge(_lanDownGauge, t, "eth_down");
        UpdateGauge(_lanUpGauge, t, "eth_up");
        UpdateBar(_lanPingBar, t, "eth_dns_ping");
        UpdateBar(_lanPpsBar, t, "eth_packets");
        UpdateTile(_lanLossTile, t, "eth_packet_loss");
        UpdateTile(_lanSpeedTile, t, "eth_speed");
        _lanSpark.UpdateSparkline(_liveMonitor.GetRecentValues("eth_down", 60), FormatPeakFloat("eth_down", "MB/s"));

        if (TryStr(t, "hw_wifi_name", out var wifiName)) _wifiCard.SetModelTitle(wifiName);
        UpdateGauge(_wifiDownGauge, t, "wifi_down");
        UpdateGauge(_wifiUpGauge, t, "wifi_up");
        UpdateBar(_wifiPingBar, t, "wifi_dns_ping");
        UpdateBar(_wifiPpsBar, t, "wifi_packets");
        UpdateTile(_wifiSigTile, t, "wifi_signal");
        UpdateTile(_wifiSpeedTile, t, "wifi_speed");
        _wifiSpark.UpdateSparkline(_liveMonitor.GetRecentValues("wifi_down", 60), FormatPeakFloat("wifi_down", "MB/s"));

        // Footer canlı sensör sayısı
        int activeCount = t.Count(kv => !kv.Key.StartsWith("hw_", StringComparison.Ordinal) &&
                                        !kv.Key.EndsWith("_present", StringComparison.Ordinal) &&
                                        !kv.Key.EndsWith("_has_data", StringComparison.Ordinal) &&
                                        !kv.Key.EndsWith("_json", StringComparison.Ordinal) &&
                                        kv.Value.Value != "—" && kv.Value.Value != "--");
        FooterStatusDot.Fill = ColorGradeHelper.EmeraldBrush;
        FooterStatusText.Text = Loc.T($"Canlı • {activeCount} Sensör", $"Live • {activeCount} Sensors");
    }

    private void SyncCoolingFanRows(IReadOnlyDictionary<string, SensorWebValue> t)
    {
        var items = new List<(string Name, string Display, double Pct)>();

        string[]? fanNames = null;
        if (t.TryGetValue("cool_fan_names_json", out var fnj) && !string.IsNullOrWhiteSpace(fnj.Value))
        {
            try { fanNames = System.Text.Json.JsonSerializer.Deserialize<string[]>(fnj.Value); } catch { }
        }

        string[] primaryKeys = { "cool_pump_rpm", "cool_rad_rpm", "cool_intake_rpm", "cool_exhaust_rpm" };
        for (int i = 0; i < primaryKeys.Length; i++)
        {
            if (t.TryGetValue(primaryKeys[i], out var sv) && sv.Value != "—")
            {
                string fname = fanNames != null && i < fanNames.Length && !string.IsNullOrWhiteSpace(fanNames[i])
                    ? fanNames[i]
                    : $"Fan #{i + 1}";
                items.Add((fname, $"{sv.Value} {sv.Unit} (%{Math.Round(sv.Percent)})", sv.Percent));
            }
        }

        if (t.TryGetValue("cool_extra_fans_json", out var efj) && !string.IsNullOrWhiteSpace(efj.Value))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(efj.Value);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        string n = el.TryGetProperty("name", out var np) ? np.GetString() ?? "Fan" : "Fan";
                        string rpm = el.TryGetProperty("rpm", out var rp) ? rp.GetString() ?? "0" : "0";
                        double pct = el.TryGetProperty("pct", out var pp) ? pp.GetDouble() : 0;
                        items.Add((n, $"{rpm} RPM (%{Math.Round(pct)})", pct));
                    }
                }
            }
            catch { }
        }

        while (_coolerFanBars.Count < items.Count)
        {
            var bar = new MetricBarSlot($"Fan #{_coolerFanBars.Count + 1}", showDot: true, showBar: true);
            _coolerFanBars.Add(bar);
            _coolerBarsHost.Children.Add(bar);
        }

        for (int i = 0; i < _coolerFanBars.Count; i++)
        {
            if (i < items.Count)
            {
                _coolerFanBars[i].Visibility = Visibility.Visible;
                _coolerFanBars[i].SetLabel(items[i].Name);
                _coolerFanBars[i].UpdateValue(items[i].Display, items[i].Pct, true, ColorGradeHelper.GetCoolingFanBrush(items[i].Pct));
            }
            else
            {
                _coolerFanBars[i].Visibility = Visibility.Collapsed;
            }
        }
    }

    private static void UpdateStorageCard(StorageCardSlotSet set, IReadOnlyDictionary<string, SensorWebValue> t, bool visible)
    {
        set.Card.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;

        int n = set.Index;
        if (TryStr(t, $"hw_disk{n}_name", out var dName)) set.Card.SetModelTitle(dName);
        if (TryStr(t, $"hw_disk{n}_drive", out var drv)) set.Card.SetExtraPill(drv);
        else set.Card.SetExtraPill(null);

        string p = $"nvme{n}";
        UpdateGauge(set.TempGauge, t, $"{p}_temp");
        UpdateGauge(set.UsageGauge, t, $"{p}_usage");
        UpdateBar(set.ReadBar, t, $"{p}_read");
        UpdateBar(set.WriteBar, t, $"{p}_write");
        UpdateTile(set.HealthTile, t, $"{p}_health");
        UpdateTile(set.FreeTile, t, $"{p}_free");
        set.Card.EvaluateAlert(ParseDoubleOrNull(t, $"{p}_temp"));
    }

    private void ApplyLocalizedCardLabels()
    {
        _cpuCard.SetCategoryTitle(Loc.T("İŞLEMCİ", "PROCESSOR"));
        _cpuTempGauge.SetLabel(Loc.T("CPU Sıcaklık", "CPU Temp"));
        _cpuUsageGauge.SetLabel(Loc.T("CPU Kullanım", "CPU Usage"));
        _cpuClockBar.SetLabel(Loc.T("Frekans", "Clock Speed"));
        _cpuMaxCoreBar.SetLabel(Loc.T("En Yoğun Çekirdek", "Peak Core Load"));
        _cpuHotCoreTile.SetLabel(Loc.T("En Sıcak Çekirdek", "Hottest Core"));
        _cpuPowerTile.SetLabel(Loc.T("Güç Tüketimi", "Power Draw"));
        _cpuSpark.SetLabel(Loc.T("Yük Trendi", "Load Trend"));

        _gpuCard.SetCategoryTitle(Loc.T("EKRAN KARTI", "GRAPHICS (GPU)"));
        _gpuTempGauge.SetLabel(Loc.T("GPU Sıcaklık", "GPU Temp"));
        _gpuUsageGauge.SetLabel(Loc.T("GPU Kullanım", "GPU Usage"));
        _gpuClockBar.SetLabel(Loc.T("Frekans", "Core Clock"));
        _gpuVramBar.SetLabel(Loc.T("VRAM Kullanımı", "VRAM Usage"));
        _gpuHotspotTile.SetLabel(Loc.T("Hotspot Sıcaklığı", "Hotspot Temp"));
        _gpuPowerTile.SetLabel(Loc.T("Güç Tüketimi", "Power Draw"));
        _gpuSpark.SetLabel(Loc.T("Yük Trendi", "Load Trend"));

        _igpuCard.SetCategoryTitle(Loc.T("DAHİLİ GPU (iGPU)", "INTEGRATED GPU"));
        _igpuTempGauge.SetLabel(Loc.T("iGPU Sıcaklık", "iGPU Temp"));
        _igpuUsageGauge.SetLabel(Loc.T("iGPU Kullanım", "iGPU Usage"));
        _igpuClockBar.SetLabel(Loc.T("iGPU Frekans", "iGPU Clock"));
        _igpuVramBar.SetLabel(Loc.T("Paylaşımlı VRAM", "Shared VRAM"));
        _igpuPowerTile.SetLabel(Loc.T("iGPU Güç", "iGPU Power"));
        _igpuMemClockTile.SetLabel(Loc.T("Bellek Frekansı", "Mem Clock"));
        _igpuSpark.SetLabel(Loc.T("Yük Trendi", "Load Trend"));

        _ramCard.SetCategoryTitle(Loc.T("BELLEK", "MEMORY"));
        _ramTempGauge.SetLabel(Loc.T("RAM Sıcaklık", "RAM Temp"));
        _ramUsageGauge.SetLabel(Loc.T("RAM Kullanım", "RAM Usage"));
        _ramUsedBar.SetLabel(Loc.T("Kullanılan Bellek", "Used Memory"));
        _ramFreeBar.SetLabel(Loc.T("Boş Bellek", "Free Memory"));
        _ramFreqTile.SetLabel(Loc.T("Bellek Frekansı", "Memory Speed"));
        _ramCommitTile.SetLabel(Loc.T("Pagefile Kullanımı", "Commit Memory"));
        _ramSpark.SetLabel(Loc.T("RAM Trendi", "RAM Trend"));

        _coolerCard.SetCategoryTitle(Loc.T("SOĞUTMA & FANLAR", "COOLING & FANS"));
        _mbTempsCard.SetCategoryTitle(Loc.T("ANAKART SICAKLIKLARI", "MOTHERBOARD TEMPS"));
        _mbChipsetBar.SetLabel(Loc.T("Yonga Seti (Chipset)", "Chipset"));
        _mbPcieBar.SetLabel(Loc.T("PCIe Yuvası", "PCIe Slot"));
        _mbBoardBar.SetLabel(Loc.T("Sistem (PCB)", "System (PCB)"));

        _mbVoltCard.SetCategoryTitle(Loc.T("ANAKART VOLTAJLARI & GÜÇ", "MOTHERBOARD VOLTAGES"));
        foreach (var (_, tr, en, slot) in _mbVoltRows) slot.SetLabel(Loc.T(tr, en));

        foreach (var (n, set) in _storageCards)
        {
            set.Card.SetCategoryTitle(Loc.T($"DEPOLAMA {n}", $"STORAGE {n}"));
            set.TempGauge.SetLabel(Loc.T($"Disk {n} Sıcaklık", $"Drive {n} Temp"));
            set.UsageGauge.SetLabel(Loc.T($"Disk {n} Kullanım", $"Drive {n} Usage"));
            set.ReadBar.SetLabel(Loc.T("Okuma", "Read"));
            set.WriteBar.SetLabel(Loc.T("Yazma", "Write"));
            set.HealthTile.SetLabel(Loc.T("Sürücü Sağlığı", "Drive Health"));
            set.FreeTile.SetLabel(Loc.T("Kalan Alan", "Free Space"));
        }

        _lanCard.SetCategoryTitle(Loc.T("AĞ: ETHERNET", "NETWORK: ETHERNET"));
        _lanDownGauge.SetLabel(Loc.T("LAN İndirme", "LAN Download"));
        _lanUpGauge.SetLabel(Loc.T("LAN Yükleme", "LAN Upload"));
        _lanPingBar.SetLabel(Loc.T("Gecikme (DNS)", "Latency (DNS)"));
        _lanPpsBar.SetLabel(Loc.T("Paket İletimi", "Packets / sec"));
        _lanLossTile.SetLabel(Loc.T("Paket Kaybı", "Packet Loss"));
        _lanSpeedTile.SetLabel(Loc.T("Bağlantı Kapasitesi", "Link Speed"));
        _lanSpark.SetLabel(Loc.T("LAN Hız", "LAN Speed"));

        _wifiCard.SetCategoryTitle(Loc.T("AĞ: WI-FI", "NETWORK: WI-FI"));
        _wifiDownGauge.SetLabel(Loc.T("Wi-Fi İndirme", "Wi-Fi Download"));
        _wifiUpGauge.SetLabel(Loc.T("Wi-Fi Yükleme", "Wi-Fi Upload"));
        _wifiPingBar.SetLabel(Loc.T("Gecikme (DNS)", "Latency (DNS)"));
        _wifiPpsBar.SetLabel(Loc.T("Paket İletimi", "Packets / sec"));
        _wifiSigTile.SetLabel(Loc.T("Sinyal Gücü", "Signal Quality"));
        _wifiSpeedTile.SetLabel(Loc.T("Bağlantı Kapasitesi", "Link Speed"));
        _wifiSpark.SetLabel(Loc.T("Wi-Fi Hız", "Wi-Fi Speed"));
    }

    private void UpdateSessionPeaksFromTelemetry(IReadOnlyDictionary<string, SensorWebValue> t)
    {
        string[] keys = { "cpu_temp", "cpu_usage", "cpu_max_core_load", "cpu_power", "gpu_temp", "gpu_usage", "gpu_power", "igpu_usage", "ram_temp", "ram_usage", "eth_down", "wifi_down" };
        foreach (string k in keys)
        {
            double? v = ParseDoubleOrNull(t, k);
            if (!v.HasValue) continue;
            if (!_sessionPeaks.TryGetValue(k, out var pr))
            {
                pr = new PeakRecord();
                _sessionPeaks[k] = pr;
            }
            if (v.Value < pr.Min) pr.Min = v.Value;
            if (v.Value > pr.Max) pr.Max = v.Value;
        }
    }

    private void ResetSessionPeaks()
    {
        _sessionPeaks.Clear();
        if (_lastTelemetrySnapshot != null)
            UpdateDashboardCards(_lastTelemetrySnapshot);
        ShowToast(Loc.T("Oturum tepe değerleri sıfırlandı ✓", "Session peak values reset ✓"));
    }

    private string FormatDualPeak(string k1, string u1, string k2, string u2)
    {
        if (!_sessionPeaks.TryGetValue(k1, out var p1)) return string.Empty;
        string s = $"Max {Math.Round(p1.Max)}{u1}";
        if (_sessionPeaks.TryGetValue(k2, out var p2))
            s += $" / {Math.Round(p2.Max)}{u2}";
        return s;
    }

    private string FormatSinglePeak(string k, string unit, bool prefixPct = false)
    {
        if (!_sessionPeaks.TryGetValue(k, out var p)) return string.Empty;
        return prefixPct ? $"Max %{Math.Round(p.Max)}" : $"Max {Math.Round(p.Max)}{unit}";
    }

    private string FormatPeakFloat(string k, string unit)
    {
        if (!_sessionPeaks.TryGetValue(k, out var p)) return string.Empty;
        return $"Peak {p.Max:F1} {unit}";
    }

    private static Grid MakeTwoColRow(UIElement left, UIElement right)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    private static bool TryStr(IReadOnlyDictionary<string, SensorWebValue> t, string k, out string val)
    {
        if (t.TryGetValue(k, out var sv) && !string.IsNullOrWhiteSpace(sv.Value) && sv.Value != "—")
        {
            val = sv.Value;
            return true;
        }
        val = string.Empty;
        return false;
    }

    private static double? ParseDoubleOrNull(IReadOnlyDictionary<string, SensorWebValue> t, string k)
    {
        if (!t.TryGetValue(k, out var sv) || string.IsNullOrWhiteSpace(sv.Value) || sv.Value == "—" || sv.Value == "--")
            return null;
        string clean = sv.Value.Trim().Replace("%", "").Replace(',', '.');
        return double.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out double d) ? d : null;
    }

    private static string LocalizeSensorText(string raw)
    {
        if (!Loc.IsEn) return raw;
        return raw switch
        {
            "Kapalı" => "Off",
            "Bağlı Değil" => "Disconnected",
            _ => raw
        };
    }

    private static string LocalizeHwTitle(string raw)
    {
        if (!Loc.IsEn) return raw;
        if (raw == "Fan Grubu") return "Fan Group";
        if (raw.Contains("Sistem Belleği", StringComparison.Ordinal))
            return raw.Replace("Sistem Belleği", "System Memory", StringComparison.Ordinal);
        return raw;
    }

    private static void UpdateGauge(CircularGauge g, IReadOnlyDictionary<string, SensorWebValue> t, string key, string? subText = null)
    {
        if (!t.TryGetValue(key, out var sv) || sv.Value == "—" || sv.Value == "--")
        {
            g.UpdateValue("—", 0, null, false, ColorGradeHelper.MutedBrush);
            return;
        }
        string val = LocalizeSensorText(sv.Value);
        string disp = sv.Unit == "%" ? $"%{val}" : (string.IsNullOrEmpty(sv.Unit) ? val : $"{val} {sv.Unit}");
        g.UpdateValue(disp, sv.Percent, subText, true, ColorGradeHelper.GetBrushForSensor(key, sv));
    }

    private static void UpdateBar(MetricBarSlot b, IReadOnlyDictionary<string, SensorWebValue> t, string key)
    {
        if (!t.TryGetValue(key, out var sv) || sv.Value == "—" || sv.Value == "--")
        {
            b.UpdateValue("—", 0, false, ColorGradeHelper.MutedBrush);
            return;
        }
        string val = LocalizeSensorText(sv.Value);
        string disp = sv.Unit == "%" ? $"%{val}" : (string.IsNullOrEmpty(sv.Unit) ? val : $"{val} {sv.Unit}");
        b.UpdateValue(disp, sv.Percent, true, ColorGradeHelper.GetBrushForSensor(key, sv));
    }

    private static void UpdateTile(MetricTileSlot tile, IReadOnlyDictionary<string, SensorWebValue> t, string key)
    {
        if (!t.TryGetValue(key, out var sv) || sv.Value == "—" || sv.Value == "--")
        {
            tile.UpdateValue("—", 0, false, ColorGradeHelper.MutedBrush);
            return;
        }
        string val = LocalizeSensorText(sv.Value);
        string disp = sv.Unit == "%" ? $"%{val}" : (string.IsNullOrEmpty(sv.Unit) ? val : $"{val} {sv.Unit}");
        tile.UpdateValue(disp, sv.Percent, true, ColorGradeHelper.GetBrushForSensor(key, sv));
    }
}
