using System.IO;
using System.Text.Json;
using CorePulse.Core.Models;

namespace CorePulse.Core.Services;

public class ConfigService
{
    private static readonly string DefaultConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CorePulse");

    private static readonly string DefaultConfigPath = Path.Combine(DefaultConfigDir, "config.json");

    private readonly string _configPath;

    public ConfigService(string? configPath = null)
    {
        _configPath = string.IsNullOrWhiteSpace(configPath) ? DefaultConfigPath : configPath;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var json = File.ReadAllText(_configPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings != null)
                {
                    settings.AutoStandbyFreeThresholdPercent = Math.Clamp(settings.AutoStandbyFreeThresholdPercent, 1, 50);
                    settings.Language = string.Equals(settings.Language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "tr";
                    settings.PollingIntervalMs = NormalizePollingInterval(settings.PollingIntervalMs);
                    settings.HistoryRetentionMinutes = NormalizeHistoryRetentionMinutes(settings.HistoryRetentionMinutes);
                    settings.UiZoomFactor = NormalizeUiZoomFactor(settings.UiZoomFactor);
                    settings.TrayIconMode = NormalizeTrayIconMode(settings.TrayIconMode);
                    settings.GameHudRules ??= new List<GameHudRule>();
                    settings.CardSettings ??= new Dictionary<string, CardLayoutSetting>(StringComparer.OrdinalIgnoreCase);
                    settings.CustomHuds ??= new List<CustomHudConfig>();
                    if (settings.CustomHuds.Count == 0)
                    {
                        settings.CustomHuds = CreateDefaultCustomHuds();
                    }
                    return settings;
                }
            }
        }
        catch (Exception ex)
        {
            RollingFileLogger.Error("ConfigService okuma hatası", ex);
        }

        var defaults = new AppSettings
        {
            CustomHuds = CreateDefaultCustomHuds()
        };
        return defaults;
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(_configPath, json);
        }
        catch (Exception ex)
        {
            RollingFileLogger.Error("ConfigService yazma hatası", ex);
        }
    }

    public static int NormalizePollingInterval(int intervalMs)
    {
        return intervalMs switch
        {
            500 or 1000 or 2000 or 5000 => intervalMs,
            <= 750 => 500,
            <= 1500 => 1000,
            <= 3500 => 2000,
            _ => 5000
        };
    }

    public static int NormalizeHistoryRetentionMinutes(int minutes)
    {
        if (minutes <= 0) return 5;
        return Math.Clamp(minutes, 1, 120);
    }

    public static double NormalizeUiZoomFactor(double zoom)
    {
        if (double.IsNaN(zoom) || double.IsInfinity(zoom) || zoom <= 0) return 1.0;
        return Math.Round(Math.Clamp(zoom, 0.55, 1.50), 2);
    }

    public static string NormalizeTrayIconMode(string? mode)
    {
        if (string.Equals(mode, "cpu_temp", StringComparison.OrdinalIgnoreCase)) return "cpu_temp";
        if (string.Equals(mode, "gpu_temp", StringComparison.OrdinalIgnoreCase)) return "gpu_temp";
        if (string.Equals(mode, "cpu_usage", StringComparison.OrdinalIgnoreCase)) return "cpu_usage";
        if (string.Equals(mode, "ram_usage", StringComparison.OrdinalIgnoreCase)) return "ram_usage";
        return "logo";
    }

    public static List<CustomHudConfig> CreateDefaultCustomHuds() => new()
    {
        new CustomHudConfig
        {
            Id = "hud_cpu_mini",
            Name = "CPU Mini HUD",
            Icon = "🖥️",
            Style = "dials",
            SensorKeys = new List<string> { "cpu_temp", "cpu_usage", "cpu_clock", "cpu_power" }
        },
        new CustomHudConfig
        {
            Id = "hud_gpu_game",
            Name = "GPU Oyun HUD",
            Icon = "🎮",
            Style = "dials",
            SensorKeys = new List<string> { "gpu_temp", "gpu_usage", "gpu_vram_used", "gpu_power" }
        },
        new CustomHudConfig
        {
            Id = "hud_dual_core",
            Name = "CPU + GPU HUD",
            Icon = "🎯",
            Style = "bars",
            SensorKeys = new List<string> { "cpu_temp", "cpu_usage", "gpu_temp", "gpu_usage" }
        },
        new CustomHudConfig
        {
            Id = "hud_net_mini",
            Name = "Ağ & Ping HUD",
            Icon = "🌐",
            Style = "compact",
            SensorKeys = new List<string> { "eth_down", "eth_up", "eth_dns_ping" }
        }
    };
}
