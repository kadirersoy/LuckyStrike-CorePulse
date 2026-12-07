using System.Runtime.InteropServices;
using System.Security.Principal;

namespace CorePulse.Core.Services;

public readonly record struct MemoryListSnapshot(
    long TotalPhysicalBytes,
    long AvailableBytes,
    long FreeAndZeroBytes,
    long StandbyBytes,
    long ModifiedBytes,
    double FreePercentOfTotal,
    bool IsExactKernelQuery);

public static class MemoryOptimizer
{
    private const int SystemMemoryListInformation = 0x0050;
    private const int MemoryPurgeStandbyList = 4;
    private const int STATUS_PRIVILEGE_NOT_HELD = unchecked((int)0xC0000061);

    private const uint SE_PRIVILEGE_ENABLED = 0x00000002;
    private const string SE_PROFILE_SINGLE_PROCESS_NAME = "SeProfileSingleProcessPrivilege";

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int SystemInformationClass, ref int SystemInformation, int SystemInformationLength);

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int SystemInformationClass, ref SYSTEM_MEMORY_LIST_INFORMATION SystemInformation, int SystemInformationLength, out int ReturnLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out long lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState, uint BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, int cb);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct TOKEN_PRIVILEGES
    {
        public int PrivilegeCount;
        public long Luid;
        public int Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_MEMORY_LIST_INFORMATION
    {
        public UIntPtr ZeroPageCount;
        public UIntPtr FreePageCount;
        public UIntPtr ModifiedPageCount;
        public UIntPtr ModifiedNoWritePageCount;
        public UIntPtr BadPageCount;
        public UIntPtr PageCountByPriority0;
        public UIntPtr PageCountByPriority1;
        public UIntPtr PageCountByPriority2;
        public UIntPtr PageCountByPriority3;
        public UIntPtr PageCountByPriority4;
        public UIntPtr PageCountByPriority5;
        public UIntPtr PageCountByPriority6;
        public UIntPtr PageCountByPriority7;
        public UIntPtr RepurposedPagesByPriority0;
        public UIntPtr RepurposedPagesByPriority1;
        public UIntPtr RepurposedPagesByPriority2;
        public UIntPtr RepurposedPagesByPriority3;
        public UIntPtr RepurposedPagesByPriority4;
        public UIntPtr RepurposedPagesByPriority5;
        public UIntPtr RepurposedPagesByPriority6;
        public UIntPtr RepurposedPagesByPriority7;
        public UIntPtr ModifiedPageCountPageFile;

        public ulong TotalStandbyPages =>
            PageCountByPriority0.ToUInt64() + PageCountByPriority1.ToUInt64() +
            PageCountByPriority2.ToUInt64() + PageCountByPriority3.ToUInt64() +
            PageCountByPriority4.ToUInt64() + PageCountByPriority5.ToUInt64() +
            PageCountByPriority6.ToUInt64() + PageCountByPriority7.ToUInt64();
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PERFORMANCE_INFORMATION
    {
        public int cb;
        public IntPtr CommitTotal;
        public IntPtr CommitLimit;
        public IntPtr CommitPeak;
        public IntPtr PhysicalTotal;
        public IntPtr PhysicalAvailable;
        public IntPtr SystemCache;
        public IntPtr KernelTotal;
        public IntPtr KernelPaged;
        public IntPtr KernelNonpaged;
        public IntPtr PageSize;
        public int HandleCount;
        public int ProcessCount;
        public int ThreadCount;
    }

    /// <summary>
    /// Uygulamanın Administrator (Yönetici) olarak çalışıp çalışmadığını kontrol eder.
    /// </summary>
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Windows çekirdek bellek listelerinden (SystemMemoryListInformation) anlık gerçek Boş (Free+Zero)
    /// ve Standby (Önbelleğe Alınmış) RAM miktarlarını okur.
    /// </summary>
    public static MemoryListSnapshot GetMemoryListSnapshot()
    {
        try
        {
            var perf = new PERFORMANCE_INFORMATION();
            perf.cb = Marshal.SizeOf(perf);
            if (!GetPerformanceInfo(out perf, perf.cb))
            {
                return default;
            }

            long pageSize = perf.PageSize.ToInt64();
            long totalBytes = perf.PhysicalTotal.ToInt64() * pageSize;
            long availableBytes = perf.PhysicalAvailable.ToInt64() * pageSize;
            long systemCacheBytes = perf.SystemCache.ToInt64() * pageSize;

            var memList = new SYSTEM_MEMORY_LIST_INFORMATION();
            int size = Marshal.SizeOf<SYSTEM_MEMORY_LIST_INFORMATION>();
            int status = NtQuerySystemInformation(SystemMemoryListInformation, ref memList, size, out _);

            if (status == STATUS_PRIVILEGE_NOT_HELD && IsAdministrator())
            {
                EnablePrivilege(SE_PROFILE_SINGLE_PROCESS_NAME);
                status = NtQuerySystemInformation(SystemMemoryListInformation, ref memList, size, out _);
            }

            long freeBytes;
            long standbyBytes;
            long modifiedBytes;
            bool isExact = false;

            if (status == 0)
            {
                freeBytes = (long)(memList.ZeroPageCount.ToUInt64() + memList.FreePageCount.ToUInt64()) * pageSize;
                standbyBytes = (long)memList.TotalStandbyPages * pageSize;
                modifiedBytes = (long)memList.ModifiedPageCount.ToUInt64() * pageSize;
                isExact = true;
            }
            else
            {
                standbyBytes = systemCacheBytes;
                freeBytes = Math.Max(0, availableBytes - systemCacheBytes);
                modifiedBytes = 0;
            }

            double freePercent = totalBytes > 0 ? Math.Clamp(freeBytes * 100.0 / totalBytes, 0.0, 100.0) : 100.0;
            return new MemoryListSnapshot(totalBytes, availableBytes, freeBytes, standbyBytes, modifiedBytes, freePercent, isExact);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Yalnızca Windows Standby (Önbelleğe Alınmış) RAM listesini temizler; aktif uygulamalara ve pagefile'a dokunmaz.
    /// </summary>
    public static (bool Success, string Message, long FreedBytes) PurgeStandbyMemory(bool isEnglish = false)
    {
        if (!IsAdministrator())
        {
            return (false,
                isEnglish
                    ? "CorePulse must run as Administrator to purge standby memory."
                    : "Standby belleği temizlemek için CorePulse Yönetici olarak çalıştırılmalıdır.",
                0);
        }

        var before = GetMemoryListSnapshot();
        long standbyBefore = before.IsExactKernelQuery ? before.StandbyBytes : GetSystemCacheBytes();

        try
        {
            // 1. Windows NT yetkisini (SeProfileSingleProcessPrivilege) etkinleştir
            EnablePrivilege(SE_PROFILE_SINGLE_PROCESS_NAME);

            // 2. Yalnızca Standby Listesini (Önbelleğe Alınmış RAM) temizle; aktif çalışma kümelerine ve pagefile'a dokunma
            int cmdPurge = MemoryPurgeStandbyList;
            int status = NtSetSystemInformation(SystemMemoryListInformation, ref cmdPurge, sizeof(int));

            var after = GetMemoryListSnapshot();
            long standbyAfter = after.IsExactKernelQuery ? after.StandbyBytes : GetSystemCacheBytes();
            long freed = Math.Max(0, standbyBefore - standbyAfter);

            if (status == 0)
            {
                double freedMb = freed / (1024.0 * 1024.0);
                string text = freedMb >= 1024
                    ? (isEnglish
                        ? $"Standby memory purged ({(freedMb / 1024.0):F1} GB cache freed) ✓"
                        : $"Standby bellek temizlendi ({(freedMb / 1024.0):F1} GB önbellek boşaltıldı) ✓")
                    : (isEnglish
                        ? $"Standby memory purged ({freedMb:F0} MB cache freed) ✓"
                        : $"Standby bellek temizlendi ({freedMb:F0} MB önbellek boşaltıldı) ✓");
                return (true, text, freed);
            }
            else
            {
                return (false,
                    isEnglish
                        ? $"Failed to purge standby list (NTSTATUS: 0x{status:X8})"
                        : $"Standby listesi temizlenemedi (NTSTATUS: 0x{status:X8})",
                    0);
            }
        }
        catch (Exception ex)
        {
            return (false,
                isEnglish
                    ? $"Memory optimization error: {ex.Message}"
                    : $"Bellek optimizasyonu hatası: {ex.Message}",
                0);
        }
    }

    public static long GetSystemCacheBytes()
    {
        try
        {
            var perf = new PERFORMANCE_INFORMATION();
            perf.cb = Marshal.SizeOf(perf);
            if (GetPerformanceInfo(out perf, perf.cb))
            {
                return perf.SystemCache.ToInt64() * perf.PageSize.ToInt64();
            }
        }
        catch { }
        return 0;
    }

    private static void EnablePrivilege(string privilegeName)
    {
        IntPtr tokenHandle = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008, out tokenHandle))
                return;

            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Attributes = (int)SE_PRIVILEGE_ENABLED
            };

            if (!LookupPrivilegeValue(null, privilegeName, out tp.Luid))
                return;

            AdjustTokenPrivileges(tokenHandle, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            if (tokenHandle != IntPtr.Zero)
            {
                CloseHandle(tokenHandle);
            }
        }
    }
}
