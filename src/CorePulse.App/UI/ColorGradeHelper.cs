using System.Globalization;
using System.Windows.Media;
using CorePulse.Core.Models;

namespace CorePulse.App.UI;

public static class ColorGradeHelper
{
    public static readonly SolidColorBrush EmeraldBrush = CreateFrozen(0x34, 0xD3, 0x99);
    public static readonly SolidColorBrush CyanBrush = CreateFrozen(0x22, 0xD3, 0xEE);
    public static readonly SolidColorBrush AmberBrush = CreateFrozen(0xF5, 0x9E, 0x0B);
    public static readonly SolidColorBrush RoseBrush = CreateFrozen(0xF4, 0x3F, 0x5E);
    public static readonly SolidColorBrush MutedBrush = CreateFrozen(0x94, 0xA3, 0xB8);

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static SolidColorBrush GetGradeBrush(double pct, bool unavailable = false)
    {
        if (unavailable || double.IsNaN(pct)) return MutedBrush;
        if (pct < 60) return EmeraldBrush;
        if (pct < 80) return CyanBrush;
        if (pct < 92) return AmberBrush;
        return RoseBrush;
    }

    public static SolidColorBrush GetCoolingFanBrush(double pct)
    {
        if (double.IsNaN(pct)) return MutedBrush;
        if (pct < 50) return EmeraldBrush;
        if (pct <= 85) return CyanBrush;
        return AmberBrush;
    }

