using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using CorePulse.Core.Models;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace CorePulse.Core.Services;

public readonly record struct HistorySample(long TimestampUtcMs, float Value);

public sealed record HistorySeriesStats(
    List<HistorySample> Points,
    int TotalSamples,
    float Min,
    float Avg,
    float Max,
    float Current);

public class LiveHardwareMonitor : IDisposable
{
    // ==================== WIN32 MEMORY, CPU, CACHE & WLAN APIs ====================
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint dwClientVersion, IntPtr pReserved, out uint pdwNegotiatedVersion, out IntPtr phClientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr hClientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint OpCode, IntPtr pReserved, out uint pdwDataSize, out IntPtr ppData, IntPtr pWlanOpcodeValueType);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr pMemory);

    private const uint WlanIntfOpcodeCurrentConnection = 7;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        byte[]? lpInBuffer,
        uint nInBufferSize,
        byte[]? lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);
    private const uint FILE_SHARE_READ_WRITE = 0x00000003;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x002D1080;
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public uint isState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DOT11_SSID
    {
        public uint uSSIDLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] ucSSID;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_ASSOCIATION_ATTRIBUTES
    {
        public DOT11_SSID dot11Ssid;
        public uint dot11BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] dot11Bssid;
        public uint dot11PhyType;
        public uint uDot11PhyIndex;
        public uint wlanSignalQuality;
        public uint wlanRxRate;
        public uint wlanTxRate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_ATTRIBUTES
    {
        public uint isState;
        public uint wlanConnectionMode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public WLAN_ASSOCIATION_ATTRIBUTES wlanAssociationAttributes;
    }

    private sealed class GpuReading
    {
        public string Name = string.Empty;
        public float Temp = -1f;
        public float Usage = -1f;
        public float Clock = -1f;
        public float MemClock = -1f;
        public float VramUsed = -1f;
        public float VramTotal = -1f;
        public float Hotspot = -1f;
        public float Power = -1f;
        public float FanRpm = -1f;
        public float FanPct = -1f;
    }

    private sealed class StorageReading
    {
        public string Name = string.Empty;
        public float Temp = -1f;
        public float ReadMb = -1f;
        public float WriteMb = -1f;
        public float Health = -1f;
    }

    private sealed class LhmSnapshot
    {
        public string? CpuName;
        public float CpuTemp = -1f;
        public float CpuHotCore = -1f;
        public float CpuClock = -1f;
        public float CpuPower = -1f;
        public float CpuMaxCoreLoad = -1f;

        public GpuReading? PrimaryGpu;
        public GpuReading? IntegratedGpu;

        public float RamTemp = -1f;

        public string? CoolerName;
        public string? MbName;
        public string? VoltName;

        public readonly List<(string Name, float Rpm)> FanRpms = new();
        public readonly List<(string Name, float Temp)> MbTemps = new();
        public float Volt12v = -1f, Volt5v = -1f, Volt33v = -1f, VoltVcore = -1f, VoltSoc = -1f, VoltDram = -1f;
        public float PsuPower = -1f;

        public readonly List<StorageReading> Storages = new();
    }

    // ==================== STATE VARIABLES ====================
    private const int LhmQueryTimeoutMs = 2500;
    private const int PingTimeoutMs = 1000;
    private const int MaxHistorySafetyCeiling = 15000;
    private const int MaxTimeoutGraceTicks = 2;

    private readonly Computer _computer;
    private readonly System.Timers.Timer _timer;
    private readonly object _lhmLock = new();
    private readonly object _historyLock = new();
    private readonly Dictionary<string, Queue<HistorySample>> _history = new();
    private int _historyRetentionMinutes = 5;

    private static readonly object DriveCacheLock = new();
    private static DateTime _lastDriveScanUtc = DateTime.MinValue;
    private static List<(string Root, float TotalGb, float FreeGb, float UsagePct, int DeviceNumber, string ModelName)> _cachedDrives = new();

    private LhmSnapshot? _lastGoodLhmSnapshot;
    private int _consecutiveLhmTimeouts;
    private int _isCollecting;
    private int _isLhmInFlight;
    private int _isPingInFlight;
    private volatile bool _disposed;

    private ulong _prevIdle, _prevKernel, _prevUser;
    private bool _hasCpuSample;

    private long _prevEthRecv, _prevEthSent, _prevEthPackets, _prevEthErrors;
    private long _prevWifiRecv, _prevWifiSent, _prevWifiPackets;
    private DateTime _prevNetTime = DateTime.UtcNow;
    private bool _hasNetSample;
    private long _lastPingMs = -1;
    private DateTime _lastPingTime = DateTime.MinValue;

    private PerformanceCounter? _cpuPerfCounter;
    private PerformanceCounter? _cpuUtilityCounter;
    private readonly List<PerformanceCounter> _cpuCoreCounters = new();
    private PerformanceCounter? _diskReadCounter;
    private PerformanceCounter? _diskWriteCounter;
    private readonly Dictionary<string, (PerformanceCounter Read, PerformanceCounter Write)> _perDriveIoCounters = new(StringComparer.OrdinalIgnoreCase);
    private readonly float _cpuBaseClockMhz = 0f;

    public bool IsKernelDriverAvailable => PawnIoDriverService.IsInstalled();

    private string _cpuName = "İşlemci";
    private string _gpuName = "Ekran Kartı";
    private string _igpuName = "Dahili GPU";
    private string _ramName = "Sistem Belleği";
    private string _coolerName = "Fan Grubu";
    private string _mbName = "Anakart";
    private string _voltName = "Voltaj & Güç Hatları";
    private string _disk1Name = "Depolama Birimi 1";
    private string _disk2Name = "Depolama Birimi 2";
    private string _disk1Drive = "";
    private string _disk2Drive = "";
    private string _ethName = "Ethernet Adaptörü";
    private string _wifiName = "Wi-Fi Adaptörü";
    private int _detectedRamSpeedMts = 0;

    public Action<string>? LogAction { get; set; }
    public event Action<Dictionary<string, SensorWebValue>>? TelemetryUpdated;

    public LiveHardwareMonitor()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\Description\System\CentralProcessor\0");
            if (key != null)
            {
                if (key.GetValue("~MHz") is int mhz && mhz > 500)
                    _cpuBaseClockMhz = mhz;
                if (key.GetValue("ProcessorNameString") is string procName && !string.IsNullOrWhiteSpace(procName))
                    _cpuName = procName.Replace("8-Core Processor", "").Trim();
            }
        }
        catch { }

        try
        {
            using var biosKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            if (biosKey?.GetValue("BaseBoardProduct") is string boardProd && !string.IsNullOrWhiteSpace(boardProd) && !IsGenericOemString(boardProd))
            {
                string boardMfg = biosKey.GetValue("BaseBoardManufacturer") as string ?? "";
                if (IsGenericOemString(boardMfg)) boardMfg = "";
                _mbName = boardMfg.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase)
                    ? $"MSI {boardProd}".Trim()
                    : $"{boardMfg} {boardProd}".Trim();
            }
        }
        catch { }

        DiscoverGpuFromRegistry();
        DiscoverDisksFromRegistry();
        DiscoverSmbiosRamAndChassis();
        DiscoverConnectedCoolerDevice();

        try
        {
            _cpuPerfCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true);
            _ = _cpuPerfCounter.NextValue();
        }
        catch { _cpuPerfCounter = null; }

        try
        {
            _cpuUtilityCounter = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total", true);
            _ = _cpuUtilityCounter.NextValue();
        }
        catch { _cpuUtilityCounter = null; }

        try
        {
            var procInfoCat = new PerformanceCounterCategory("Processor Information");
            foreach (var inst in procInfoCat.GetInstanceNames())
            {
                if (inst.Contains(',') && !inst.EndsWith("_Total", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var coreCtr = new PerformanceCounter("Processor Information", "% Processor Utility", inst, true);
                        _ = coreCtr.NextValue();
                        _cpuCoreCounters.Add(coreCtr);
                    }
                    catch { }
                }
            }
        }
        catch { }

        try
        {
            _diskReadCounter = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true);
            _diskWriteCounter = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true);
            _ = _diskReadCounter.NextValue();
            _ = _diskWriteCounter.NextValue();
        }
        catch
        {
            _diskReadCounter = null;
            _diskWriteCounter = null;
        }

        InitializePerDriveIoCounters();

        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsStorageEnabled = true,
            IsNetworkEnabled = false,
            IsPsuEnabled = true
        };

        try
        {
            _computer.Open();
        }
        catch { }

        _timer = new System.Timers.Timer(1000);
        _timer.AutoReset = true;
        _timer.Elapsed += (_, _) => CollectAndBroadcast();
    }

    public int PollingIntervalMs { get; private set; } = 1000;

    public void SetPollingInterval(int intervalMs)
    {
        int clamped = Math.Clamp(intervalMs, 500, 5000);
        PollingIntervalMs = clamped;
        _timer.Interval = clamped;
    }

    public void Start()
    {
        if (!_disposed && !_timer.Enabled)
            _timer.Start();
    }

    public void Stop()
    {
        if (_timer.Enabled)
            _timer.Stop();
    }

    public void ReinitializeHardware()
    {
        if (_disposed) return;
        try
        {
            lock (_lhmLock)
            {
                if (_disposed) return;
                try { _computer.Close(); } catch { }
                try { _computer.Open(); } catch { }
            }
        }
        catch (Exception ex)
        {
            LogAction?.Invoke($"ReinitializeHardware warning: {ex.Message}");
        }

        CollectAndBroadcast();
    }

    public int HistoryRetentionMinutes
    {
        get
        {
            lock (_historyLock) return _historyRetentionMinutes;
        }
    }

    public void SetHistoryRetentionMinutes(int minutes)
    {
        int clamped = ConfigService.NormalizeHistoryRetentionMinutes(minutes);
        long cutoffMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - clamped * 60_000L;
        lock (_historyLock)
        {
            _historyRetentionMinutes = clamped;
            foreach (var queue in _history.Values)
            {
                TrimQueueLocked(queue, cutoffMs);
            }
        }
    }

    public void ClearHistory()
    {
        lock (_historyLock)
        {
            _history.Clear();
        }
    }

    public Dictionary<string, List<float>> GetHistorySnapshot()
    {
        lock (_historyLock)
        {
            var copy = new Dictionary<string, List<float>>(_history.Count);
            foreach (var kv in _history)
            {
                copy[kv.Key] = kv.Value.Select(s => s.Value).ToList();
            }
            return copy;
        }
    }

    public List<float> GetRecentValues(string key, int maxCount = 60)
    {
        lock (_historyLock)
        {
            if (!_history.TryGetValue(key, out var queue) || queue.Count == 0)
                return new List<float>(0);

            int skip = Math.Max(0, queue.Count - maxCount);
            return queue.Skip(skip).Select(s => s.Value).ToList();
        }
    }

    public HistorySeriesStats GetHistorySeries(string key, int maxDrawPoints = 240)
    {
        HistorySample[] raw;
        lock (_historyLock)
        {
            if (!_history.TryGetValue(key, out var queue) || queue.Count == 0)
            {
                return new HistorySeriesStats(new List<HistorySample>(), 0, 0, 0, 0, 0);
            }

            long cutoffMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _historyRetentionMinutes * 60_000L;
            TrimQueueLocked(queue, cutoffMs);
            raw = queue.ToArray();
        }

        if (raw.Length == 0)
            return new HistorySeriesStats(new List<HistorySample>(), 0, 0, 0, 0, 0);

        float min = float.MaxValue;
        float max = float.MinValue;
        double sum = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            float v = raw[i].Value;
            if (v < min) min = v;
            if (v > max) max = v;
            sum += v;
        }
        float avg = (float)(sum / raw.Length);
        float cur = raw[^1].Value;

        if (raw.Length <= maxDrawPoints || maxDrawPoints < 4)
        {
            return new HistorySeriesStats(new List<HistorySample>(raw), raw.Length, min, avg, max, cur);
        }

        // Min-Max bucket downsampling: her aralıktaki tepe ve çukuru kaybetmeden en fazla maxDrawPoints nokta üretir
        int buckets = Math.Max(2, maxDrawPoints / 2);
        var sampled = new List<HistorySample>(buckets * 2);
        double step = (double)raw.Length / buckets;

        for (int b = 0; b < buckets; b++)
        {
            int start = (int)(b * step);
            int end = Math.Min(raw.Length, (int)((b + 1) * step));
            if (start >= end) continue;

            HistorySample sMin = raw[start];
            HistorySample sMax = raw[start];
            int iMin = start, iMax = start;
            for (int j = start + 1; j < end; j++)
            {
                if (raw[j].Value < sMin.Value) { sMin = raw[j]; iMin = j; }
                if (raw[j].Value > sMax.Value) { sMax = raw[j]; iMax = j; }
            }

            if (iMin <= iMax)
            {
                sampled.Add(sMin);
                if (iMax != iMin) sampled.Add(sMax);
            }
            else
            {
                sampled.Add(sMax);
                sampled.Add(sMin);
            }
        }

        if (sampled.Count == 0 || sampled[^1].TimestampUtcMs != raw[^1].TimestampUtcMs)
        {
            sampled.Add(raw[^1]);
        }

        return new HistorySeriesStats(sampled, raw.Length, min, avg, max, cur);
    }

    private static void TrimQueueLocked(Queue<HistorySample> queue, long cutoffMs)
    {
        while (queue.Count > MaxHistorySafetyCeiling || (queue.Count > 0 && queue.Peek().TimestampUtcMs < cutoffMs))
        {
            queue.Dequeue();
        }
    }

    internal void RecordHistoryPoint(string key, float value, long? timestampUtcMs = null)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        long nowMs = timestampUtcMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_historyLock)
        {
            long cutoffMs = nowMs - _historyRetentionMinutes * 60_000L;
            if (!_history.TryGetValue(key, out var queue))
            {
                queue = new Queue<HistorySample>(320);
                _history[key] = queue;
            }
            queue.Enqueue(new HistorySample(nowMs, value));
            TrimQueueLocked(queue, cutoffMs);
        }
    }

    private static SensorWebValue NotAvailable() => new() { Value = "—", Unit = "", Percent = 0 };

    private static bool IsIntegratedGpu(IHardware hw)
    {
        string name = hw.Name ?? string.Empty;
        if (hw.HardwareType == HardwareType.GpuIntel)
        {
            return !name.Contains("Arc", StringComparison.OrdinalIgnoreCase);
        }

        if (hw.HardwareType == HardwareType.GpuAmd)
        {
            bool looksIntegrated =
                name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("AMD Radeon Graphics", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Vega Graphics", StringComparison.OrdinalIgnoreCase);

            bool hasDiscreteModel =
                name.Contains(" RX ", StringComparison.OrdinalIgnoreCase) ||
                name.Contains(" R9 ", StringComparison.OrdinalIgnoreCase) ||
                name.Contains(" R7 ", StringComparison.OrdinalIgnoreCase) ||
                name.Contains(" PRO ", StringComparison.OrdinalIgnoreCase) ||
                name.Contains(" XT", StringComparison.OrdinalIgnoreCase);

            return looksIntegrated && !hasDiscreteModel;
        }

        return false;
    }

    private static void CollectSensorsRecursive(IHardware hw, List<ISensor> target)
    {
        hw.Update();
        target.AddRange(hw.Sensors);
        foreach (var sub in hw.SubHardware)
        {
            CollectSensorsRecursive(sub, target);
        }
    }

    private LhmSnapshot? ReadLhmWithTimeout()
    {
        if (_disposed) return null;
        if (Interlocked.CompareExchange(ref _isLhmInFlight, 1, 0) != 0)
        {
            LogAction?.Invoke("LHM previous hardware poll is still running; using grace snapshot.");
            return _consecutiveLhmTimeouts < MaxTimeoutGraceTicks ? _lastGoodLhmSnapshot : null;
        }

        var task = Task.Run(() =>
        {
            try
            {
                if (_disposed) return null;
                lock (_lhmLock)
                {
                    if (_disposed) return null;
                    return ReadLhmSnapshotCore();
                }
            }
            catch (Exception ex)
            {
                LogAction?.Invoke($"LHM Update warning: {ex.Message}");
                return null;
            }
            finally
            {
                Interlocked.Exchange(ref _isLhmInFlight, 0);
            }
        });

        try
        {
            if (task.Wait(LhmQueryTimeoutMs))
            {
                var snap = task.Result;
                if (snap != null)
                {
                    _lastGoodLhmSnapshot = snap;
                    _consecutiveLhmTimeouts = 0;
                    return snap;
                }
                return null;
            }

            _consecutiveLhmTimeouts++;
            LogAction?.Invoke($"LHM Update timed out after {LhmQueryTimeoutMs}ms (grace {_consecutiveLhmTimeouts}/{MaxTimeoutGraceTicks}).");
            return _consecutiveLhmTimeouts <= MaxTimeoutGraceTicks ? _lastGoodLhmSnapshot : null;
        }
        catch
        {
            return _consecutiveLhmTimeouts < MaxTimeoutGraceTicks ? _lastGoodLhmSnapshot : null;
        }
    }

    private static bool IsThresholdOrMetaTempSensor(string? name, bool includeHighLow)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name.Contains("Limit", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Threshold", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Distance", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Resolution", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("TjMax", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (includeHighLow &&
            (name.Contains("Critical", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("High", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("Low", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("Target", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("Trip", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("Offset", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private LhmSnapshot ReadLhmSnapshotCore()
    {
        var snap = new LhmSnapshot();
        var discreteGpus = new List<GpuReading>();
        var integratedGpus = new List<GpuReading>();

        foreach (var hw in _computer.Hardware)
        {
            var allSensors = new List<ISensor>();
            CollectSensorsRecursive(hw, allSensors);

            if (hw.HardwareType == HardwareType.Cpu)
            {
                if (!string.IsNullOrWhiteSpace(hw.Name))
                    snap.CpuName = hw.Name.Replace("8-Core Processor", "").Trim();

                foreach (var s in allSensors)
                {
                    if (!s.Value.HasValue) continue;
                    float val = s.Value.Value;

                    if (s.SensorType == SensorType.Temperature && val > 10 && val < 125 && !IsThresholdOrMetaTempSensor(s.Name, includeHighLow: false))
                    {
                        if (s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("Average", StringComparison.OrdinalIgnoreCase))
                        {
                            snap.CpuTemp = val;
                        }
                        else if (snap.CpuTemp < 0)
                        {
                            snap.CpuTemp = val;
                        }

                        if (val > snap.CpuHotCore)
                            snap.CpuHotCore = val;
                    }
                    else if (s.SensorType == SensorType.Clock && val > 400 && !s.Name.Contains("Bus", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val > snap.CpuClock)
                            snap.CpuClock = val;
                    }
                    else if (s.SensorType == SensorType.Power && val > 0.5f)
                    {
                        if (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || snap.CpuPower < 0)
                            snap.CpuPower = val;
                    }
                    else if (s.SensorType == SensorType.Load &&
                             !s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) &&
                             val >= 0f && val <= 100f)
                    {
                        if (val > snap.CpuMaxCoreLoad)
                            snap.CpuMaxCoreLoad = val;
                    }
                    else if (s.SensorType == SensorType.Voltage && val > 0.3f && val < 2.0f)
                    {
                        string vn = s.Name.ToLowerInvariant();
                        if ((vn.Contains("soc") || vn.Contains("vsoc") || vn.Contains("vddcr_soc") || vn.Contains("nb/soc")) && snap.VoltSoc < 0)
                        {
                            snap.VoltSoc = val;
                        }
                        else if ((vn.Contains("core") || vn.Contains("vcore") || vn.Contains("svi")) &&
                                 !vn.Contains("soc") &&
                                 snap.VoltVcore < 0)
                        {
                            snap.VoltVcore = val;
                        }
                    }
                }
            }
            else if (hw.HardwareType == HardwareType.GpuNvidia || hw.HardwareType == HardwareType.GpuAmd || hw.HardwareType == HardwareType.GpuIntel)
            {
                var gpu = new GpuReading
                {
                    Name = !string.IsNullOrWhiteSpace(hw.Name) ? hw.Name.Trim() : "GPU"
                };

                bool hasHardwareGpuCoreLoad = false;
                foreach (var s in allSensors)
                {
                    if (!s.Value.HasValue) continue;
                    float val = s.Value.Value;

                    if (s.SensorType == SensorType.Temperature && val > 0)
                    {
                        if (s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("Hotspot", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("Memory Junction", StringComparison.OrdinalIgnoreCase))
                        {
                            gpu.Hotspot = val;
                        }
                        else if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) || gpu.Temp < 0)
                        {
                            gpu.Temp = val;
                        }
                    }
                    else if (s.SensorType == SensorType.Load)
                    {
                        if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                        {
                            gpu.Usage = Math.Clamp(val, 0f, 100f);
                            hasHardwareGpuCoreLoad = true;
                        }
                        else if (!hasHardwareGpuCoreLoad && s.Name.Equals("D3D 3D", StringComparison.OrdinalIgnoreCase))
                        {
                            gpu.Usage = Math.Clamp(val, 0f, 100f);
                        }
                    }
                    else if (s.SensorType == SensorType.Clock && val > 0)
                    {
                        if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                            gpu.Clock = val;
                        else if (s.Name.Equals("GPU Memory", StringComparison.OrdinalIgnoreCase))
                            gpu.MemClock = val;
                    }
                    else if (s.SensorType == SensorType.Power && val > 0)
                    {
                        if (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
                            gpu.Power < 0)
                        {
                            gpu.Power = val;
                        }
                    }
                    else if (s.SensorType == SensorType.SmallData && val >= 0)
                    {
                        if (s.Name.Contains("Memory Used", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("D3D Dedicated Memory Used", StringComparison.OrdinalIgnoreCase))
                        {
                            if (gpu.VramUsed < 0 || s.Name.Equals("GPU Memory Used", StringComparison.OrdinalIgnoreCase))
                                gpu.VramUsed = (float)Math.Round(val / 1024f, 1);
                        }
                        else if (s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase) && val > 128)
                        {
                            gpu.VramTotal = (float)Math.Round(val / 1024f, 0);
                        }
                    }
                    else if (s.SensorType == SensorType.Fan && val >= 0f && val < 10000f)
                    {
                        if (val > gpu.FanRpm)
                            gpu.FanRpm = val;
                    }
                    else if (s.SensorType == SensorType.Control && val >= 0f && val <= 100f &&
                             s.Name.Contains("Fan", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val > gpu.FanPct)
                            gpu.FanPct = val;
                    }
                }

                if (IsIntegratedGpu(hw))
                    integratedGpus.Add(gpu);
                else
                    discreteGpus.Add(gpu);
            }
            else if (hw.HardwareType == HardwareType.Memory)
            {
                foreach (var s in allSensors)
                {
                    if (s.SensorType == SensorType.Temperature &&
                        s.Value.HasValue &&
                        s.Value.Value > 10 &&
                        s.Value.Value < 110 &&
                        !IsThresholdOrMetaTempSensor(s.Name, includeHighLow: true))
                    {
                        if (s.Value.Value > snap.RamTemp)
                            snap.RamTemp = s.Value.Value;
                    }
                }
            }
            else if (hw.HardwareType == HardwareType.Motherboard ||
                     hw.HardwareType == HardwareType.SuperIO ||
                     hw.HardwareType == HardwareType.Cooler ||
                     hw.HardwareType == HardwareType.EmbeddedController ||
                     hw.HardwareType == HardwareType.Psu)
            {
                if (hw.HardwareType == HardwareType.Motherboard && !string.IsNullOrWhiteSpace(hw.Name))
                {
                    snap.MbName = hw.Name;
                    foreach (var sub in hw.SubHardware)
                    {
                        if (sub.HardwareType == HardwareType.SuperIO && !string.IsNullOrWhiteSpace(sub.Name))
                            snap.VoltName = sub.Name;
                        else if (sub.HardwareType == HardwareType.Cooler && !string.IsNullOrWhiteSpace(sub.Name))
                            snap.CoolerName = sub.Name;
                    }
                }
                else if (hw.HardwareType == HardwareType.Cooler && !string.IsNullOrWhiteSpace(hw.Name))
                {
                    snap.CoolerName = hw.Name;
                }
                else if ((hw.HardwareType == HardwareType.SuperIO || hw.HardwareType == HardwareType.Psu) && !string.IsNullOrWhiteSpace(hw.Name))
                {
                    snap.VoltName = hw.Name;
                }

                var voltageCandidates = new List<(string Name, float Val)>();
                foreach (var s in allSensors)
                {
                    if (!s.Value.HasValue) continue;
                    float val = s.Value.Value;

                    if (s.SensorType == SensorType.Fan && val > 100 && val < 15000)
                    {
                        snap.FanRpms.Add((s.Name, val));
                    }
                    else if (s.SensorType == SensorType.Temperature && val > 10 && val < 115 && !IsThresholdOrMetaTempSensor(s.Name, includeHighLow: false))
                    {
                        snap.MbTemps.Add((s.Name, val));
                    }
                    else if (s.SensorType == SensorType.Voltage && val > 0.1f)
                    {
                        voltageCandidates.Add((s.Name, val));
                    }
                    else if (hw.HardwareType == HardwareType.Psu && s.SensorType == SensorType.Power && val > 1)
                    {
                        if (s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) || snap.PsuPower < 0)
                            snap.PsuPower = val;
                    }
                }

                var consumedVoltIdx = new HashSet<int>();
                // Pass 1: Named exact keyword matching so rails never steal from each other
                for (int idx = 0; idx < voltageCandidates.Count; idx++)
                {
                    var (rawName, val) = voltageCandidates[idx];
                    string n = rawName.ToLowerInvariant();
                    if ((n.Contains("+12v") || n == "12v") && snap.Volt12v < 0)
                    {
                        snap.Volt12v = val;
                        consumedVoltIdx.Add(idx);
                    }
                    else if ((n.Contains("+5v") || n == "5v") && snap.Volt5v < 0)
                    {
                        snap.Volt5v = val;
                        consumedVoltIdx.Add(idx);
                    }
                    else if ((n.Contains("3.3v") || n.Contains("3vcc") || n.Contains("+3.3")) && snap.Volt33v < 0)
                    {
                        snap.Volt33v = val;
                        consumedVoltIdx.Add(idx);
                    }
                    else if ((n.Contains("dram") || n.Contains("vddq") || n.Contains("vdimm") || n.Contains("ddr")) && snap.VoltDram < 0)
                    {
                        snap.VoltDram = val;
                        consumedVoltIdx.Add(idx);
                    }
                    else if ((n.Contains("soc") || n.Contains("vsoc") || n.Contains("nb/soc") || n.Contains("vccsa") || n.Contains("system agent")) && snap.VoltSoc < 0)
                    {
                        snap.VoltSoc = val;
                        consumedVoltIdx.Add(idx);
                    }
                    else if ((n.Contains("vcore") || n.Contains("cpu core")) && snap.VoltVcore < 0)
                    {
                        snap.VoltVcore = val;
                        consumedVoltIdx.Add(idx);
                    }
                }

                // Pass 2: Range fallback only for unconsumed sensors and unassigned rails
                for (int idx = 0; idx < voltageCandidates.Count; idx++)
                {
                    if (consumedVoltIdx.Contains(idx)) continue;
                    var (_, val) = voltageCandidates[idx];
                    if (val > 11.2f && val < 12.8f && snap.Volt12v < 0)
                        snap.Volt12v = val;
                    else if (val > 4.6f && val < 5.4f && snap.Volt5v < 0)
                        snap.Volt5v = val;
                    else if (val > 3.1f && val < 3.55f && snap.Volt33v < 0)
                        snap.Volt33v = val;
                    else if (val > 1.25f && val < 1.55f && snap.VoltDram < 0)
                        snap.VoltDram = val;
                    else if (val > 0.65f && val < 1.55f && snap.VoltVcore < 0)
                        snap.VoltVcore = val;
                    else if (val > 0.95f && val < 1.35f && snap.VoltSoc < 0)
                        snap.VoltSoc = val;
                }
            }
            else if (hw.HardwareType == HardwareType.Storage)
            {
                var st = new StorageReading
                {
                    Name = !string.IsNullOrWhiteSpace(hw.Name) ? SanitizeHardwareName(hw.Name) : $"Disk {snap.Storages.Count + 1}"
                };

                foreach (var s in allSensors)
                {
                    if (!s.Value.HasValue) continue;
                    float val = s.Value.Value;

                    if (s.SensorType == SensorType.Temperature && val > 5 && val < 110 && st.Temp < 0)
                        st.Temp = val;
                    else if (s.SensorType == SensorType.Throughput && val >= 0)
                    {
                        float mbSec = (float)Math.Round(val / (1024.0 * 1024.0), 1);
                        if (s.Name.Contains("Read", StringComparison.OrdinalIgnoreCase))
                            st.ReadMb = mbSec;
                        else if (s.Name.Contains("Write", StringComparison.OrdinalIgnoreCase))
                            st.WriteMb = mbSec;
                    }
                    else if (s.SensorType == SensorType.Level && s.Name.Contains("Life", StringComparison.OrdinalIgnoreCase))
                    {
                        st.Health = Math.Clamp(val, 0f, 100f);
                    }
                }

                snap.Storages.Add(st);
            }
        }

        if (discreteGpus.Count > 0)
        {
            snap.PrimaryGpu = discreteGpus[0];
            if (integratedGpus.Count > 0)
                snap.IntegratedGpu = integratedGpus[0];
        }
        else if (integratedGpus.Count > 0)
        {
            snap.PrimaryGpu = integratedGpus[0];
        }

        return snap;
    }

    public void CollectAndBroadcast()
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _isCollecting, 1, 0) != 0)
            return;

        try
        {
            var dict = new Dictionary<string, SensorWebValue>();

            // 1. REAL CPU USAGE & BOOST CLOCK
            float cpuUsage = GetRealCpuUsage();
            float perfClockMhz = -1f;
            try
            {
                if (_cpuPerfCounter != null && _cpuBaseClockMhz > 500)
                {
                    float perfPct = _cpuPerfCounter.NextValue();
                    if (perfPct > 10f)
                        perfClockMhz = _cpuBaseClockMhz * (perfPct / 100f);
                }
            }
            catch { }

            // 2. REAL RAM VIA WIN32 GLOBALMEMORYSTATUSEX
            var mem = new MEMORYSTATUSEX();
            float ramLoad = -1f, ramTotalGb = 0f, ramFreeGb = -1f, ramUsedGb = -1f, commitUsedGb = -1f, commitTotalGb = 0f;

            if (GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
            {
                ramLoad = mem.dwMemoryLoad;
                ramTotalGb = (float)Math.Round(mem.ullTotalPhys / (1024.0 * 1024 * 1024), 1);
                ramFreeGb = (float)Math.Round(mem.ullAvailPhys / (1024.0 * 1024 * 1024), 1);
                ramUsedGb = (float)Math.Round((mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024 * 1024), 1);
                commitTotalGb = (float)Math.Round(mem.ullTotalPageFile / (1024.0 * 1024 * 1024), 1);
                ulong commitBytes = mem.ullTotalPageFile > mem.ullAvailPageFile
                    ? (mem.ullTotalPageFile - mem.ullAvailPageFile)
                    : 0;
                commitUsedGb = (float)Math.Round(commitBytes / (1024.0 * 1024 * 1024), 1);
            }

            // 3. REAL NETWORK THROUGHPUT & SIGNAL
            var netInfo = GetRealNetworkTelemetry();

            // 4. REAL DRIVES
            var drives = GetRealDrives();

            float totalDiskReadMb = -1f, totalDiskWriteMb = -1f;
            try
            {
                if (_diskReadCounter != null)
                    totalDiskReadMb = (float)Math.Round(_diskReadCounter.NextValue() / (1024.0 * 1024), 1);
                if (_diskWriteCounter != null)
                    totalDiskWriteMb = (float)Math.Round(_diskWriteCounter.NextValue() / (1024.0 * 1024), 1);
            }
            catch { }

            // 5. LHM HARDWARE SENSORS (WITH TIMEOUT GUARD)
            var lhm = ReadLhmWithTimeout();
            if (lhm != null)
            {
                if (!string.IsNullOrWhiteSpace(lhm.CpuName)) _cpuName = lhm.CpuName;
                if (!string.IsNullOrWhiteSpace(lhm.CoolerName)) _coolerName = lhm.CoolerName;
                if (!string.IsNullOrWhiteSpace(lhm.MbName)) _mbName = lhm.MbName;
                if (!string.IsNullOrWhiteSpace(lhm.VoltName)) _voltName = lhm.VoltName;
                if (lhm.PrimaryGpu != null && !string.IsNullOrWhiteSpace(lhm.PrimaryGpu.Name)) _gpuName = lhm.PrimaryGpu.Name;
                if (lhm.IntegratedGpu != null && !string.IsNullOrWhiteSpace(lhm.IntegratedGpu.Name)) _igpuName = lhm.IntegratedGpu.Name;
            }

            bool pawnIoInstalled = IsKernelDriverAvailable;
            dict["driver_pawnio_installed"] = new SensorWebValue
            {
                Value = pawnIoInstalled ? "1" : "0",
                Unit = "",
                Percent = pawnIoInstalled ? 100 : 0
            };

            // ==================== 1. CPU ====================
            float cpuClock = lhm != null && lhm.CpuClock > 0 ? lhm.CpuClock : perfClockMhz;
            float cpuTemp = lhm != null && lhm.CpuTemp > 0 ? lhm.CpuTemp : -1f;
            if (cpuTemp < 0 && lhm != null)
            {
                var mbCpuTemp = lhm.MbTemps.FirstOrDefault(t => t.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase));
                if (mbCpuTemp.Temp > 0) cpuTemp = mbCpuTemp.Temp;
            }
            float cpuHotCore = lhm != null && lhm.CpuHotCore > 0 ? lhm.CpuHotCore : -1f;
            float cpuPower = lhm != null && lhm.CpuPower > 0 ? lhm.CpuPower : -1f;

            dict["cpu_temp"] = cpuTemp >= 0
                ? new SensorWebValue { Value = Math.Round(cpuTemp).ToString(), Unit = "°C", Percent = Math.Clamp(cpuTemp, 0, 100) }
                : NotAvailable();

            float safeCpuUsage = Math.Clamp(cpuUsage, 0f, 100f);
            dict["cpu_usage"] = new SensorWebValue { Value = Math.Round(safeCpuUsage).ToString(), Unit = "%", Percent = safeCpuUsage };

            dict["cpu_clock"] = cpuClock > 0
                ? new SensorWebValue { Value = Math.Round(cpuClock).ToString(), Unit = "MHz", Percent = Math.Clamp(cpuClock / 5450f * 100, 0, 100) }
                : NotAvailable();

            float cpuMaxCoreLoad = (lhm != null && lhm.CpuMaxCoreLoad >= 0f) ? lhm.CpuMaxCoreLoad : GetWindowsMaxCoreLoad();
            float safeMaxCore = cpuMaxCoreLoad >= 0f ? Math.Clamp(cpuMaxCoreLoad, 0f, 100f) : safeCpuUsage;
            dict["cpu_max_core_load"] = new SensorWebValue
            {
                Value = Math.Round(safeMaxCore).ToString(),
                Unit = "%",
                Percent = safeMaxCore
            };

            dict["cpu_hot_core"] = cpuHotCore >= 0
                ? new SensorWebValue { Value = Math.Round(cpuHotCore).ToString(), Unit = "°C", Percent = Math.Clamp(cpuHotCore, 0, 100) }
                : NotAvailable();

            dict["cpu_power"] = cpuPower > 0
                ? new SensorWebValue { Value = Math.Round(cpuPower, 1).ToString(), Unit = "W", Percent = Math.Clamp(cpuPower / 162f * 100, 0, 100) }
                : NotAvailable();

            // ==================== 2. PRIMARY GPU ====================
            var pGpu = lhm?.PrimaryGpu;
            PopulateGpuEntries(dict, "gpu", pGpu);

            // ==================== 2B. INTEGRATED GPU (IF SEPARATE) ====================
            var iGpu = lhm?.IntegratedGpu;
            bool hasSeparateIgpu = iGpu != null;
            dict["igpu_present"] = new SensorWebValue { Value = hasSeparateIgpu ? "1" : "0", Unit = "", Percent = hasSeparateIgpu ? 100 : 0 };
            PopulateGpuEntries(dict, "igpu", iGpu);

            // ==================== 3. RAM ====================
            float ramTemp = lhm != null && lhm.RamTemp > 0 ? lhm.RamTemp : -1f;
            dict["ram_temp"] = ramTemp > 0
                ? new SensorWebValue { Value = Math.Round(ramTemp).ToString(), Unit = "°C", Percent = Math.Clamp(ramTemp, 0, 100) }
                : NotAvailable();

            dict["ram_usage"] = ramLoad >= 0
                ? new SensorWebValue { Value = Math.Round(Math.Clamp(ramLoad, 0f, 100f)).ToString(), Unit = "%", Percent = Math.Clamp(ramLoad, 0f, 100f) }
                : NotAvailable();

            dict["ram_used"] = ramUsedGb >= 0 && ramTotalGb > 0
                ? new SensorWebValue { Value = Math.Round(ramUsedGb, 1).ToString(), Unit = "GB", Percent = Math.Clamp(ramUsedGb / ramTotalGb * 100, 0, 100) }
                : NotAvailable();

            dict["ram_free"] = ramFreeGb >= 0 && ramTotalGb > 0
                ? new SensorWebValue { Value = Math.Round(ramFreeGb, 1).ToString(), Unit = "GB", Percent = Math.Clamp(ramFreeGb / ramTotalGb * 100, 0, 100) }
                : NotAvailable();

            dict["ram_freq"] = _detectedRamSpeedMts > 0
                ? new SensorWebValue { Value = _detectedRamSpeedMts.ToString(), Unit = "MT/s", Percent = Math.Clamp(_detectedRamSpeedMts / 8000f * 100f, 0, 100) }
                : NotAvailable();

            dict["ram_vdd"] = commitUsedGb >= 0
                ? new SensorWebValue { Value = Math.Round(commitUsedGb, 1).ToString(), Unit = "GB", Percent = commitTotalGb > 0 ? Math.Clamp(commitUsedGb / commitTotalGb * 100, 0, 100) : 0 }
                : NotAvailable();

            // ==================== 4. COOLING & FANS (REAL SENSORS ONLY) ====================
            float coolPumpRpm = -1f, coolRadRpm = -1f, coolIntakeRpm = -1f, coolExhaustRpm = -1f;
            var firstFourFanNames = new List<string>();
            var extraFans = new List<object>();

            if (lhm != null && lhm.FanRpms.Count > 0)
            {
                var pumpEntry = lhm.FanRpms.FirstOrDefault(f => f.Name.Contains("Pump", StringComparison.OrdinalIgnoreCase));
                int pumpIdx = pumpEntry.Rpm > 0
                    ? lhm.FanRpms.IndexOf(pumpEntry)
                    : lhm.FanRpms.Select((f, idx) => (f.Rpm, idx)).OrderByDescending(x => x.Rpm).First().idx;

                pumpEntry = lhm.FanRpms[pumpIdx];
                coolPumpRpm = pumpEntry.Rpm;
                firstFourFanNames.Add(SanitizeHardwareName(pumpEntry.Name));

                var remainingFans = lhm.FanRpms
                    .Where((_, idx) => idx != pumpIdx)
                    .ToList();

                if (remainingFans.Count > 0)
                {
                    coolRadRpm = remainingFans[0].Rpm;
                    firstFourFanNames.Add(SanitizeHardwareName(remainingFans[0].Name));
                }
                if (remainingFans.Count > 1)
                {
                    coolIntakeRpm = remainingFans[1].Rpm;
                    firstFourFanNames.Add(SanitizeHardwareName(remainingFans[1].Name));
                }
                if (remainingFans.Count > 2)
                {
                    coolExhaustRpm = remainingFans[2].Rpm;
                    firstFourFanNames.Add(SanitizeHardwareName(remainingFans[2].Name));
                }

                for (int i = 3; i < remainingFans.Count; i++)
                {
                    var fan = remainingFans[i];
                    float rpm = fan.Rpm;
                    extraFans.Add(new
                    {
                        id = $"cool_extra_{i - 2}",
                        name = SanitizeHardwareName(fan.Name),
                        value = Math.Round(rpm).ToString(),
                        percent = (float)Math.Round(Math.Clamp(rpm / 2800f * 100f, 0f, 100f))
                    });
                }
            }

            dict["cool_pump_rpm"] = coolPumpRpm > 0
                ? new SensorWebValue { Value = Math.Round(coolPumpRpm).ToString(), Unit = "RPM", Percent = (float)Math.Round(Math.Clamp(coolPumpRpm / 5200f * 100f, 0f, 100f)) }
                : NotAvailable();
            dict["cool_rad_rpm"] = coolRadRpm > 0
                ? new SensorWebValue { Value = Math.Round(coolRadRpm).ToString(), Unit = "RPM", Percent = (float)Math.Round(Math.Clamp(coolRadRpm / 2600f * 100f, 0f, 100f)) }
                : NotAvailable();
            dict["cool_intake_rpm"] = coolIntakeRpm > 0
                ? new SensorWebValue { Value = Math.Round(coolIntakeRpm).ToString(), Unit = "RPM", Percent = (float)Math.Round(Math.Clamp(coolIntakeRpm / 2500f * 100f, 0f, 100f)) }
                : NotAvailable();
            dict["cool_exhaust_rpm"] = coolExhaustRpm > 0
                ? new SensorWebValue { Value = Math.Round(coolExhaustRpm).ToString(), Unit = "RPM", Percent = (float)Math.Round(Math.Clamp(coolExhaustRpm / 2800f * 100f, 0f, 100f)) }
                : NotAvailable();

            dict["cool_fan_names_json"] = new SensorWebValue
            {
                Value = JsonSerializer.Serialize(firstFourFanNames),
                Unit = "",
                Percent = 100
            };
            dict["cool_extra_fans_json"] = new SensorWebValue
            {
                Value = JsonSerializer.Serialize(extraFans),
                Unit = "",
                Percent = extraFans.Count > 0 ? 100 : 0
            };

            bool coolerHasData = coolPumpRpm > 0 || coolRadRpm > 0 || coolIntakeRpm > 0 || coolExhaustRpm > 0 || extraFans.Count > 0;
            dict["cooler_has_data"] = new SensorWebValue { Value = coolerHasData ? "1" : "0", Unit = "", Percent = coolerHasData ? 100 : 0 };

            // ==================== 5 & 6. REAL STORAGE DRIVES (PHYSICAL MATCHED) ====================
            var lhmStorages = lhm?.Storages ?? new List<StorageReading>();
            var usedStorageReadings = new HashSet<StorageReading>();

            var drv1 = drives.Count > 0 ? drives[0] : ((string Root, float TotalGb, float FreeGb, float UsagePct, int DeviceNumber, string ModelName)?)null;
            var st1 = MatchStorageReading(drv1, lhmStorages, usedStorageReadings);
            string d1Model = FormatDiskDisplayName(st1?.Name, drv1?.ModelName, null);
            if (!string.IsNullOrEmpty(d1Model)) _disk1Name = d1Model;
            _disk1Drive = drv1.HasValue ? drv1.Value.Root.TrimEnd('\\') : "";

            var (drv1IoRead, drv1IoWrite) = drv1.HasValue ? ReadPerDriveThroughputMb(drv1.Value.Root) : (null, null);
            float? drv1Read = CombineThroughput(st1 != null && st1.ReadMb >= 0 ? st1.ReadMb : null, drv1IoRead ?? (totalDiskReadMb >= 0 ? totalDiskReadMb : null));
            float? drv1Write = CombineThroughput(st1 != null && st1.WriteMb >= 0 ? st1.WriteMb : null, drv1IoWrite ?? (totalDiskWriteMb >= 0 ? totalDiskWriteMb : null));
            PopulateStorageEntries(dict, "nvme1", st1, drv1, drv1Read, drv1Write);

            var drv2 = drives.Count > 1 ? drives[1] : ((string Root, float TotalGb, float FreeGb, float UsagePct, int DeviceNumber, string ModelName)?)null;
            var st2 = MatchStorageReading(drv2, lhmStorages, usedStorageReadings);
            string d2Model = FormatDiskDisplayName(st2?.Name, drv2?.ModelName, null);
            if (!string.IsNullOrEmpty(d2Model)) _disk2Name = d2Model;
            _disk2Drive = drv2.HasValue ? drv2.Value.Root.TrimEnd('\\') : "";

            bool hasSecondDrive = drv2.HasValue || st2 != null;
            dict["disk2_present"] = new SensorWebValue { Value = hasSecondDrive ? "1" : "0", Unit = "", Percent = hasSecondDrive ? 100 : 0 };
            var (drv2IoRead, drv2IoWrite) = drv2.HasValue ? ReadPerDriveThroughputMb(drv2.Value.Root) : (null, null);
            float? drv2Read = CombineThroughput(st2 != null && st2.ReadMb >= 0 ? st2.ReadMb : null, drv2IoRead);
            float? drv2Write = CombineThroughput(st2 != null && st2.WriteMb >= 0 ? st2.WriteMb : null, drv2IoWrite);
            PopulateStorageEntries(dict, "nvme2", st2, drv2, drv2Read, drv2Write);

            int extraDiskCount = Math.Max(0, Math.Min(4, drives.Count - 2));
            dict["disk_extra_count"] = new SensorWebValue
            {
                Value = extraDiskCount.ToString(),
                Unit = "",
                Percent = extraDiskCount > 0 ? 100 : 0
            };

            for (int i = 2; i < Math.Min(6, drives.Count); i++)
            {
                int slotNum = i + 1;
                var extraDrv = drives[i];
                var extraSt = MatchStorageReading(extraDrv, lhmStorages, usedStorageReadings);
                string extraModel = FormatDiskDisplayName(extraSt?.Name, extraDrv.ModelName, null);
                if (string.IsNullOrWhiteSpace(extraModel))
                    extraModel = $"Depolama Birimi {slotNum}";

                var (exIoRead, exIoWrite) = ReadPerDriveThroughputMb(extraDrv.Root);
                float? exRead = CombineThroughput(extraSt != null && extraSt.ReadMb >= 0 ? extraSt.ReadMb : null, exIoRead);
                float? exWrite = CombineThroughput(extraSt != null && extraSt.WriteMb >= 0 ? extraSt.WriteMb : null, exIoWrite);

                PopulateStorageEntries(dict, $"nvme{slotNum}", extraSt, extraDrv, exRead, exWrite);
                dict[$"hw_disk{slotNum}_name"] = new SensorWebValue { Value = extraModel, Unit = "", Percent = 100 };
                dict[$"hw_disk{slotNum}_drive"] = new SensorWebValue { Value = extraDrv.Root.TrimEnd('\\'), Unit = "", Percent = 100 };
            }

            // ==================== 7. NETWORK: ETHERNET ====================
            dict["eth_down"] = new SensorWebValue { Value = Math.Round(netInfo.EthDownMb, 2).ToString(), Unit = "MB/s", Percent = Math.Clamp(netInfo.EthDownMb / 125f * 100, 0, 100) };
            dict["eth_up"] = new SensorWebValue { Value = Math.Round(netInfo.EthUpMb, 2).ToString(), Unit = "MB/s", Percent = Math.Clamp(netInfo.EthUpMb / 125f * 100, 0, 100) };
            dict["eth_dns_ping"] = netInfo.EthConnected && _lastPingMs > 0
                ? new SensorWebValue { Value = _lastPingMs.ToString(), Unit = "ms", Percent = Math.Clamp(_lastPingMs, 1, 100) }
                : NotAvailable();
            dict["eth_packets"] = new SensorWebValue { Value = Math.Round(netInfo.EthPps).ToString(), Unit = "pkt/s", Percent = Math.Clamp(netInfo.EthPps / 5000f * 100, 0, 100) };
            dict["eth_packet_loss"] = new SensorWebValue { Value = Math.Round(netInfo.EthLossPct, 1).ToString(), Unit = "%", Percent = Math.Clamp(netInfo.EthLossPct, 0, 100) };
            dict["eth_ip"] = new SensorWebValue { Value = netInfo.EthIp, Unit = "", Percent = netInfo.EthConnected ? 100 : 0 };
            dict["eth_speed"] = new SensorWebValue { Value = netInfo.EthSpeed, Unit = "", Percent = netInfo.EthConnected ? 100 : 0 };

            // ==================== 8. NETWORK: WI-FI ====================
            dict["wifi_down"] = new SensorWebValue { Value = Math.Round(netInfo.WifiDownMb, 2).ToString(), Unit = "MB/s", Percent = Math.Clamp(netInfo.WifiDownMb / 125f * 100, 0, 100) };
            dict["wifi_up"] = new SensorWebValue { Value = Math.Round(netInfo.WifiUpMb, 2).ToString(), Unit = "MB/s", Percent = Math.Clamp(netInfo.WifiUpMb / 125f * 100, 0, 100) };
            dict["wifi_dns_ping"] = netInfo.WifiConnected && _lastPingMs > 0
                ? new SensorWebValue { Value = _lastPingMs.ToString(), Unit = "ms", Percent = Math.Clamp(_lastPingMs, 1, 100) }
                : NotAvailable();
            dict["wifi_packets"] = new SensorWebValue { Value = Math.Round(netInfo.WifiPps).ToString(), Unit = "pkt/s", Percent = Math.Clamp(netInfo.WifiPps / 5000f * 100, 0, 100) };

            if (!netInfo.WifiConnected)
            {
                dict["wifi_signal"] = new SensorWebValue { Value = "Kapalı", Unit = "", Percent = 0 };
            }
            else if (netInfo.WifiSignalQuality >= 0)
            {
                dict["wifi_signal"] = new SensorWebValue { Value = $"%{netInfo.WifiSignalQuality}", Unit = "", Percent = netInfo.WifiSignalQuality };
            }
            else
            {
                dict["wifi_signal"] = NotAvailable();
            }

            dict["wifi_speed"] = new SensorWebValue { Value = netInfo.WifiSpeed, Unit = "", Percent = netInfo.WifiConnected ? 100 : 0 };

            // ==================== 9. MOTHERBOARD TEMPS, VOLTAGES & SYSTEM POWER ====================
            var mbTemps = lhm?.MbTemps ?? new List<(string Name, float Temp)>();
            var usedMbTempIndices = new HashSet<int>();
            float? vrmTemp = PickMotherboardTemp(mbTemps, usedMbTempIndices, "vrm", "mos");
            float? chipsetTemp = PickMotherboardTemp(mbTemps, usedMbTempIndices, "pch", "chipset");
            float? pcieTemp = PickMotherboardTemp(mbTemps, usedMbTempIndices, "pcie", "m2", "m.2");
            float? boardTemp = PickMotherboardTemp(mbTemps, usedMbTempIndices, "system", "motherboard", "mainboard", "pcb");

            dict["mb_vrm_temp"] = vrmTemp.HasValue
                ? new SensorWebValue { Value = Math.Round(vrmTemp.Value).ToString(), Unit = "°C", Percent = Math.Clamp(vrmTemp.Value, 0, 100) }
                : NotAvailable();
            dict["mb_chipset_temp"] = chipsetTemp.HasValue
                ? new SensorWebValue { Value = Math.Round(chipsetTemp.Value).ToString(), Unit = "°C", Percent = Math.Clamp(chipsetTemp.Value, 0, 100) }
                : NotAvailable();
            dict["mb_pcie_temp"] = pcieTemp.HasValue
                ? new SensorWebValue { Value = Math.Round(pcieTemp.Value).ToString(), Unit = "°C", Percent = Math.Clamp(pcieTemp.Value, 0, 100) }
                : NotAvailable();
            dict["mb_board_temp"] = boardTemp.HasValue
                ? new SensorWebValue { Value = Math.Round(boardTemp.Value).ToString(), Unit = "°C", Percent = Math.Clamp(boardTemp.Value, 0, 100) }
                : NotAvailable();

            dict["volt_12v"] = lhm != null && lhm.Volt12v > 0
                ? new SensorWebValue { Value = Math.Round(lhm.Volt12v, 2).ToString("0.00"), Unit = "V", Percent = Math.Clamp((lhm.Volt12v - 11.4f) / 1.2f * 100f, 0, 100) }
                : NotAvailable();
            dict["volt_5v"] = lhm != null && lhm.Volt5v > 0
                ? new SensorWebValue { Value = Math.Round(lhm.Volt5v, 2).ToString("0.00"), Unit = "V", Percent = Math.Clamp((lhm.Volt5v - 4.75f) / 0.5f * 100f, 0, 100) }
                : NotAvailable();
            dict["volt_33v"] = lhm != null && lhm.Volt33v > 0
                ? new SensorWebValue { Value = Math.Round(lhm.Volt33v, 2).ToString("0.00"), Unit = "V", Percent = Math.Clamp((lhm.Volt33v - 3.13f) / 0.34f * 100f, 0, 100) }
                : NotAvailable();
            dict["volt_vcore"] = lhm != null && lhm.VoltVcore > 0
                ? new SensorWebValue { Value = Math.Round(lhm.VoltVcore, 2).ToString("0.00"), Unit = "V", Percent = Math.Clamp(lhm.VoltVcore / 1.55f * 100f, 0, 100) }
                : NotAvailable();
            dict["volt_soc"] = lhm != null && lhm.VoltSoc > 0
                ? new SensorWebValue { Value = Math.Round(lhm.VoltSoc, 2).ToString("0.00"), Unit = "V", Percent = Math.Clamp(lhm.VoltSoc / 1.35f * 100f, 0, 100) }
                : NotAvailable();
            dict["volt_dram"] = lhm != null && lhm.VoltDram > 0
                ? new SensorWebValue { Value = Math.Round(lhm.VoltDram, 2).ToString("0.00"), Unit = "V", Percent = Math.Clamp(lhm.VoltDram / 1.55f * 100f, 0, 100) }
                : NotAvailable();

            float sysPower = -1f;
            if (lhm != null && lhm.PsuPower > 0)
            {
                sysPower = lhm.PsuPower;
            }
            else if (cpuPower > 0 || (pGpu != null && pGpu.Power > 0))
            {
                sysPower = Math.Max(0f, cpuPower) + (pGpu != null && pGpu.Power > 0 ? pGpu.Power : 0f) + (iGpu != null && iGpu.Power > 0 ? iGpu.Power : 0f);
            }

            dict["sys_power"] = sysPower > 0
                ? new SensorWebValue { Value = Math.Round(sysPower, 1).ToString(), Unit = "W", Percent = Math.Clamp(sysPower / 650f * 100, 0, 100) }
                : NotAvailable();

            bool mbTempsHasData = mbTemps.Count > 0;
            bool mbVoltagesHasData = lhm != null && (lhm.Volt12v > 0 || lhm.Volt5v > 0 || lhm.Volt33v > 0 || lhm.VoltVcore > 0 || lhm.VoltSoc > 0 || lhm.VoltDram > 0);
            dict["mb_temps_has_data"] = new SensorWebValue { Value = mbTempsHasData ? "1" : "0", Unit = "", Percent = mbTempsHasData ? 100 : 0 };
            dict["mb_voltages_has_data"] = new SensorWebValue { Value = mbVoltagesHasData ? "1" : "0", Unit = "", Percent = mbVoltagesHasData ? 100 : 0 };

            // ==================== 10. HARDWARE NAMES ====================
            dict["hw_cpu_name"] = new SensorWebValue { Value = _cpuName, Unit = "", Percent = 100 };
            dict["hw_gpu_name"] = new SensorWebValue { Value = _gpuName, Unit = "", Percent = 100 };
            dict["hw_igpu_name"] = new SensorWebValue { Value = _igpuName, Unit = "", Percent = 100 };
            dict["hw_ram_name"] = new SensorWebValue { Value = _ramName, Unit = "", Percent = 100 };
            dict["hw_cooler_name"] = new SensorWebValue { Value = _coolerName, Unit = "", Percent = 100 };
            dict["hw_mb_name"] = new SensorWebValue { Value = _mbName, Unit = "", Percent = 100 };
            dict["hw_volt_name"] = new SensorWebValue { Value = _voltName, Unit = "", Percent = 100 };
            dict["hw_disk1_name"] = new SensorWebValue { Value = _disk1Name, Unit = "", Percent = 100 };
            dict["hw_disk1_drive"] = new SensorWebValue { Value = _disk1Drive, Unit = "", Percent = 100 };
            dict["hw_disk2_name"] = new SensorWebValue { Value = _disk2Name, Unit = "", Percent = 100 };
            dict["hw_disk2_drive"] = new SensorWebValue { Value = _disk2Drive, Unit = "", Percent = 100 };
            dict["hw_eth_name"] = new SensorWebValue { Value = _ethName, Unit = "", Percent = 100 };
            dict["hw_wifi_name"] = new SensorWebValue { Value = _wifiName, Unit = "", Percent = 100 };

            // ==================== 11. ROLLING HISTORY FOR SPARKLINES ====================
            if (cpuTemp >= 0) RecordHistoryPoint("cpu_temp", Math.Clamp(cpuTemp, 0, 100));
            RecordHistoryPoint("cpu_usage", safeCpuUsage);
            RecordHistoryPoint("cpu_max_core_load", safeMaxCore);
            if (cpuPower > 0) RecordHistoryPoint("cpu_power", cpuPower);
            if (pGpu != null && pGpu.Temp >= 0) RecordHistoryPoint("gpu_temp", Math.Clamp(pGpu.Temp, 0, 100));
            if (pGpu != null && pGpu.Usage >= 0) RecordHistoryPoint("gpu_usage", pGpu.Usage);
            if (pGpu != null && pGpu.Power > 0) RecordHistoryPoint("gpu_power", pGpu.Power);
            if (iGpu != null && iGpu.Usage >= 0) RecordHistoryPoint("igpu_usage", iGpu.Usage);
            if (ramTemp > 0) RecordHistoryPoint("ram_temp", ramTemp);
            if (ramLoad >= 0) RecordHistoryPoint("ram_usage", Math.Clamp(ramLoad, 0f, 100f));
            if (ramUsedGb >= 0) RecordHistoryPoint("ram_used", ramUsedGb);
            RecordHistoryPoint("eth_down", netInfo.EthDownMb);
            RecordHistoryPoint("eth_up", netInfo.EthUpMb);
            RecordHistoryPoint("wifi_down", netInfo.WifiDownMb);
            RecordHistoryPoint("wifi_up", netInfo.WifiUpMb);

            TelemetryUpdated?.Invoke(dict);
        }
        catch (Exception ex)
        {
            LogAction?.Invoke($"CollectAndBroadcast EXCEPTION: {ex}");
        }
        finally
        {
            Interlocked.Exchange(ref _isCollecting, 0);
        }
    }

    public static string SanitizeHardwareName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        Span<char> buf = stackalloc char[raw.Length];
        int len = 0;
        foreach (char c in raw)
        {
            if (c < 32 || c == 127) continue;
            buf[len++] = c == '\u00A0' ? ' ' : c;
        }
        if (len == 0)
            return string.Empty;

        string stripped = new string(buf[..len]);
        return string.Join(" ", stripped.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static float? CombineThroughput(float? lhmMb, float? perfMb)
    {
        if (lhmMb.HasValue && perfMb.HasValue)
            return Math.Max(lhmMb.Value, perfMb.Value);
        return lhmMb ?? perfMb;
    }

    private static float? PickMotherboardTemp(List<(string Name, float Temp)> list, HashSet<int> used, params string[] keywords)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (used.Contains(i)) continue;
            string n = list[i].Name;
            foreach (string kw in keywords)
            {
                if (n.Contains(kw, StringComparison.OrdinalIgnoreCase))
                {
                    used.Add(i);
                    return list[i].Temp;
                }
            }
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (used.Contains(i)) continue;
            if (list[i].Name.Contains("CPU", StringComparison.OrdinalIgnoreCase)) continue;
            used.Add(i);
            return list[i].Temp;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (used.Add(i))
                return list[i].Temp;
        }

        return null;
    }

    private static string FormatDiskDisplayName(string? lhmName, string? hardwareModel, string? driveRoot)
    {
        string raw = !string.IsNullOrWhiteSpace(lhmName) ? lhmName : (hardwareModel ?? string.Empty);
        string clean = SanitizeHardwareName(raw);
        if (string.IsNullOrWhiteSpace(clean))
            return string.Empty;

        if (!string.IsNullOrWhiteSpace(driveRoot))
            return $"{clean} ({driveRoot.TrimEnd('\\')})";

        return clean;
    }

    private static void PopulateGpuEntries(Dictionary<string, SensorWebValue> dict, string prefix, GpuReading? gpu)
    {
        if (gpu == null)
        {
            dict[$"{prefix}_temp"] = NotAvailable();
            dict[$"{prefix}_usage"] = NotAvailable();
            dict[$"{prefix}_clock"] = NotAvailable();
            dict[$"{prefix}_vram_used"] = NotAvailable();
            dict[$"{prefix}_hotspot"] = NotAvailable();
            dict[$"{prefix}_power"] = NotAvailable();
            dict[$"{prefix}_mem_clock"] = NotAvailable();
            dict[$"{prefix}_fan_rpm"] = NotAvailable();
            return;
        }

        dict[$"{prefix}_temp"] = gpu.Temp >= 0
            ? new SensorWebValue { Value = Math.Round(gpu.Temp).ToString(), Unit = "°C", Percent = Math.Clamp(gpu.Temp, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_usage"] = gpu.Usage >= 0
            ? new SensorWebValue { Value = Math.Round(gpu.Usage).ToString(), Unit = "%", Percent = gpu.Usage }
            : NotAvailable();

        dict[$"{prefix}_clock"] = gpu.Clock > 0
            ? new SensorWebValue { Value = Math.Round(gpu.Clock).ToString(), Unit = "MHz", Percent = Math.Clamp(gpu.Clock / 3100f * 100, 0, 100) }
            : NotAvailable();

        if (gpu.VramUsed >= 0 && gpu.VramTotal > 0)
        {
            dict[$"{prefix}_vram_used"] = new SensorWebValue
            {
                Value = $"{Math.Round(gpu.VramUsed, 1)} / {Math.Round(gpu.VramTotal)}",
                Unit = "GB",
                Percent = Math.Clamp(gpu.VramUsed / gpu.VramTotal * 100, 0, 100)
            };
        }
        else if (gpu.VramUsed >= 0)
        {
            dict[$"{prefix}_vram_used"] = new SensorWebValue
            {
                Value = Math.Round(gpu.VramUsed, 1).ToString(),
                Unit = "GB",
                Percent = 0
            };
        }
        else
        {
            dict[$"{prefix}_vram_used"] = NotAvailable();
        }

        dict[$"{prefix}_hotspot"] = gpu.Hotspot >= 0
            ? new SensorWebValue { Value = Math.Round(gpu.Hotspot).ToString(), Unit = "°C", Percent = Math.Clamp(gpu.Hotspot, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_power"] = gpu.Power > 0
            ? new SensorWebValue { Value = Math.Round(gpu.Power, 1).ToString(), Unit = "W", Percent = Math.Clamp(gpu.Power / 360f * 100, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_mem_clock"] = gpu.MemClock > 0
            ? new SensorWebValue { Value = Math.Round(gpu.MemClock).ToString(), Unit = "MHz", Percent = Math.Clamp(gpu.MemClock / 16000f * 100, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_fan_rpm"] = gpu.FanRpm >= 0
            ? new SensorWebValue
            {
                Value = Math.Round(gpu.FanRpm).ToString(),
                Unit = "RPM",
                Percent = gpu.FanPct >= 0 ? Math.Clamp(gpu.FanPct, 0, 100) : Math.Clamp(gpu.FanRpm / 3500f * 100, 0, 100)
            }
            : NotAvailable();
    }

    private static void PopulateStorageEntries(
        Dictionary<string, SensorWebValue> dict,
        string prefix,
        StorageReading? st,
        (string Root, float TotalGb, float FreeGb, float UsagePct, int DeviceNumber, string ModelName)? drv,
        float? readMb,
        float? writeMb)
    {
        dict[$"{prefix}_temp"] = st != null && st.Temp > 0
            ? new SensorWebValue { Value = Math.Round(st.Temp).ToString(), Unit = "°C", Percent = Math.Clamp(st.Temp, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_usage"] = drv.HasValue
            ? new SensorWebValue { Value = Math.Round(drv.Value.UsagePct).ToString(), Unit = "%", Percent = Math.Clamp(drv.Value.UsagePct, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_read"] = readMb.HasValue
            ? new SensorWebValue { Value = Math.Round(readMb.Value, 1).ToString(), Unit = "MB/s", Percent = Math.Clamp(readMb.Value / 7000f * 100, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_write"] = writeMb.HasValue
            ? new SensorWebValue { Value = Math.Round(writeMb.Value, 1).ToString(), Unit = "MB/s", Percent = Math.Clamp(writeMb.Value / 6000f * 100, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_health"] = st != null && st.Health >= 0
            ? new SensorWebValue { Value = Math.Round(st.Health).ToString(), Unit = "%", Percent = Math.Clamp(st.Health, 0, 100) }
            : NotAvailable();

        dict[$"{prefix}_free"] = drv.HasValue
            ? new SensorWebValue
            {
                Value = $"{Math.Round(drv.Value.FreeGb)} / {Math.Round(drv.Value.TotalGb)}",
                Unit = "GB",
                Percent = Math.Clamp(drv.Value.FreeGb / Math.Max(1f, drv.Value.TotalGb) * 100, 0, 100)
            }
            : NotAvailable();
    }

    private static int GetWifiSignalQuality()
    {
        IntPtr clientHandle = IntPtr.Zero;
        IntPtr ifListPtr = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out clientHandle) != 0 || clientHandle == IntPtr.Zero)
                return -1;

            if (WlanEnumInterfaces(clientHandle, IntPtr.Zero, out ifListPtr) != 0 || ifListPtr == IntPtr.Zero)
                return -1;

            int count = Marshal.ReadInt32(ifListPtr, 0);
            int entryOffset = 8; // dwNumberOfItems (4) + dwIndex (4)
            int entrySize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();

            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(IntPtr.Add(ifListPtr, entryOffset + i * entrySize));
                if (info.isState != 1) // wlan_interface_state_connected = 1
                    continue;

                Guid guid = info.InterfaceGuid;
                if (WlanQueryInterface(clientHandle, ref guid, WlanIntfOpcodeCurrentConnection, IntPtr.Zero, out _, out IntPtr dataPtr, IntPtr.Zero) == 0 && dataPtr != IntPtr.Zero)
                {
                    try
                    {
                        var conn = Marshal.PtrToStructure<WLAN_CONNECTION_ATTRIBUTES>(dataPtr);
                        return (int)Math.Clamp(conn.wlanAssociationAttributes.wlanSignalQuality, 0u, 100u);
                    }
                    finally
                    {
                        WlanFreeMemory(dataPtr);
                    }
                }
            }
        }
        catch { }
        finally
        {
            if (ifListPtr != IntPtr.Zero) WlanFreeMemory(ifListPtr);
            if (clientHandle != IntPtr.Zero) WlanCloseHandle(clientHandle, IntPtr.Zero);
        }

        return -1;
    }

    private static bool IsGenericOemString(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return true;
        string s = val.Trim();
        return s.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
               s.Equals("Undefined", StringComparison.OrdinalIgnoreCase) ||
               s.Equals("Default string", StringComparison.OrdinalIgnoreCase) ||
               s.Contains("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase) ||
               s.Equals("System Product Name", StringComparison.OrdinalIgnoreCase) ||
               s.Equals("Not Specified", StringComparison.OrdinalIgnoreCase);
    }

    private void DiscoverGpuFromRegistry()
    {
        try
        {
            using var displayClass = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (displayClass == null) return;
            foreach (var subName in displayClass.GetSubKeyNames())
            {
                if (!subName.StartsWith("0")) continue;
                using var sub = displayClass.OpenSubKey(subName);
                if (sub?.GetValue("DriverDesc") is string desc && !string.IsNullOrWhiteSpace(desc))
                {
                    if (!desc.Contains("Basic", StringComparison.OrdinalIgnoreCase) &&
                        !desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) &&
                        !desc.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase))
                    {
                        _gpuName = desc.Trim();
                        return;
                    }
                    if (_gpuName == "Ekran Kartı")
                        _gpuName = desc.Trim();
                }
            }
        }
        catch { }
    }

    private void DiscoverDisksFromRegistry()
    {
        try
        {
            using var diskEnum = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\disk\Enum");
            if (diskEnum == null) return;

            for (int i = 0; i < 2; i++)
            {
                if (diskEnum.GetValue(i.ToString()) is string pnpId && !string.IsNullOrWhiteSpace(pnpId))
                {
                    using var devKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + pnpId);
                    if (devKey?.GetValue("FriendlyName") is string friendly && !string.IsNullOrWhiteSpace(friendly))
                    {
                        if (i == 0) _disk1Name = friendly.Trim();
                        else if (i == 1) _disk2Name = friendly.Trim();
                    }
                }
            }
        }
        catch { }
    }

    private void DiscoverSmbiosRamAndChassis()
    {
        try
        {
            var mem = new MEMORYSTATUSEX();
            int totalGb = GlobalMemoryStatusEx(mem)
                ? (int)Math.Round(mem.ullTotalPhys / (1024.0 * 1024 * 1024))
                : 0;

            using var smbiosKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\mssmbios\Data");
            if (smbiosKey?.GetValue("SMBiosData") is not byte[] raw || raw.Length < 16)
            {
                if (totalGb > 0) _ramName = $"{totalGb} GB Sistem Belleği";
                return;
            }

            string foundMfg = "";
            string foundPart = "";
            string ddrType = "";
            int foundSpeed = 0;
            long smbiosTotalMb = 0;

            int pos = 8;
            while (pos + 4 < raw.Length)
            {
                byte type = raw[pos];
                byte len = raw[pos + 1];
                if (len < 4 || pos + len > raw.Length) break;

                var strings = new List<string>();
                int sPos = pos + len;
                while (sPos < raw.Length)
                {
                    int end = sPos;
                    while (end < raw.Length && raw[end] != 0) end++;
                    if (end > sPos)
                    {
                        strings.Add(System.Text.Encoding.ASCII.GetString(raw, sPos, end - sPos).Trim());
                        sPos = end + 1;
                        if (sPos < raw.Length && raw[sPos] == 0) { sPos++; break; }
                    }
                    else
                    {
                        sPos += 2;
                        break;
                    }
                }

                if (type == 17 && len >= 27)
                {
                    ushort size = BitConverter.ToUInt16(raw, pos + 12);
                    if (size > 0 && size != 0xFFFF)
                    {
                        if (size == 0x7FFF && len >= 32)
                        {
                            uint extMb = BitConverter.ToUInt32(raw, pos + 28) & 0x7FFFFFFFu;
                            smbiosTotalMb += extMb;
                        }
                        else if ((size & 0x8000) == 0)
                        {
                            smbiosTotalMb += size;
                        }

                        byte memType = raw[pos + 18];
                        ushort speed = BitConverter.ToUInt16(raw, pos + 21);
                        byte mfgIdx = raw[pos + 23];
                        byte partIdx = raw[pos + 26];

                        string mfg = (mfgIdx > 0 && mfgIdx <= strings.Count) ? strings[mfgIdx - 1] : "";
                        string part = (partIdx > 0 && partIdx <= strings.Count) ? strings[partIdx - 1] : "";

                        if (!IsGenericOemString(mfg) && string.IsNullOrEmpty(foundMfg))
                            foundMfg = mfg;
                        if (!IsGenericOemString(part) && string.IsNullOrEmpty(foundPart))
                            foundPart = part;
                        if (speed > 0 && foundSpeed == 0)
                            foundSpeed = speed;
                        if (string.IsNullOrEmpty(ddrType))
                        {
                            ddrType = memType switch
                            {
                                34 => "DDR5",
                                26 => "DDR4",
                                24 => "DDR3",
                                _ => ""
                            };
                        }
                    }
                }
                else if (type == 3 && len >= 9 && _coolerName == "Fan Grubu")
                {
                    byte verIdx = raw[pos + 6];
                    string ver = (verIdx > 0 && verIdx <= strings.Count) ? strings[verIdx - 1] : "";
                    if (!IsGenericOemString(ver) && ver.Length > 4 && !double.TryParse(ver, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out _))
                    {
                        _coolerName = ver;
                    }
                }

                pos = sPos;
            }

            if (foundSpeed > 0)
                _detectedRamSpeedMts = foundSpeed;
            if (smbiosTotalMb >= 1024)
                totalGb = (int)Math.Round(smbiosTotalMb / 1024.0);

            string capSuffix = totalGb > 0
                ? (!string.IsNullOrEmpty(ddrType) ? $"({totalGb} GB {ddrType})" : $"({totalGb} GB)")
                : ddrType;

            if (!string.IsNullOrEmpty(foundMfg) && !string.IsNullOrEmpty(foundPart))
                _ramName = $"{foundMfg} {foundPart} {capSuffix}".Trim();
            else if (!string.IsNullOrEmpty(foundPart))
                _ramName = $"{foundPart} {capSuffix}".Trim();
            else if (!string.IsNullOrEmpty(foundMfg))
                _ramName = $"{foundMfg} {capSuffix}".Trim();
            else if (totalGb > 0)
                _ramName = $"{totalGb} GB {ddrType} Sistem Belleği".Replace("  ", " ").Trim();
        }
        catch { }
    }

    private void DiscoverConnectedCoolerDevice()
    {
        try
        {
            string[] coolerKeywords =
            {
                "LianLi", "Lian Li", "Galahad", "GA_II", "HydroShift", "UNI FAN",
                "Arctic", "Liquid Freezer", "NZXT", "Kraken", "Corsair", "iCUE",
                "Commander", "Cooler Master", "DeepCool", "Thermaltake", "Noctua",
                "Phanteks", "be quiet", "Ryujin", "Ryuo", "CoreLiquid", "Aquacomputer",
                "AIO", "Cooler", "Fan Controller"
            };

            using var servicesKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (servicesKey == null) return;

            foreach (var svcName in servicesKey.GetSubKeyNames())
            {
                using var enumKey = servicesKey.OpenSubKey(svcName + @"\Enum");
                if (enumKey == null) continue;

                int count = enumKey.GetValue("Count") is int c ? c : 0;
                for (int i = 0; i < count; i++)
                {
                    if (enumKey.GetValue(i.ToString()) is not string instancePath || string.IsNullOrWhiteSpace(instancePath))
                        continue;
                    if (!instancePath.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) &&
                        !instancePath.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase))
                        continue;

                    using var devKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instancePath);
                    if (devKey == null) continue;

                    string friendly = devKey.GetValue("FriendlyName") as string ?? "";
                    if (string.IsNullOrWhiteSpace(friendly)) continue;

                    foreach (var kw in coolerKeywords)
                    {
                        if (friendly.Contains(kw, StringComparison.OrdinalIgnoreCase))
                        {
                            _coolerName = friendly.Trim();
                            return;
                        }
                    }
                }
            }
        }
        catch { }
    }

    private float GetRealCpuUsage()
    {
        try
        {
            if (_cpuUtilityCounter != null)
            {
                float util = _cpuUtilityCounter.NextValue();
                if (util > 0.1f)
                    return Math.Clamp((float)Math.Round(util), 0, 100);
            }
        }
        catch { }

        if (!GetSystemTimes(out var idle, out var kernel, out var user))
            return 0f;

        ulong curIdle = idle.ToUInt64();
        ulong curKernel = kernel.ToUInt64();
        ulong curUser = user.ToUInt64();

        if (!_hasCpuSample)
        {
            _prevIdle = curIdle;
            _prevKernel = curKernel;
            _prevUser = curUser;
            _hasCpuSample = true;
            return 0f;
        }

        ulong diffIdle = curIdle - _prevIdle;
        ulong diffKernel = curKernel - _prevKernel;
        ulong diffUser = curUser - _prevUser;

        _prevIdle = curIdle;
        _prevKernel = curKernel;
        _prevUser = curUser;

        ulong totalSys = diffKernel + diffUser;
        if (totalSys == 0) return 0f;

        float usage = (float)(totalSys - diffIdle) / totalSys * 100f;
        return Math.Clamp((float)Math.Round(usage), 0, 100);
    }

    private struct NetworkTelemetryResult
    {
        public float EthDownMb;
        public float EthUpMb;
        public float EthPps;
        public float EthLossPct;
        public bool EthConnected;
        public string EthIp;
        public string EthSpeed;

        public float WifiDownMb;
        public float WifiUpMb;
        public float WifiPps;
        public bool WifiConnected;
        public int WifiSignalQuality;
        public string WifiIp;
        public string WifiSpeed;
    }

    private NetworkTelemetryResult GetRealNetworkTelemetry()
    {
        var res = new NetworkTelemetryResult
        {
            EthIp = "Bağlı Değil",
            EthSpeed = "Bağlı Değil",
            WifiIp = "Bağlı Değil",
            WifiSpeed = "Bağlı Değil",
            WifiSignalQuality = -1
        };

        long ethRecv = 0, ethSent = 0, ethPkts = 0, ethErrors = 0;
        long wifiRecv = 0, wifiSent = 0, wifiPkts = 0;

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    continue;

                string desc = ni.Description;
                if (desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Miniport", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Filter", StringComparison.OrdinalIgnoreCase))
                    continue;

                bool isUp = ni.OperationalStatus == OperationalStatus.Up;

                if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                {
                    if (!string.IsNullOrWhiteSpace(desc)) _ethName = desc;
                    if (isUp)
                    {
                        res.EthConnected = true;
                        var stats = ni.GetIPStatistics();
                        ethRecv += stats.BytesReceived;
                        ethSent += stats.BytesSent;
                        ethPkts += stats.UnicastPacketsReceived + stats.UnicastPacketsSent;
                        ethErrors += stats.IncomingPacketsDiscarded + stats.IncomingPacketsWithErrors + stats.OutgoingPacketsDiscarded + stats.OutgoingPacketsWithErrors;

                        res.EthSpeed = FormatLinkSpeed(ni.Speed);
                        string ip = GetIPv4Address(ni);
                        if (!string.IsNullOrEmpty(ip)) res.EthIp = ip;
                    }
                }
                else if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                {
                    if (!string.IsNullOrWhiteSpace(desc)) _wifiName = desc;
                    if (isUp)
                    {
                        res.WifiConnected = true;
                        var stats = ni.GetIPStatistics();
                        wifiRecv += stats.BytesReceived;
                        wifiSent += stats.BytesSent;
                        wifiPkts += stats.UnicastPacketsReceived + stats.UnicastPacketsSent;

                        res.WifiSpeed = FormatLinkSpeed(ni.Speed);
                        string ip = GetIPv4Address(ni);
                        if (!string.IsNullOrEmpty(ip)) res.WifiIp = ip;
                    }
                }
            }
        }
        catch { }

        if (res.WifiConnected)
        {
            res.WifiSignalQuality = GetWifiSignalQuality();
        }

        DateTime now = DateTime.UtcNow;
        double seconds = (now - _prevNetTime).TotalSeconds;
        _prevNetTime = now;

        if (!res.EthConnected && !res.WifiConnected)
        {
            _lastPingMs = -1;
        }
        else if ((now - _lastPingTime).TotalSeconds >= 5)
        {
            if (Interlocked.CompareExchange(ref _isPingInFlight, 1, 0) == 0)
            {
                _lastPingTime = now;
                _ = Task.Run(() =>
                {
                    try
                    {
                        using var ping = new Ping();
                        var reply = ping.Send("1.1.1.1", PingTimeoutMs);
                        if (reply.Status == IPStatus.Success)
                            _lastPingMs = Math.Max(1, reply.RoundtripTime);
                        else
                            _lastPingMs = -1;
                    }
                    catch
                    {
                        _lastPingMs = -1;
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _isPingInFlight, 0);
                    }
                });
            }
        }

        if (!_hasNetSample || seconds <= 0.2)
        {
            _prevEthRecv = ethRecv; _prevEthSent = ethSent; _prevEthPackets = ethPkts; _prevEthErrors = ethErrors;
            _prevWifiRecv = wifiRecv; _prevWifiSent = wifiSent; _prevWifiPackets = wifiPkts;
            _hasNetSample = true;
            return res;
        }

        long deltaEthPkts = Math.Max(0, ethPkts - _prevEthPackets);
        long deltaEthErrs = Math.Max(0, ethErrors - _prevEthErrors);

        res.EthDownMb = (float)Math.Round(Math.Max(0, (ethRecv - _prevEthRecv) / seconds) / (1024.0 * 1024), 2);
        res.EthUpMb = (float)Math.Round(Math.Max(0, (ethSent - _prevEthSent) / seconds) / (1024.0 * 1024), 2);
        res.EthPps = (float)Math.Round(deltaEthPkts / seconds, 0);
        res.EthLossPct = (deltaEthPkts + deltaEthErrs) > 0
            ? (float)Math.Round(deltaEthErrs * 100.0 / (deltaEthPkts + deltaEthErrs), 1)
            : 0f;

        res.WifiDownMb = (float)Math.Round(Math.Max(0, (wifiRecv - _prevWifiRecv) / seconds) / (1024.0 * 1024), 2);
        res.WifiUpMb = (float)Math.Round(Math.Max(0, (wifiSent - _prevWifiSent) / seconds) / (1024.0 * 1024), 2);
        res.WifiPps = (float)Math.Round(Math.Max(0, (wifiPkts - _prevWifiPackets) / seconds), 0);

        _prevEthRecv = ethRecv; _prevEthSent = ethSent; _prevEthPackets = ethPkts; _prevEthErrors = ethErrors;
        _prevWifiRecv = wifiRecv; _prevWifiSent = wifiSent; _prevWifiPackets = wifiPkts;

        return res;
    }

    private static string FormatLinkSpeed(long bps)
    {
        if (bps <= 0) return "Bağlı Değil";
        if (bps >= 1_000_000_000)
            return $"{Math.Round(bps / 1_000_000_000.0, 1)} Gbps";
        return $"{Math.Round(bps / 1_000_000.0, 0)} Mbps";
    }

    private static string GetIPv4Address(NetworkInterface ni)
    {
        try
        {
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                    return ua.Address.ToString();
            }
        }
        catch { }
        return "";
    }

    private void InitializePerDriveIoCounters()
    {
        try
        {
            var cat = new PerformanceCounterCategory("PhysicalDisk");
            var instances = cat.GetInstanceNames();
            foreach (var inst in instances)
            {
                if (inst.Equals("_Total", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = inst.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                foreach (var p in parts)
                {
                    if (p.Length == 2 && char.IsLetter(p[0]) && p[1] == ':')
                    {
                        string key = p.ToUpperInvariant();
                        if (!_perDriveIoCounters.ContainsKey(key))
                        {
                            try
                            {
                                var r = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", inst, true);
                                var w = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", inst, true);
                                _ = r.NextValue();
                                _ = w.NextValue();
                                _perDriveIoCounters[key] = (r, w);
                            }
                            catch { }
                        }
                    }
                }
            }
        }
        catch { }
    }

    private (float? ReadMb, float? WriteMb) ReadPerDriveThroughputMb(string driveRoot)
    {
        try
        {
            string key = driveRoot.TrimEnd('\\').ToUpperInvariant();
            if (_perDriveIoCounters.TryGetValue(key, out var pair))
            {
                float r = (float)Math.Round(pair.Read.NextValue() / (1024.0 * 1024.0), 1);
                float w = (float)Math.Round(pair.Write.NextValue() / (1024.0 * 1024.0), 1);
                return (r, w);
            }
        }
        catch { }

        return (null, null);
    }

    private static string ReadAsciiZ(byte[] buf, int offset, uint validBytes)
    {
        if (offset <= 0 || offset >= validBytes || offset >= buf.Length)
            return string.Empty;

        int end = offset;
        int limit = (int)Math.Min(validBytes, (uint)buf.Length);
        while (end < limit && buf[end] != 0) end++;
        if (end <= offset) return string.Empty;
        return System.Text.Encoding.ASCII.GetString(buf, offset, end - offset).Trim();
    }

    private static string QueryDeviceModelFromHandle(IntPtr hDevice)
    {
        try
        {
            var query = new byte[12]; // PropertyId=0, QueryType=0
            var outBuf = new byte[1024];
            if (DeviceIoControl(hDevice, IOCTL_STORAGE_QUERY_PROPERTY, query, (uint)query.Length, outBuf, (uint)outBuf.Length, out uint bytesReturned, IntPtr.Zero) &&
                bytesReturned >= 40)
            {
                int vendorOff = BitConverter.ToInt32(outBuf, 12);
                int productOff = BitConverter.ToInt32(outBuf, 16);
                string vendor = ReadAsciiZ(outBuf, vendorOff, bytesReturned);
                string product = ReadAsciiZ(outBuf, productOff, bytesReturned);

                if (!string.IsNullOrWhiteSpace(vendor) && !string.IsNullOrWhiteSpace(product))
                {
                    string combined = product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase)
                        ? product
                        : $"{vendor} {product}";
                    return SanitizeHardwareName(combined);
                }

                return SanitizeHardwareName(!string.IsNullOrWhiteSpace(product) ? product : vendor);
            }
        }
        catch { }

        return string.Empty;
    }

    private static (int DeviceNumber, string ModelName) GetDrivePhysicalInfo(string driveRoot)
    {
        int devNum = -1;
        string model = string.Empty;

        if (string.IsNullOrWhiteSpace(driveRoot))
            return (devNum, model);

        char letter = char.ToUpperInvariant(driveRoot[0]);
        string volPath = $"\\\\.\\{letter}:";

        IntPtr hVol = CreateFileW(volPath, 0, FILE_SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (hVol != INVALID_HANDLE_VALUE && hVol != IntPtr.Zero)
        {
            try
            {
                var devBuf = new byte[12];
                if (DeviceIoControl(hVol, IOCTL_STORAGE_GET_DEVICE_NUMBER, null, 0, devBuf, (uint)devBuf.Length, out uint devRet, IntPtr.Zero) &&
                    devRet >= 8)
                {
                    devNum = BitConverter.ToInt32(devBuf, 4);
                }

                model = QueryDeviceModelFromHandle(hVol);
            }
            finally
            {
                CloseHandle(hVol);
            }
        }

        if (string.IsNullOrWhiteSpace(model) && devNum >= 0)
        {
            string physPath = $"\\\\.\\PhysicalDrive{devNum}";
            IntPtr hPhys = CreateFileW(physPath, 0, FILE_SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (hPhys != INVALID_HANDLE_VALUE && hPhys != IntPtr.Zero)
            {
                try
                {
                    model = QueryDeviceModelFromHandle(hPhys);
                }
                finally
                {
                    CloseHandle(hPhys);
                }
            }
        }

        return (devNum, model);
    }

    private static string NormalizeHardwareToken(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        Span<char> buf = stackalloc char[s.Length];
        int n = 0;
        foreach (char c in s)
        {
            if (char.IsLetterOrDigit(c))
                buf[n++] = char.ToUpperInvariant(c);
        }
        return new string(buf[..n]);
    }

    private static StorageReading? MatchStorageReading(
        (string Root, float TotalGb, float FreeGb, float UsagePct, int DeviceNumber, string ModelName)? drv,
        List<StorageReading> lhmStorages,
        HashSet<StorageReading> used)
    {
        if (lhmStorages.Count == 0)
            return null;

        if (drv.HasValue && !string.IsNullOrWhiteSpace(drv.Value.ModelName))
        {
            string normDrv = NormalizeHardwareToken(drv.Value.ModelName);
            StorageReading? best = null;
            int bestScore = 0;

            var drvWords = drv.Value.ModelName
                .Split(new[] { ' ', '-', '_', '/', '(', ')' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(w => w.Length >= 3)
                .ToArray();

            foreach (var st in lhmStorages)
            {
                if (used.Contains(st) || string.IsNullOrWhiteSpace(st.Name))
                    continue;

                string normSt = NormalizeHardwareToken(st.Name);
                int score = 0;
                if (normSt == normDrv)
                    score = 1000;
                else if (normSt.Contains(normDrv, StringComparison.Ordinal) || normDrv.Contains(normSt, StringComparison.Ordinal))
                    score = 500;
                else
                {
                    foreach (var w in drvWords)
                    {
                        if (st.Name.Contains(w, StringComparison.OrdinalIgnoreCase))
                            score += w.Length * 10;
                    }
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = st;
                }
            }

            if (best != null && bestScore > 0)
            {
                used.Add(best);
                return best;
            }
        }

        foreach (var st in lhmStorages)
        {
            if (used.Add(st))
                return st;
        }

        return null;
    }

    private static List<(string Root, float TotalGb, float FreeGb, float UsagePct, int DeviceNumber, string ModelName)> GetRealDrives()
    {
        lock (DriveCacheLock)
        {
            if (_cachedDrives.Count > 0 && (DateTime.UtcNow - _lastDriveScanUtc).TotalSeconds < 10)
            {
                return _cachedDrives;
            }
        }

        var all = new List<(string Root, float TotalGb, float FreeGb, float UsagePct, int DeviceNumber, string ModelName)>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady || d.DriveType != DriveType.Fixed || d.TotalSize <= 0) continue;
                string root = d.RootDirectory.FullName.ToUpperInvariant();
                float total = (float)Math.Round(d.TotalSize / (1024.0 * 1024 * 1024));
                float free = (float)Math.Round(d.AvailableFreeSpace / (1024.0 * 1024 * 1024));
                float usage = (float)Math.Round(((d.TotalSize - d.AvailableFreeSpace) / (double)d.TotalSize) * 100);
                var (devNum, model) = GetDrivePhysicalInfo(root);
                all.Add((root, total, free, usage, devNum, model));
            }
        }
        catch { }

        if (all.Count <= 1)
        {
            lock (DriveCacheLock)
            {
                _cachedDrives = all;
                _lastDriveScanUtc = DateTime.UtcNow;
            }
            return all;
        }

        var ordered = all
            .OrderByDescending(x => x.Root.StartsWith("C", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(x => x.Root.StartsWith("D", StringComparison.OrdinalIgnoreCase))
            .ThenBy(x => x.Root, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var first = ordered[0];
        var result = new List<(string Root, float TotalGb, float FreeGb, float UsagePct, int DeviceNumber, string ModelName)> { first };
        var seenDevices = new HashSet<int>();
        if (first.DeviceNumber >= 0) seenDevices.Add(first.DeviceNumber);

        foreach (var cand in ordered.Skip(1))
        {
            if (result.Count >= 6) break;
            if (cand.DeviceNumber < 0 || seenDevices.Add(cand.DeviceNumber))
            {
                result.Add(cand);
            }
        }

        if (result.Count < 2 && ordered.Count > 1)
        {
            result.Add(ordered[1]);
        }

        lock (DriveCacheLock)
        {
            _cachedDrives = result;
            _lastDriveScanUtc = DateTime.UtcNow;
        }
        return result;
    }

    private float GetWindowsMaxCoreLoad()
    {
        if (_cpuCoreCounters.Count == 0) return -1f;
        float maxVal = -1f;
        foreach (var ctr in _cpuCoreCounters)
        {
            try
            {
                float v = ctr.NextValue();
                if (v > maxVal) maxVal = v;
            }
            catch { }
        }
        return maxVal >= 0f ? Math.Clamp((float)Math.Round(maxVal), 0f, 100f) : -1f;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Dispose();
        try { _cpuPerfCounter?.Dispose(); } catch { }
        try { _cpuUtilityCounter?.Dispose(); } catch { }
        foreach (var coreCtr in _cpuCoreCounters)
        {
            try { coreCtr.Dispose(); } catch { }
        }
        _cpuCoreCounters.Clear();
        try { _diskReadCounter?.Dispose(); } catch { }
        try { _diskWriteCounter?.Dispose(); } catch { }
        foreach (var pair in _perDriveIoCounters.Values)
        {
            try { pair.Read.Dispose(); } catch { }
            try { pair.Write.Dispose(); } catch { }
        }
        _perDriveIoCounters.Clear();
        try
        {
            lock (_lhmLock)
            {
                _computer.Close();
            }
        }
        catch { }
    }
}
