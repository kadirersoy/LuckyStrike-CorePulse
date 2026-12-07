using System.Globalization;
using System.IO;
using System.Text;
using CorePulse.Core.Models;

namespace CorePulse.Core.Services;

/// <summary>
/// Canlı donanım telemetri örneklerini zaman damgalı UTF-8 BOM CSV dosyasına kaydeder.
/// </summary>
public sealed class TelemetryCsvLogger : IDisposable
{
    private readonly object _lock = new();
    private StreamWriter? _writer;
    private bool _disposed;

    public bool IsRecording { get; private set; }
    public int SampleCount { get; private set; }
    public string? CurrentFilePath { get; private set; }

    public void Start(string filePath)
    {
        if (_disposed) return;
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Dosya yolu boş olamaz.", nameof(filePath));

        lock (_lock)
        {
            StopInternal();

            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read);
            _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            _writer.WriteLine(
                "Timestamp,CPU_Temp_C,CPU_Usage_Pct,CPU_Clock_MHz,CPU_Power_W,CPU_VCore_V," +
                "GPU_Temp_C,GPU_Usage_Pct,GPU_Clock_MHz,GPU_Power_W,GPU_Hotspot_C," +
                "RAM_Temp_C,RAM_Usage_Pct,RAM_Used_GB,LAN_Down_MBs,LAN_Up_MBs,Ping_ms");
            _writer.Flush();

            CurrentFilePath = filePath;
            SampleCount = 0;
            IsRecording = true;
        }
    }

    public void WriteSample(Dictionary<string, SensorWebValue> telemetry)
    {
        if (_disposed || !IsRecording || telemetry == null) return;

        lock (_lock)
        {
            if (_disposed || !IsRecording || _writer == null) return;

            static string Val(Dictionary<string, SensorWebValue> t, string key)
            {
                if (!t.TryGetValue(key, out var item) || string.IsNullOrWhiteSpace(item.Value) || item.Value == "—" || item.Value == "--")
                    return string.Empty;

                string normalized = item.Value.Trim().Replace(',', '.');
                if (normalized.Contains(',') || normalized.Contains('"'))
                    return $"\"{normalized.Replace("\"", "\"\"")}\"";
                return normalized;
            }

            string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var line = string.Join(',',
                ts,
                Val(telemetry, "cpu_temp"),
                Val(telemetry, "cpu_usage"),
                Val(telemetry, "cpu_clock"),
                Val(telemetry, "cpu_power"),
                Val(telemetry, "volt_vcore"),
                Val(telemetry, "gpu_temp"),
                Val(telemetry, "gpu_usage"),
                Val(telemetry, "gpu_clock"),
                Val(telemetry, "gpu_power"),
                Val(telemetry, "gpu_hotspot"),
                Val(telemetry, "ram_temp"),
                Val(telemetry, "ram_usage"),
                Val(telemetry, "ram_used"),
                Val(telemetry, "eth_down"),
                Val(telemetry, "eth_up"),
                Val(telemetry, "eth_dns_ping"));

            _writer.WriteLine(line);
            _writer.Flush();
            SampleCount++;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            StopInternal();
        }
    }

    private void StopInternal()
    {
        IsRecording = false;
        if (_writer != null)
        {
            try
            {
                _writer.Flush();
                _writer.Dispose();
            }
            catch { }
            _writer = null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            StopInternal();
        }
    }
}
