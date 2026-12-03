using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace CorePulse.Core.Services;

/// <summary>
/// Kurulum veya sürüm yükseltmesi sonrasında masaüstündeki (alt klasörler dahil), Başlat Menüsü'ndeki
/// ve görev çubuğuna sabitlenmiş mevcut CorePulse kısayollarını bulunduğu yerde güncelleyip simgesini
/// doğrudan CorePulse.exe'ye bağlar; masaüstünde hiç kısayol yoksa yeni masaüstü kısayolu oluşturur.
/// </summary>
public static class ShortcutSyncService
{
    private const string DefaultShortcutFileName = "CorePulse.lnk";
    private const string ShortcutDescription = "CorePulse - Windows Donanım İzleme Merkezi";
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const int MaxSearchDepth = 4;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    public readonly record struct ShortcutSyncResult(int UpdatedCount, bool CreatedNewOnDesktop, string? CreatedPath);

    /// <summary>
    /// Masaüstü (alt klasörler dahil), Ortak Masaüstü, Başlat Menüsü ve Görev Çubuğu sabitlerindeki
    /// CorePulse kısayollarını günceller; masaüstünde hiç kısayol yoksa masaüstüne yenisini oluşturur.
    /// </summary>
    public static ShortcutSyncResult SyncAfterInstall(string? exePath = null)
    {
        string targetExe = string.IsNullOrWhiteSpace(exePath)
            ? (Environment.ProcessPath ?? string.Empty)
            : exePath;

        if (string.IsNullOrWhiteSpace(targetExe) || !File.Exists(targetExe))
            return default;

        string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        var desktopRoots = new List<string>();
        if (!string.IsNullOrWhiteSpace(userDesktop) && Directory.Exists(userDesktop))
            desktopRoots.Add(userDesktop);
        if (!string.IsNullOrWhiteSpace(commonDesktop) &&
            Directory.Exists(commonDesktop) &&
            !commonDesktop.Equals(userDesktop, StringComparison.OrdinalIgnoreCase))
            desktopRoots.Add(commonDesktop);

        var secondaryRoots = new List<string>();
        AddIfExists(secondaryRoots, Environment.GetFolderPath(Environment.SpecialFolder.Programs));
        AddIfExists(secondaryRoots, Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            AddIfExists(secondaryRoots, Path.Combine(appData, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar"));
        }

        return SyncInDirectories(targetExe, desktopRoots, userDesktop, secondaryRoots);
    }

    /// <summary>
    /// Belirli dizinler üzerinde kısayol bulma/güncelleme/oluşturma işlemini gerçekleştirir (test edilebilir çekirdek).
    /// </summary>
    public static ShortcutSyncResult SyncInDirectories(
        string targetExe,
        IEnumerable<string> desktopSearchRoots,
        string primaryDesktopDir,
        IEnumerable<string>? secondarySearchRoots = null)
    {
        if (string.IsNullOrWhiteSpace(targetExe) || !File.Exists(targetExe))
            return default;

        string workDir = Path.GetDirectoryName(targetExe) ?? AppContext.BaseDirectory;
        int updated = 0;
        bool foundOnDesktop = false;

        foreach (string root in desktopSearchRoots)
        {
            foreach (string lnkPath in EnumerateShortcutFiles(root, MaxSearchDepth))
            {
                if (IsCorePulseShortcut(lnkPath))
                {
                    if (WriteShortcut(lnkPath, targetExe, workDir))
                    {
                        updated++;
                        foundOnDesktop = true;
                    }
                }
            }
        }

        bool createdNew = false;
        string? createdPath = null;
        if (!foundOnDesktop && !string.IsNullOrWhiteSpace(primaryDesktopDir) && Directory.Exists(primaryDesktopDir))
        {
            string newLnk = Path.Combine(primaryDesktopDir, DefaultShortcutFileName);
            if (WriteShortcut(newLnk, targetExe, workDir))
            {
                createdNew = true;
                createdPath = newLnk;
            }
        }

        if (secondarySearchRoots != null)
        {
            foreach (string root in secondarySearchRoots)
            {
                foreach (string lnkPath in EnumerateShortcutFiles(root, 3))
                {
                    if (IsCorePulseShortcut(lnkPath))
                    {
                        if (WriteShortcut(lnkPath, targetExe, workDir))
                        {
                            updated++;
                        }
                    }
                }
            }
        }

        if (updated > 0 || createdNew)
        {
            try
            {
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }

        return new ShortcutSyncResult(updated, createdNew, createdPath);
    }

    public static string ReadShortcutTarget(string lnkPath)
    {
        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);
            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            return sb.ToString();
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (link != null)
            {
                try { Marshal.FinalReleaseComObject(link); } catch { }
            }
        }
    }

    private static bool IsCorePulseShortcut(string lnkPath)
    {
        string fileName = Path.GetFileName(lnkPath);
        if (fileName.Equals(DefaultShortcutFileName, StringComparison.OrdinalIgnoreCase))
            return true;

        string target = ReadShortcutTarget(lnkPath);
        if (!string.IsNullOrWhiteSpace(target))
        {
            string targetExeName = Path.GetFileName(target);
            if (targetExeName.Equals("CorePulse.exe", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool WriteShortcut(string lnkPath, string targetExe, string workingDir)
    {
        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new ShellLink();
            link.SetPath(targetExe);
            link.SetWorkingDirectory(workingDir);
            link.SetDescription(ShortcutDescription);
            link.SetIconLocation(targetExe, 0);
            ((IPersistFile)link).Save(lnkPath, true);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (link != null)
            {
                try { Marshal.FinalReleaseComObject(link); } catch { }
            }
        }
    }

    private static IEnumerable<string> EnumerateShortcutFiles(string rootDir, int maxDepth)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            yield break;

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootDir, 0));

        while (queue.Count > 0)
        {
            var (currentDir, depth) = queue.Dequeue();

            string[] files;
            try
            {
                files = Directory.GetFiles(currentDir, "*.lnk");
            }
            catch
            {
                continue;
            }

            foreach (string file in files)
            {
                yield return file;
            }

            if (depth >= maxDepth)
                continue;

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(currentDir);
            }
            catch
            {
                continue;
            }

            foreach (string subDir in subDirs)
            {
                try
                {
                    var attrs = File.GetAttributes(subDir);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                        continue;
                    queue.Enqueue((subDir, depth + 1));
                }
                catch { }
            }
        }
    }

    private static void AddIfExists(List<string> list, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) &&
            Directory.Exists(path) &&
            !list.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(path);
        }
    }
}
