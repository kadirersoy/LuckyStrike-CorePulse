namespace CorePulse.App.UI;

public sealed record ChartMetricDef(string Key, string LabelTr, string LabelEn, string Unit, string HexColor);

public sealed record SensorOptionDef(string Key, string LabelTr, string LabelEn, string CategoryTr, string CategoryEn);

public static class SensorCatalog
{
    public static IReadOnlyList<ChartMetricDef> GetChartGroup(string groupKey) => groupKey switch
    {
        "cpu_usage" => new[]
        {
            new ChartMetricDef("cpu_usage", "CPU Kullanım (%)", "CPU Usage (%)", "%", "#34D399"),
            new ChartMetricDef("cpu_max_core_load", "En Yoğun Çekirdek (%)", "Peak Core Load (%)", "%", "#F43F5E"),
            new ChartMetricDef("cpu_temp", "CPU Sıcaklık (°C)", "CPU Temp (°C)", "°C", "#F59E0B"),
            new ChartMetricDef("cpu_power", "CPU Güç (W)", "CPU Power (W)", "W", "#22D3EE")
        },
        "gpu_usage" => new[]
        {
            new ChartMetricDef("gpu_usage", "GPU Kullanım (%)", "GPU Usage (%)", "%", "#22D3EE"),
            new ChartMetricDef("gpu_temp", "GPU Sıcaklık (°C)", "GPU Temp (°C)", "°C", "#F59E0B"),
            new ChartMetricDef("gpu_power", "GPU Güç (W)", "GPU Power (W)", "W", "#A855F7")
        },
        "igpu_usage" => new[]
        {
            new ChartMetricDef("igpu_usage", "iGPU Kullanım (%)", "iGPU Usage (%)", "%", "#34D399")
        },
        "ram_usage" => new[]
        {
            new ChartMetricDef("ram_usage", "RAM Kullanım (%)", "RAM Usage (%)", "%", "#34D399"),
            new ChartMetricDef("ram_used", "Kullanılan Bellek (GB)", "Used Memory (GB)", "GB", "#38BDF8"),
            new ChartMetricDef("ram_temp", "RAM Sıcaklık (°C)", "RAM Temp (°C)", "°C", "#F59E0B")
        },
        "eth_down" => new[]
        {
            new ChartMetricDef("eth_down", "LAN İndirme (MB/s)", "LAN Download (MB/s)", "MB/s", "#38BDF8"),
            new ChartMetricDef("eth_up", "LAN Yükleme (MB/s)", "LAN Upload (MB/s)", "MB/s", "#34D399")
        },
        "wifi_down" => new[]
        {
            new ChartMetricDef("wifi_down", "Wi-Fi İndirme (MB/s)", "Wi-Fi Download (MB/s)", "MB/s", "#38BDF8"),
            new ChartMetricDef("wifi_up", "Wi-Fi Yükleme (MB/s)", "Wi-Fi Upload (MB/s)", "MB/s", "#34D399")
        },
        _ => Array.Empty<ChartMetricDef>()
    };

    public static readonly IReadOnlyList<SensorOptionDef> HudSensors = new[]
    {
        new SensorOptionDef("cpu_temp", "CPU Sıcaklık", "CPU Temp", "İşlemci", "CPU"),
        new SensorOptionDef("cpu_usage", "CPU Kullanım", "CPU Usage", "İşlemci", "CPU"),
        new SensorOptionDef("cpu_clock", "CPU Frekans", "CPU Clock", "İşlemci", "CPU"),
        new SensorOptionDef("cpu_max_core_load", "En Yoğun Çekirdek", "Peak Core Load", "İşlemci", "CPU"),
        new SensorOptionDef("cpu_hot_core", "En Sıcak Çekirdek", "Hottest Core", "İşlemci", "CPU"),
        new SensorOptionDef("cpu_power", "CPU Güç", "CPU Power", "İşlemci", "CPU"),

        new SensorOptionDef("gpu_temp", "GPU Sıcaklık", "GPU Temp", "Ekran Kartı", "GPU"),
        new SensorOptionDef("gpu_usage", "GPU Kullanım", "GPU Usage", "Ekran Kartı", "GPU"),
        new SensorOptionDef("gpu_clock", "GPU Frekans", "GPU Clock", "Ekran Kartı", "GPU"),
        new SensorOptionDef("gpu_vram_used", "VRAM Kullanımı", "VRAM Usage", "Ekran Kartı", "GPU"),
        new SensorOptionDef("gpu_hotspot", "GPU Hotspot", "GPU Hotspot", "Ekran Kartı", "GPU"),
        new SensorOptionDef("gpu_power", "GPU Güç", "GPU Power", "Ekran Kartı", "GPU"),
        new SensorOptionDef("gpu_fan_rpm", "GPU Fan Devri", "GPU Fan RPM", "Ekran Kartı", "GPU"),

        new SensorOptionDef("ram_temp", "RAM Sıcaklık", "RAM Temp", "Bellek", "Memory"),
        new SensorOptionDef("ram_usage", "RAM Kullanım (%)", "RAM Usage (%)", "Bellek", "Memory"),
        new SensorOptionDef("ram_used", "Kullanılan RAM (GB)", "Used RAM (GB)", "Bellek", "Memory"),
        new SensorOptionDef("ram_free", "Boş RAM (GB)", "Free RAM (GB)", "Bellek", "Memory"),

        new SensorOptionDef("nvme1_temp", "Disk 1 Sıcaklık", "Drive 1 Temp", "Depolama", "Storage"),
        new SensorOptionDef("nvme1_usage", "Disk 1 Kullanım", "Drive 1 Usage", "Depolama", "Storage"),
        new SensorOptionDef("nvme2_temp", "Disk 2 Sıcaklık", "Drive 2 Temp", "Depolama", "Storage"),

        new SensorOptionDef("eth_down", "LAN İndirme", "LAN Download", "Ağ", "Network"),
        new SensorOptionDef("eth_up", "LAN Yükleme", "LAN Upload", "Ağ", "Network"),
        new SensorOptionDef("eth_dns_ping", "Ping (DNS)", "DNS Ping", "Ağ", "Network"),
        new SensorOptionDef("wifi_down", "Wi-Fi İndirme", "Wi-Fi Download", "Ağ", "Network"),
        new SensorOptionDef("wifi_signal", "Wi-Fi Sinyal", "Wi-Fi Signal", "Ağ", "Network")
    };

    public static SensorOptionDef? FindHudSensor(string key) =>
        HudSensors.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
}
