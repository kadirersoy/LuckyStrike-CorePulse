using System.IO;
using CorePulse.Core.Models;
using CorePulse.Core.Services;
using Xunit;

namespace CorePulse.Tests;

public class ConfigServiceTests
{
    [Theory]
    [InlineData("logo", "logo")]
    [InlineData("CPU_TEMP", "cpu_temp")]
    [InlineData("gpu_temp", "gpu_temp")]
    [InlineData("cpu_usage", "cpu_usage")]
    [InlineData("RAM_USAGE", "ram_usage")]
    [InlineData("unknown_mode", "logo")]
    [InlineData(null, "logo")]
    public void NormalizeTrayIconMode_MapsAllSupportedModes(string? input, string expected)
    {
        Assert.Equal(expected, ConfigService.NormalizeTrayIconMode(input));
    }

    [Theory]
    [InlineData(100, 500)]
    [InlineData(500, 500)]
    [InlineData(1200, 1000)]
    [InlineData(2500, 2000)]
    [InlineData(9000, 5000)]
    public void NormalizePollingInterval_ClampsAndSnaps(int input, int expected)
    {
        Assert.Equal(expected, ConfigService.NormalizePollingInterval(input));
    }

    [Theory]
    [InlineData(-5, 5)]
    [InlineData(0, 5)]
    [InlineData(1, 1)]
    [InlineData(45, 45)]
    [InlineData(999, 120)]
    public void NormalizeHistoryRetentionMinutes_ClampsBetween1And120(int input, int expected)
    {
        Assert.Equal(expected, ConfigService.NormalizeHistoryRetentionMinutes(input));
    }

    [Fact]
    public void SaveAndLoad_RoundTripsWindowPlacementAndCustomHudBounds()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CorePulseTests_" + Guid.NewGuid().ToString("N"));
        string configPath = Path.Combine(tempDir, "config.json");
        try
        {
            var svc = new ConfigService(configPath);
            var settings = new AppSettings
            {
                Language = "en",
                TrayIconMode = "ram_usage",
                PollingIntervalMs = 500,
                HistoryRetentionMinutes = 15,
                MainWindowPlacement = new WindowPlacement
                {
                    Left = 120,
                    Top = 80,
                    Width = 1280,
                    Height = 820,
                    IsMaximized = true
                },
                CustomHuds = new List<CustomHudConfig>
                {
                    new()
                    {
                        Id = "hud_test",
                        Name = "Test HUD",
                        Left = 400,
                        Top = 200,
                        Width = 350,
                        Height = 260,
                        Opacity = 0.85,
                        SensorKeys = new List<string> { "cpu_temp", "gpu_temp" }
                    }
                }
            };

            svc.SaveSettings(settings);
            var loaded = svc.LoadSettings();

            Assert.Equal("en", loaded.Language);
            Assert.Equal("ram_usage", loaded.TrayIconMode);
            Assert.Equal(500, loaded.PollingIntervalMs);
            Assert.Equal(15, loaded.HistoryRetentionMinutes);
            Assert.NotNull(loaded.MainWindowPlacement);
            Assert.Equal(120, loaded.MainWindowPlacement!.Left);
            Assert.True(loaded.MainWindowPlacement.IsMaximized);
            Assert.Single(loaded.CustomHuds);
            Assert.Equal(400, loaded.CustomHuds[0].Left);
            Assert.Equal(0.85, loaded.CustomHuds[0].Opacity);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }
}
