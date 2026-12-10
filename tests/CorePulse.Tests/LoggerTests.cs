using System.IO;
using System.Text;
using CorePulse.Core.Models;
using CorePulse.Core.Services;
using Xunit;

namespace CorePulse.Tests;

public class LoggerTests
{
    [Fact]
    public void TelemetryCsvLogger_WritesUtf8BomHeaderAndNormalizedSamples()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CorePulseCsvTest_" + Guid.NewGuid().ToString("N"));
        string csvPath = Path.Combine(tempDir, "telemetry.csv");
        try
        {
            using (var csv = new TelemetryCsvLogger())
            {
                csv.Start(csvPath);
                Assert.True(csv.IsRecording);

                var sample = new Dictionary<string, SensorWebValue>
                {
                    ["cpu_temp"] = new SensorWebValue { Value = "52,5", Unit = "°C" },
                    ["cpu_usage"] = new SensorWebValue { Value = "35", Unit = "%" },
                    ["gpu_temp"] = new SensorWebValue { Value = "—", Unit = "" }
                };
                csv.WriteSample(sample);
                Assert.Equal(1, csv.SampleCount);
                csv.Stop();
                Assert.False(csv.IsRecording);
            }

            string content = File.ReadAllText(csvPath, Encoding.UTF8);
            Assert.Contains("Timestamp,CPU_Temp_C,CPU_Usage_Pct", content);
            Assert.Contains(",52.5,35,", content);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void RollingFileLogger_ExposesWritableLogPathAndTracksSize()
    {
        RollingFileLogger.Info("Unit test probe");
        RollingFileLogger.Instance.FlushSuppressed();

        Assert.False(string.IsNullOrWhiteSpace(RollingFileLogger.Instance.LogFilePath));
        Assert.True(File.Exists(RollingFileLogger.Instance.LogFilePath));
        Assert.True(RollingFileLogger.Instance.GetCurrentLogSizeBytes() > 0);
    }
}
