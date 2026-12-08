using System.IO;
using System.Text.Json;
using CorePulse.Core.Models;

namespace CorePulse.Core.Services;

public class ConfigService
{
    private static readonly string ConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CorePulse");

    private static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings != null)
                {
                    settings.AutoStandbyFreeThresholdPercent = Math.Clamp(settings.AutoStandbyFreeThresholdPercent, 1, 50);
                    settings.Language = string.Equals(settings.Language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "tr";
                    settings.PollingIntervalMs = NormalizePollingInterval(settings.PollingIntervalMs);
                    settings.TrayIconMode = NormalizeTrayIconMode(settings.TrayIconMode);
                    settings.GameHudRules ??= new List<GameHudRule>();
                    return settings;
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ConfigService] Config okuma hatası: {ex.Message}");
        }

        return new AppSettings();
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            if (!Directory.Exists(ConfigDir))
            {
                Directory.CreateDirectory(ConfigDir);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(ConfigPath, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ConfigService] Config yazma hatası: {ex.Message}");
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

    public static string NormalizeTrayIconMode(string? mode)
    {
        if (string.Equals(mode, "cpu_temp", StringComparison.OrdinalIgnoreCase)) return "cpu_temp";
        if (string.Equals(mode, "gpu_temp", StringComparison.OrdinalIgnoreCase)) return "gpu_temp";
        return "logo";
    }
}
