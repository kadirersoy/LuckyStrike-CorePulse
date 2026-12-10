using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace CorePulse.App.Windows;

/// <summary>
/// Çerçevesiz koyu WPF pencereleri için ortak Win32 WM_GETMINMAXINFO (dikey/çoklu monitör + minimum boyut)
/// ve saydam / tıklama geçirgen (WS_EX_LAYERED / WS_EX_TRANSPARENT) yardımcıları.
/// </summary>
public static class WindowChromeHelper
{
    private const int WM_GETMINMAXINFO = 0x0024;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static (double ScaleX, double ScaleY) GetEffectiveDpiScale(IntPtr hwnd, Window? win)
    {
        if (hwnd != IntPtr.Zero)
        {
            try
            {
                uint winDpi = GetDpiForWindow(hwnd);
                if (winDpi >= 96)
                {
                    double s = winDpi / 96.0;
                    return (s, s);
                }
            }
            catch { }
        }

        if (win != null)
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(win);
                double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                return (sx, sy);
            }
            catch { }
        }

        return (1.0, 1.0);
    }

    private static IntPtr GetExStyle(IntPtr hwnd) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE) : new IntPtr(GetWindowLong32(hwnd, GWL_EXSTYLE));

    private static void SetExStyle(IntPtr hwnd, IntPtr value)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_EXSTYLE, value);
        else SetWindowLong32(hwnd, GWL_EXSTYLE, value.ToInt32());
    }

    public static void ApplyDarkFramelessChrome(Window win, double resizeBorder = 6)
    {
        win.WindowStyle = WindowStyle.None;
        win.AllowsTransparency = false;
        WindowChrome.SetWindowChrome(win, new WindowChrome
        {
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(resizeBorder),
            UseAeroCaptionButtons = false
        });
    }

    public static void ClampToCurrentMonitorWorkArea(Window win, double requestedMinW, double requestedMinH, double floorW, double floorH)
    {
        double targetMinW = Math.Max(floorW, requestedMinW);
        double targetMinH = Math.Max(floorH, requestedMinH);

        var helper = new WindowInteropHelper(win);
        if (helper.Handle != IntPtr.Zero)
        {
            IntPtr monitor = MonitorFromWindow(helper.Handle, MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(monitor, ref info))
                {
                    var (sx, sy) = GetEffectiveDpiScale(helper.Handle, win);
                    double workDipW = Math.Max(floorW, (info.rcWork.Right - info.rcWork.Left) / sx);
                    double workDipH = Math.Max(floorH, (info.rcWork.Bottom - info.rcWork.Top) / sy);
                    targetMinW = Math.Min(targetMinW, workDipW);
                    targetMinH = Math.Min(targetMinH, workDipH);
                }
            }
        }

        win.MinWidth = targetMinW;
        win.MinHeight = targetMinH;
        if (win.WindowState == WindowState.Normal)
        {
            if (win.Width < targetMinW) win.Width = targetMinW;
            if (win.Height < targetMinH) win.Height = targetMinH;
        }
    }

    public static void HandleWmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam, Window? targetWindow)
    {
        if (hwnd == IntPtr.Zero || lParam == IntPtr.Zero) return;
        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return;

        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo)) return;

        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        RECT rcWork = monitorInfo.rcWork;
        RECT rcMonitor = monitorInfo.rcMonitor;
        int workW = Math.Abs(rcWork.Right - rcWork.Left);
        int workH = Math.Abs(rcWork.Bottom - rcWork.Top);

        mmi.ptMaxPosition.X = Math.Abs(rcWork.Left - rcMonitor.Left);
        mmi.ptMaxPosition.Y = Math.Abs(rcWork.Top - rcMonitor.Top);
        mmi.ptMaxSize.X = workW;
        mmi.ptMaxSize.Y = workH;

        if (targetWindow != null)
        {
            var (scaleX, scaleY) = GetEffectiveDpiScale(hwnd, targetWindow);

            if (targetWindow.MinWidth > 0 && !double.IsInfinity(targetWindow.MinWidth))
                mmi.ptMinTrackSize.X = Math.Min(workW, (int)Math.Ceiling(targetWindow.MinWidth * scaleX));
            if (targetWindow.MinHeight > 0 && !double.IsInfinity(targetWindow.MinHeight))
                mmi.ptMinTrackSize.Y = Math.Min(workH, (int)Math.Ceiling(targetWindow.MinHeight * scaleY));
        }

        Marshal.StructureToPtr(mmi, lParam, true);
    }

    public static HwndSourceHook? AttachMinMaxHook(Window win)
    {
        var hwnd = new WindowInteropHelper(win).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        if (source == null) return null;

        HwndSourceHook hook = (IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (msg == WM_GETMINMAXINFO)
            {
                HandleWmGetMinMaxInfo(h, lp, win);
                handled = true;
            }
            return IntPtr.Zero;
        };
        source.AddHook(hook);
        return hook;
    }

    public static void SetOverlayAppearance(Window win, double opacityFactor, bool clickThrough)
    {
        var hwnd = new WindowInteropHelper(win).Handle;
        if (hwnd == IntPtr.Zero) return;

        long exStyle = GetExStyle(hwnd).ToInt64();
        bool needsLayered = clickThrough || opacityFactor < 0.99;

        if (needsLayered) exStyle |= WS_EX_LAYERED;
        else exStyle &= ~WS_EX_LAYERED;

        if (clickThrough) exStyle |= WS_EX_TRANSPARENT;
        else exStyle &= ~WS_EX_TRANSPARENT;

        SetExStyle(hwnd, new IntPtr(exStyle));
        if (needsLayered)
        {
            byte alpha = (byte)Math.Clamp(Math.Round(opacityFactor * 255.0), 90, 255);
            SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA);
        }
    }

    public static void RestoreWindowPlacementSafely(
        Window win,
        double? left,
        double? top,
        double? width,
        double? height,
        bool isMaximized)
    {
        if (!width.HasValue || !height.HasValue || double.IsNaN(width.Value) || double.IsNaN(height.Value))
            return;

        double targetW = Math.Max(win.MinWidth > 0 ? win.MinWidth : 200, width.Value);
        double targetH = Math.Max(win.MinHeight > 0 ? win.MinHeight : 140, height.Value);

        double vLeft = SystemParameters.VirtualScreenLeft;
        double vTop = SystemParameters.VirtualScreenTop;
        double vWidth = Math.Max(320, SystemParameters.VirtualScreenWidth);
        double vHeight = Math.Max(240, SystemParameters.VirtualScreenHeight);

        targetW = Math.Min(targetW, vWidth);
        targetH = Math.Min(targetH, vHeight);

        win.Width = targetW;
        win.Height = targetH;

        if (left.HasValue && top.HasValue && !double.IsNaN(left.Value) && !double.IsNaN(top.Value))
        {
            double maxLeft = vLeft + vWidth - Math.Min(targetW, 120);
            double maxTop = vTop + vHeight - Math.Min(targetH, 80);
            win.Left = Math.Clamp(left.Value, vLeft, Math.Max(vLeft, maxLeft));
            win.Top = Math.Clamp(top.Value, vTop, Math.Max(vTop, maxTop));
            win.WindowStartupLocation = WindowStartupLocation.Manual;
        }

        if (isMaximized)
        {
            win.WindowState = WindowState.Maximized;
        }
    }

    public static void ApplyHudCornerPosition(Window win, string? position)
    {
        var work = SystemParameters.WorkArea;
        const double pad = 20;
        double w = double.IsNaN(win.Width) || win.Width <= 0 ? 360 : win.Width;
        double h = double.IsNaN(win.Height) || win.Height <= 0 ? 250 : win.Height;

        win.WindowStartupLocation = WindowStartupLocation.Manual;
        switch ((position ?? "top-right").ToLowerInvariant())
        {
            case "top-left":
                win.Left = work.Left + pad;
                win.Top = work.Top + pad;
                break;
            case "bottom-left":
                win.Left = work.Left + pad;
                win.Top = Math.Max(work.Top + pad, work.Bottom - h - pad);
                break;
            case "bottom-right":
                win.Left = Math.Max(work.Left + pad, work.Right - w - pad);
                win.Top = Math.Max(work.Top + pad, work.Bottom - h - pad);
                break;
            case "center":
                win.Left = work.Left + Math.Max(0, (work.Width - w) / 2);
                win.Top = work.Top + Math.Max(0, (work.Height - h) / 2);
                break;
            default: // top-right
                win.Left = Math.Max(work.Left + pad, work.Right - w - pad);
                win.Top = work.Top + pad;
                break;
        }
    }
}
