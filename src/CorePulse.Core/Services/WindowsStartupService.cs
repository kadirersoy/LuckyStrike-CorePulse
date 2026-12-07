using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace CorePulse.Core.Services;

/// <summary>
/// Windows Görev Zamanlayıcı COM API'si (Schedule.Service) üzerinden CorePulse'ın
/// Windows başlangıcında UAC sormadan doğrudan sistem tepsisinde (--tray) açılmasını yönetir.
/// </summary>
public static class WindowsStartupService
{
    public const string TaskName = "CorePulse_AutoStart";

    private const int TASK_CREATE_OR_UPDATE = 6;
    private const int TASK_LOGON_INTERACTIVE_TOKEN = 3;
    private const int TASK_RUNLEVEL_HIGHEST = 1;
    private const int TASK_TRIGGER_LOGON = 9;
    private const int TASK_ACTION_EXEC = 0;
    private const int TASK_INSTANCES_IGNORE_NEW = 2;

    public static bool IsRegistered()
    {
        object? serviceObj = null;
        object? rootFolderObj = null;
        object? taskObj = null;
        try
        {
            var schedulerType = Type.GetTypeFromProgID("Schedule.Service");
            if (schedulerType == null) return false;

            serviceObj = Activator.CreateInstance(schedulerType);
            if (serviceObj == null) return false;

            dynamic service = serviceObj;
            service.Connect();
            rootFolderObj = service.GetFolder("\\");
            dynamic rootFolder = rootFolderObj;
            taskObj = rootFolder.GetTask(TaskName);
            if (taskObj == null) return false;

            dynamic task = taskObj;
            return (bool)task.Enabled;
        }
        catch
        {
            return false;
        }
        finally
        {
            ReleaseCom(taskObj);
            ReleaseCom(rootFolderObj);
            ReleaseCom(serviceObj);
        }
    }

    public static (bool Success, string Message) SetEnabled(bool enabled, string? exePath = null, bool isEnglish = false)
    {
        if (!MemoryOptimizer.IsAdministrator())
        {
            return (false, isEnglish
                ? "Administrator privileges are required to change startup settings."
                : "Başlangıç ayarını değiştirmek için Yönetici yetkisi gereklidir.");
        }

        object? serviceObj = null;
        object? rootFolderObj = null;
        object? taskDefObj = null;
        object? triggerObj = null;
        object? actionObj = null;

        try
        {
            var schedulerType = Type.GetTypeFromProgID("Schedule.Service");
            if (schedulerType == null)
            {
                return (false, isEnglish
                    ? "Windows Task Scheduler service was not found."
                    : "Windows Görev Zamanlayıcı servisi bulunamadı.");
            }

            serviceObj = Activator.CreateInstance(schedulerType);
            if (serviceObj == null)
            {
                return (false, isEnglish
                    ? "Failed to initialize Windows Task Scheduler."
                    : "Windows Görev Zamanlayıcı başlatılamadı.");
            }

            dynamic service = serviceObj;
            service.Connect();
            rootFolderObj = service.GetFolder("\\");
            dynamic rootFolder = rootFolderObj;

            if (!enabled)
            {
                try
                {
                    rootFolder.DeleteTask(TaskName, 0);
                }
                catch (FileNotFoundException)
                {
                    // Görev zaten mevcut değil
                }
                catch (COMException ex) when ((uint)ex.HResult == 0x80070002)
                {
                    // ERROR_FILE_NOT_FOUND
                }
                return (true, isEnglish
                    ? "Start with Windows disabled"
                    : "Windows ile otomatik başlatma kapatıldı");
            }

            string targetExe = string.IsNullOrWhiteSpace(exePath)
                ? (Environment.ProcessPath ?? string.Empty)
                : exePath;

            if (string.IsNullOrWhiteSpace(targetExe) || !File.Exists(targetExe))
            {
                return (false, isEnglish
                    ? "Application executable was not found."
                    : "Uygulama yürütülebilir dosyası bulunamadı.");
            }

            string currentUser = WindowsIdentity.GetCurrent().Name;

            taskDefObj = service.NewTask(0);
            dynamic taskDef = taskDefObj;

            taskDef.RegistrationInfo.Author = "LuckyStrike";
            taskDef.RegistrationInfo.Description = "CorePulse - Windows açılışında sistem tepsisinde yönetici yetkisiyle başlatır.";

            taskDef.Principal.UserId = currentUser;
            taskDef.Principal.LogonType = TASK_LOGON_INTERACTIVE_TOKEN;
            taskDef.Principal.RunLevel = TASK_RUNLEVEL_HIGHEST;

            taskDef.Settings.Enabled = true;
            taskDef.Settings.DisallowStartIfOnBatteries = false;
            taskDef.Settings.StopIfGoingOnBatteries = false;
            taskDef.Settings.ExecutionTimeLimit = "PT0S";
            taskDef.Settings.MultipleInstances = TASK_INSTANCES_IGNORE_NEW;
            taskDef.Settings.AllowDemandStart = true;

            triggerObj = taskDef.Triggers.Create(TASK_TRIGGER_LOGON);
            dynamic trigger = triggerObj;
            trigger.UserId = currentUser;
            trigger.Enabled = true;
            trigger.Delay = "PT3S";

            actionObj = taskDef.Actions.Create(TASK_ACTION_EXEC);
            dynamic action = actionObj;
            action.Path = targetExe;
            action.Arguments = "--tray";
            action.WorkingDirectory = Path.GetDirectoryName(targetExe) ?? AppContext.BaseDirectory;

            rootFolder.RegisterTaskDefinition(
                TaskName,
                taskDef,
                TASK_CREATE_OR_UPDATE,
                null,
                null,
                TASK_LOGON_INTERACTIVE_TOKEN,
                null);

            return (true, isEnglish
                ? "Start with Windows enabled ✓"
                : "Windows ile otomatik başlatma açıldı ✓");
        }
        catch (Exception ex)
        {
            return (false, isEnglish
                ? $"Failed to configure startup task: {ex.Message}"
                : $"Başlangıç görevi ayarlanamadı: {ex.Message}");
        }
        finally
        {
            ReleaseCom(actionObj);
            ReleaseCom(triggerObj);
            ReleaseCom(taskDefObj);
            ReleaseCom(rootFolderObj);
            ReleaseCom(serviceObj);
        }
    }

    public static void SyncWithSetting(bool shouldBeEnabled, string? exePath = null)
    {
        if (!MemoryOptimizer.IsAdministrator()) return;

        if (shouldBeEnabled)
        {
            SetEnabled(true, exePath);
        }
        else if (IsRegistered())
        {
            SetEnabled(false, exePath);
        }
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj))
        {
            try { Marshal.FinalReleaseComObject(obj); } catch { }
        }
    }
}
