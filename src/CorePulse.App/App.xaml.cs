using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CorePulse.Core.Services;
using Microsoft.Win32;

namespace CorePulse.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\CorePulse_SingleInstance_Mutex_78A5F231";
    private const string ActivateEventName = @"Local\CorePulse_Activate_Event_78A5F231";
    private const string RegistryKeyPath = @"Software\LuckyStrike\CorePulse";
    private const string StartInTrayOnceValueName = "StartInTrayOnce";
    private const string ReopenVisibleAfterUpdateValueName = "ReopenVisibleAfterUpdate";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private ManualResetEventSlim? _shutdownSignal;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        DispatcherUnhandledException += (_, args) =>
        {
            RollingFileLogger.Error("UI DispatcherUnhandledException", args.Exception);
            MessageBox.Show($"CorePulse Çalışma Hatası: {args.Exception.Message}\n\nLog: {RollingFileLogger.Instance.LogFilePath}", "CorePulse Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                RollingFileLogger.Error("AppDomain UnhandledException", ex);
                MessageBox.Show($"Kritik Hata: {ex.Message}\n\nLog: {RollingFileLogger.Instance.LogFilePath}", "CorePulse Kritik Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            RollingFileLogger.Error("TaskScheduler UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        bool startInTray = e.Args.Any(a =>
            a.Equals("--tray", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-tray", StringComparison.OrdinalIgnoreCase));

        bool isPostInstallLaunch = ConsumeInstallerTrayFlag();
        bool reopenVisibleAfterUpdate = ConsumeReopenVisibleAfterUpdateFlag();
        if (reopenVisibleAfterUpdate)
        {
            startInTray = false;
        }
        else if (isPostInstallLaunch)
        {
            startInTray = true;
        }

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            if (!startInTray)
            {
                SignalExistingInstanceToShow();
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        if (isPostInstallLaunch)
        {
            try { ShortcutSyncService.SyncAfterInstall(); } catch { }
        }

        StartSingleInstanceListener();

        SessionEnding += (_, _) =>
        {
            _mainWindow?.ForceExitFromSystem();
        };

        _mainWindow = new MainWindow();
        MainWindow = _mainWindow;

        if (startInTray)
        {
            _mainWindow.InitializeInTrayOnly();
        }
        else
        {
            _mainWindow.Show();
        }
    }

    private void StartSingleInstanceListener()
    {
        _shutdownSignal = new ManualResetEventSlim(false);
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);

        var listenerThread = new Thread(() =>
        {
            WaitHandle[] handles = { _activateEvent, _shutdownSignal.WaitHandle };
            while (true)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 1)
                {
                    break;
                }

                if (signaled == 0)
                {
                    _mainWindow?.ShowAndRestoreWindow();
                }
            }
        })
        {
            IsBackground = true,
            Name = "CorePulse.SingleInstanceListener"
        };
        listenerThread.Start();
    }

    private static void SignalExistingInstanceToShow()
    {
        try
        {
            using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
            existingEvent.Set();
        }
        catch { }
    }

    private static bool ConsumeInstallerTrayFlag() => ConsumeDwordFlag(StartInTrayOnceValueName);

    private static bool ConsumeReopenVisibleAfterUpdateFlag() => ConsumeDwordFlag(ReopenVisibleAfterUpdateValueName);

    private static bool ConsumeDwordFlag(string valueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, writable: true);
            if (key == null) return false;

            var value = key.GetValue(valueName);
            if (value != null)
            {
                try { key.DeleteValue(valueName, throwOnMissingValue: false); } catch { }
                return value.ToString() == "1";
            }
        }
        catch { }
        return false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            RollingFileLogger.Instance.FlushSuppressed();
            _shutdownSignal?.Set();
            _activateEvent?.Dispose();
            _shutdownSignal?.Dispose();
            if (_singleInstanceMutex != null)
            {
                try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }
        }
        catch { }

        base.OnExit(e);
    }
}
