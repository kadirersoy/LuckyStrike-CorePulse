using System.IO;
using System.Text;

namespace CorePulse.Core.Services;

/// <summary>
/// Kurulum veya kullanıcı veri dizinine 2 MB x 2 (maks. 4 MB) döngüsel ve yinelenen hata korumalı log yazar.
/// </summary>
public sealed class RollingFileLogger
{
    public const long MaxFileBytes = 2L * 1024 * 1024; // 2 MB

    private static readonly Lazy<RollingFileLogger> LazyInstance = new(() => new RollingFileLogger());
    public static RollingFileLogger Instance => LazyInstance.Value;

    private readonly object _lock = new();
    private string _lastDedupKey = string.Empty;
    private DateTime _lastDedupUtc = DateTime.MinValue;
    private int _suppressedCount;

    public string LogDirectory { get; }
    public string LogFilePath => Path.Combine(LogDirectory, "corepulse.log");
    public string BackupFilePath => Path.Combine(LogDirectory, "corepulse.log.1");

    private RollingFileLogger()
    {
        LogDirectory = ResolveWritableLogDirectory();
    }

    private static string ResolveWritableLogDirectory()
    {
        string appLocalLogs = Path.Combine(AppContext.BaseDirectory, "logs");
        if (CanWriteToDirectory(appLocalLogs))
            return appLocalLogs;

        string fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CorePulse",
            "logs");
        try { Directory.CreateDirectory(fallback); } catch { }
        return fallback;
    }

    private static bool CanWriteToDirectory(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write_probe");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void Info(string message) => Instance.Write("INFO", message, null);
    public static void Warn(string message) => Instance.Write("WARN", message, null);
    public static void Error(string message, Exception? ex = null) => Instance.Write("ERROR", message, ex);

    public long GetCurrentLogSizeBytes()
    {
        lock (_lock)
        {
            long total = 0;
            try
            {
                if (File.Exists(LogFilePath)) total += new FileInfo(LogFilePath).Length;
                if (File.Exists(BackupFilePath)) total += new FileInfo(BackupFilePath).Length;
            }
            catch { }
            return total;
        }
    }

    public void FlushSuppressed()
    {
        lock (_lock)
        {
            FlushSuppressedLocked();
        }
    }

    private void Write(string level, string message, Exception? ex)
    {
        if (string.IsNullOrWhiteSpace(message) && ex == null) return;

        string formattedMsg = ex == null
            ? message.Trim()
            : $"{message.Trim()} | {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}";

        lock (_lock)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                string dedupKey = $"{level}:{message}";
                if (dedupKey == _lastDedupKey && (now - _lastDedupUtc).TotalSeconds < 60)
                {
                    _suppressedCount++;
                    return;
                }

                FlushSuppressedLocked();
                _lastDedupKey = dedupKey;
                _lastDedupUtc = now;

                AppendLineLocked($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {formattedMsg}");
            }
            catch { }
        }
    }

    private void FlushSuppressedLocked()
    {
        if (_suppressedCount > 0)
        {
            int cnt = _suppressedCount;
            _suppressedCount = 0;
            AppendLineLocked($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INFO] (Önceki mesaj 60 sn içinde {cnt} kez daha tekrarlandı)");
        }
    }

    private void AppendLineLocked(string line)
    {
        Directory.CreateDirectory(LogDirectory);
        RotateIfNeededLocked();
        File.AppendAllText(LogFilePath, line + Environment.NewLine, Encoding.UTF8);
    }

    private void RotateIfNeededLocked()
    {
        try
        {
            if (!File.Exists(LogFilePath)) return;
            var fi = new FileInfo(LogFilePath);
            if (fi.Length < MaxFileBytes) return;

            if (File.Exists(BackupFilePath))
                File.Delete(BackupFilePath);

            File.Move(LogFilePath, BackupFilePath);
        }
        catch { }
    }
}