    public static SolidColorBrush GetBrushForSensor(string sensorKey, SensorWebValue? sv)
    {
        if (sv == null || IsUnavailableOrOff(sv.Value))
            return MutedBrush;

        string key = sensorKey.ToLowerInvariant();
        double val = TryParseNumeric(sv.Value, out double parsed) ? parsed : sv.Percent;

        // 1. Voltaj Hatları (ATX %5 toleransı ve modern masaüstü güvenli çalışma aralıkları)
        switch (key)
        {
            case "volt_12v":
                if (val >= 11.76 && val <= 12.24) return EmeraldBrush;
                if (val >= 11.52 && val <= 12.48) return CyanBrush;
                if (val >= 11.40 && val <= 12.60) return AmberBrush;
                return RoseBrush;

            case "volt_5v":
                if (val >= 4.90 && val <= 5.10) return EmeraldBrush;
                if (val >= 4.80 && val <= 5.20) return CyanBrush;
                if (val >= 4.75 && val <= 5.25) return AmberBrush;
                return RoseBrush;

            case "volt_33v":
                if (val >= 3.23 && val <= 3.37) return EmeraldBrush;
                if (val >= 3.17 && val <= 3.43) return CyanBrush;
                if (val >= 3.135 && val <= 3.465) return AmberBrush;
                return RoseBrush;

            case "volt_vcore":
                if (val < 0.30) return RoseBrush;
                if (val <= 1.25) return EmeraldBrush;
                if (val <= 1.38) return CyanBrush;
                if (val <= 1.48) return AmberBrush;
                return RoseBrush;

            case "volt_soc":
                if (val <= 1.22) return EmeraldBrush;
                if (val <= 1.28) return CyanBrush;
                if (val <= 1.32) return AmberBrush;
                return RoseBrush;

            case "volt_dram":
                if (val <= 1.41) return EmeraldBrush;
                if (val <= 1.46) return CyanBrush;
                if (val <= 1.55) return AmberBrush;
                return RoseBrush;
        }

        // 2. Ters Yönlü Metrikler (Yüksek = İyi, Düşük = Risk)
        if (key.StartsWith("nvme", StringComparison.Ordinal) && key.EndsWith("_health", StringComparison.Ordinal))
        {
            if (val >= 80) return EmeraldBrush;
            if (val >= 60) return CyanBrush;
            if (val >= 40) return AmberBrush;
            return RoseBrush;
        }

        if (key == "ram_free" || (key.StartsWith("nvme", StringComparison.Ordinal) && key.EndsWith("_free", StringComparison.Ordinal)))
        {
            if (sv.Percent >= 25) return EmeraldBrush;
            if (sv.Percent >= 15) return CyanBrush;
            if (sv.Percent >= 8) return AmberBrush;
            return RoseBrush;
        }

        if (key == "wifi_signal")
        {
            if (sv.Percent >= 70) return EmeraldBrush;
            if (sv.Percent >= 45) return CyanBrush;
            if (sv.Percent >= 25) return AmberBrush;
            return RoseBrush;
        }

        // 3. Bilgilendirici / Hız / Boost Metrikleri (Asla Kırmızı uyarı vermez)
        if (key is "cpu_clock" or "gpu_clock" or "igpu_clock" or "igpu_mem_clock" or "ram_freq" or "eth_speed" or "wifi_speed")
        {
            return CyanBrush;
        }

        if (key is "eth_down" or "eth_up" or "wifi_down" or "wifi_up" or "eth_packets" or "wifi_packets" ||
            (key.StartsWith("nvme", StringComparison.Ordinal) && (key.EndsWith("_read", StringComparison.Ordinal) || key.EndsWith("_write", StringComparison.Ordinal))))
        {
            return sv.Percent < 5 ? EmeraldBrush : CyanBrush;
        }

        if (key is "cpu_power" or "gpu_power" or "igpu_power" or "sys_power" or "ram_vdd")
        {
            if (sv.Percent < 65) return EmeraldBrush;
            if (sv.Percent < 92) return CyanBrush;
            return AmberBrush;
        }

        if (key == "gpu_fan_rpm" || key.StartsWith("cool_", StringComparison.Ordinal))
        {
            return GetCoolingFanBrush(sv.Percent);
        }

        // 4. Bileşen Bazlı Gerçek Sıcaklık Eşikleri (°C)
        if (key is "cpu_temp" or "cpu_hot_core")
            return GradeRange(val, 60, 75, 88);

        if (key is "gpu_temp" or "igpu_temp")
            return GradeRange(val, 60, 75, 84);

        if (key == "gpu_hotspot")
            return GradeRange(val, 72, 86, 96);

        if (key == "ram_temp")
            return GradeRange(val, 45, 55, 65);

        if (key.StartsWith("nvme", StringComparison.Ordinal) && key.EndsWith("_temp", StringComparison.Ordinal))
            return GradeRange(val, 48, 60, 70);

        if (key is "mb_vrm_temp" or "mb_chipset_temp")
            return GradeRange(val, 60, 75, 90);

        if (key is "mb_pcie_temp" or "mb_board_temp")
            return GradeRange(val, 50, 65, 75);

        // 5. Ağ Gecikmesi ve Paket Kaybı
        if (key is "eth_dns_ping" or "wifi_dns_ping")
            return GradeRange(val, 35, 80, 150);

        if (key == "eth_packet_loss")
        {
            if (val <= 0.1) return EmeraldBrush;
            if (val <= 1.0) return CyanBrush;
            if (val <= 5.0) return AmberBrush;
            return RoseBrush;
        }

        // 6. Yük / Kullanım Yüzdeleri (CPU, GPU, RAM, Disk Doluluğu vb.)
        return GetGradeBrush(sv.Percent, false);
    }

    private static SolidColorBrush GradeRange(double value, double cyanMin, double amberMin, double roseMin)
    {
        if (value < cyanMin) return EmeraldBrush;
        if (value < amberMin) return CyanBrush;
        if (value < roseMin) return AmberBrush;
        return RoseBrush;
    }

    private static bool IsUnavailableOrOff(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        string trimmed = value.Trim();
        return trimmed is "—" or "--" or "Kapalı" or "Off" or "Bağlı Değil" or "Disconnected";
    }

    private static bool TryParseNumeric(string? raw, out double result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string clean = raw.Trim()
            .Replace("%", string.Empty)
            .Replace("°C", string.Empty)
            .Replace(',', '.');

        int spaceIdx = clean.IndexOf(' ');
        if (spaceIdx > 0) clean = clean[..spaceIdx];

        return double.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out result);
    }
}
