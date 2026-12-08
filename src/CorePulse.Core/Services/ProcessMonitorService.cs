using System.Diagnostics;

namespace CorePulse.Core.Services;

public sealed record ProcessUsageItem(
    string Name,
    double CpuPercent,
    double RamMb,
    int InstanceCount);

public sealed record TopProcessesSnapshot(
    List<ProcessUsageItem> TopCpu,
    List<ProcessUsageItem> TopRam,
    int TotalProcesses);

/// <summary>
/// Sistemde en çok CPU ve RAM kullanan ilk N süreci süreç adına göre toplayıp hafifçe ölçer.
/// </summary>
public sealed class ProcessMonitorService
{
    private readonly object _lock = new();
    private Dictionary<int, TimeSpan> _prevCpuTimes = new();
    private DateTime _prevSampleUtc = DateTime.MinValue;

    public TopProcessesSnapshot GetTopProcesses(int topCount = 5)
    {
        lock (_lock)
        {
            DateTime now = DateTime.UtcNow;
            double elapsedMs = _prevSampleUtc == DateTime.MinValue ? 0 : (now - _prevSampleUtc).TotalMilliseconds;
            int coreCount = Math.Max(1, Environment.ProcessorCount);

            var nextCpuTimes = new Dictionary<int, TimeSpan>(256);
            var agg = new Dictionary<string, (double CpuPct, long RamBytes, int Count)>(StringComparer.OrdinalIgnoreCase);

            Process[] procs;
            try
            {
                procs = Process.GetProcesses();
            }
            catch
            {
                return new TopProcessesSnapshot(new(), new(), 0);
            }

            int totalProcs = procs.Length;

            foreach (var p in procs)
            {
                try
                {
                    int pid = p.Id;
                    if (pid <= 4) continue; // Idle / System

                    string name = p.ProcessName;
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    long memBytes = p.WorkingSet64;
                    double cpuPct = 0;

                    try
                    {
                        TimeSpan totalTime = p.TotalProcessorTime;
                        nextCpuTimes[pid] = totalTime;

                        if (elapsedMs > 100 && _prevCpuTimes.TryGetValue(pid, out var prevTime))
                        {
                            double cpuDeltaMs = (totalTime - prevTime).TotalMilliseconds;
                            if (cpuDeltaMs > 0)
                            {
                                cpuPct = Math.Clamp(cpuDeltaMs / (elapsedMs * coreCount) * 100.0, 0.0, 100.0);
                            }
                        }
                    }
                    catch { }

                    if (agg.TryGetValue(name, out var cur))
                    {
                        agg[name] = (Math.Min(100.0, cur.CpuPct + cpuPct), cur.RamBytes + memBytes, cur.Count + 1);
                    }
                    else
                    {
                        agg[name] = (cpuPct, memBytes, 1);
                    }
                }
                catch { }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }

            _prevCpuTimes = nextCpuTimes;
            _prevSampleUtc = now;

            var items = agg
                .Select(kv => new ProcessUsageItem(
                    kv.Key,
                    Math.Round(kv.Value.CpuPct, 1),
                    Math.Round(kv.Value.RamBytes / (1024.0 * 1024.0), 1),
                    kv.Value.Count))
                .ToList();

            var topCpu = items
                .OrderByDescending(x => x.CpuPercent)
                .ThenByDescending(x => x.RamMb)
                .Take(Math.Max(1, topCount))
                .ToList();

            var topRam = items
                .OrderByDescending(x => x.RamMb)
                .ThenByDescending(x => x.CpuPercent)
                .Take(Math.Max(1, topCount))
                .ToList();

            return new TopProcessesSnapshot(topCpu, topRam, totalProcs);
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _prevCpuTimes.Clear();
            _prevSampleUtc = DateTime.MinValue;
        }
    }
}
