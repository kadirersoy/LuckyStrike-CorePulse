namespace CorePulse.Core.Services;

/// <summary>
/// Arka planda gerçek Boş (Free + Zero) RAM yüzdesini izleyip belirlenen eşiğin altına düştüğünde
/// yalnızca Standby (Önbelleğe Alınmış) RAM listesini sessizce temizleyen servis.
/// </summary>
public sealed class AutoStandbyCleanerService : IDisposable
{
    public const int MinThresholdPercent = 1;
    public const int MaxThresholdPercent = 50;
    public const int DefaultThresholdPercent = 5;

    private readonly int _checkIntervalMs;
    private readonly int _cooldownSeconds;
    private readonly long _minStandbyBytesToPurge;
    private readonly Timer _timer;
    private int _isChecking;
    private bool _disposed;
    private DateTime _lastPurgeUtc = DateTime.MinValue;

    public bool IsEnabled { get; private set; }
    public int FreeThresholdPercent { get; private set; } = DefaultThresholdPercent;
    public DateTime? LastPurgeUtc { get; private set; }
    public long LastFreedBytes { get; private set; }
    public int AutoPurgeCount { get; private set; }

    public event Action<string, long, MemoryListSnapshot>? StandbyAutoPurged;

    public AutoStandbyCleanerService(
        int checkIntervalMs = 2000,
        int cooldownSeconds = 15,
        long minStandbyBytesToPurge = 256L * 1024 * 1024)
    {
        _checkIntervalMs = Math.Max(500, checkIntervalMs);
        _cooldownSeconds = Math.Max(1, cooldownSeconds);
        _minStandbyBytesToPurge = Math.Max(0, minStandbyBytesToPurge);

        _timer = new Timer(_ => EvaluateOnce(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Configure(bool enabled, int freeThresholdPercent)
    {
        if (_disposed) return;

        bool wasEnabled = IsEnabled;
        int clamped = Math.Clamp(freeThresholdPercent, MinThresholdPercent, MaxThresholdPercent);
        bool thresholdChanged = clamped != FreeThresholdPercent;

        IsEnabled = enabled;
        FreeThresholdPercent = clamped;

        if (enabled)
        {
            if (!wasEnabled || thresholdChanged)
            {
                _lastPurgeUtc = DateTime.MinValue;
            }
            _timer.Change(500, _checkIntervalMs);
        }
        else
        {
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public (bool Triggered, string? Message, long FreedBytes, MemoryListSnapshot Snapshot) EvaluateOnce(bool ignoreCooldown = false)
    {
        if (_disposed || !IsEnabled)
            return (false, null, 0, default);

        if (Interlocked.Exchange(ref _isChecking, 1) == 1)
            return (false, null, 0, default);

        try
        {
            if (!MemoryOptimizer.IsAdministrator())
                return (false, null, 0, default);

            var snapshot = MemoryOptimizer.GetMemoryListSnapshot();
            if (snapshot.TotalPhysicalBytes <= 0)
                return (false, null, 0, snapshot);

            if (!ignoreCooldown && (DateTime.UtcNow - _lastPurgeUtc).TotalSeconds < _cooldownSeconds)
                return (false, null, 0, snapshot);

            if (snapshot.FreePercentOfTotal < FreeThresholdPercent &&
                snapshot.StandbyBytes >= _minStandbyBytesToPurge)
            {
                var res = MemoryOptimizer.PurgeStandbyMemory();
                _lastPurgeUtc = DateTime.UtcNow;

                if (res.Success)
                {
                    LastPurgeUtc = _lastPurgeUtc;
                    LastFreedBytes = res.FreedBytes;
                    AutoPurgeCount++;
                    StandbyAutoPurged?.Invoke(res.Message, res.FreedBytes, snapshot);
                    return (true, res.Message, res.FreedBytes, snapshot);
                }

                return (false, res.Message, 0, snapshot);
            }

            return (false, null, 0, snapshot);
        }
        finally
        {
            Interlocked.Exchange(ref _isChecking, 0);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsEnabled = false;
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        _timer.Dispose();
    }
}
