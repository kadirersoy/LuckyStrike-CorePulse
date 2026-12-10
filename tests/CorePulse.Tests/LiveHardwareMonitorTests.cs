using CorePulse.Core.Services;
using Xunit;

namespace CorePulse.Tests;

public class LiveHardwareMonitorTests
{
    [Fact]
    public void HistoryRetention_PrunesExpiredSamplesAndComputesStats()
    {
        using var monitor = new LiveHardwareMonitor();
        monitor.SetHistoryRetentionMinutes(5);

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        monitor.RecordHistoryPoint("cpu_temp", 99f, nowMs - 10 * 60_000L); // Expired (10m ago)
        monitor.RecordHistoryPoint("cpu_temp", 40f, nowMs - 60_000L);      // Kept
        monitor.RecordHistoryPoint("cpu_temp", 60f, nowMs - 30_000L);      // Kept
        monitor.RecordHistoryPoint("cpu_temp", 50f, nowMs - 1_000L);       // Kept

        var stats = monitor.GetHistorySeries("cpu_temp", maxDrawPoints: 240);

        Assert.Equal(3, stats.TotalSamples);
        Assert.Equal(40f, stats.Min);
        Assert.Equal(60f, stats.Max);
        Assert.Equal(50f, stats.Avg, precision: 2);
        Assert.Equal(50f, stats.Current);
    }

    [Fact]
    public void GetHistorySeries_DownsamplesLargeSeriesWhilePreservingMinMax()
    {
        using var monitor = new LiveHardwareMonitor();
        monitor.SetHistoryRetentionMinutes(30);

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (int i = 0; i < 600; i++)
        {
            float val = i == 150 ? 95f : (i == 350 ? 12f : 50f);
            monitor.RecordHistoryPoint("cpu_usage", val, nowMs - (600 - i) * 1000L);
        }

        var stats = monitor.GetHistorySeries("cpu_usage", maxDrawPoints: 60);

        Assert.Equal(600, stats.TotalSamples);
        Assert.True(stats.Points.Count <= 62);
        Assert.Contains(stats.Points, p => p.Value == 95f);
        Assert.Contains(stats.Points, p => p.Value == 12f);
        Assert.Equal(12f, stats.Min);
        Assert.Equal(95f, stats.Max);
    }
}
