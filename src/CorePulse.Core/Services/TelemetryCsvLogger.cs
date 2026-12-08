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
    private const long MaxFileBytes = 50L * 1024 * 1024; // 50 MB otomatik bölme eşiği
    private const int FlushSampleBatch = 10;
    private static readonly TimeSpan FlushMaxInterval = TimeSpan.FromSeconds(5);

    private const string HeaderLine =
        "Timestamp,CPU_Temp_C,CPU_Usage_Pct,CPU_Clock_MHz,CPU_Power_W,CPU_VCore_V," +
        "GPU_Temp_C,GPU_Usage_Pct,GPU_Clock_MHz,GPU_Power_W,GPU_Hotspot_C," +
        "RAM_Temp_C,RAM_Usage_Pct,RAM_Used_GB,LAN_Down_MBs,LAN_Up_MBs,Ping_ms";

    private readonly object _lock = new();
    private StreamWriter? _writer;
    private string? _baseFilePath;
    private int _partIndex = 1;
    private int _unflushedSamples;
    private DateTime _lastFlushUtc = DateTime.UtcNow;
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

            _baseFilePath = filePath;
            _partIndex = 1;
            OpenWriterLocked(filePath);

            SampleCount = 0;
            IsRecording = true;
        }
    }

    private void OpenWriterLocked(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        _writer.WriteLine(HeaderLine);
        _writer.Flush();
        _unflushedSamples = 0;
        _lastFlushUtc = DateTime.UtcNow;
        CurrentFilePath = path;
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
            SampleCount++;
            _unflushedSamples++;

            DateTime now = DateTime.UtcNow;
            if (_unflushedSamples >= FlushSampleBatch || (now - _lastFlushUtc) >= FlushMaxInterval)
            {
                _writer.Flush();
                _unflushedSamples = 0;
                _lastFlushUtc = now;

                if (_baseFilePath != null && _writer.BaseStream.Length >= MaxFileBytes)
                {
                    try { _writer.Dispose(); } catch { }
                    _partIndex++;
                    string dir = Path.GetDirectoryName(_baseFilePath) ?? string.Empty;
                    string stem = Path.GetFileNameWithoutExtension(_baseFilePath);
                    string ext = Path.GetExtension(_baseFilePath);
                    OpenWriterLocked(Path.Combine(dir, $"{stem}_part{_partIndex}{ext}"));
                }
            }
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
