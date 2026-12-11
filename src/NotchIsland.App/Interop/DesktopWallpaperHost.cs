using System.Runtime.InteropServices;

namespace NotchIsland.App.Interop;

/// <summary>
/// Reparents a borderless WinUI video surface window behind desktop icons across
/// both Windows 11 24H2/25H2 (Build 26100+ raised Progman hierarchy) and earlier Windows 10/11 builds.
/// </summary>
public static class DesktopWallpaperHost
{
    public static bool AttachBehindIcons(IntPtr wallpaperHwnd, IntPtr monitorRefHwnd)
    {
        if (wallpaperHwnd == IntPtr.Zero)
        {
            return false;
        }

        var hProgman = Win32Native.FindWindowW("Progman", null);
        if (hProgman == IntPtr.Zero)
        {
            hProgman = Win32Native.GetShellWindow();
        }
        if (hProgman == IntPtr.Zero)
        {
            return false;
        }

        // Trigger Windows shell to construct/ensure the desktop wallpaper WorkerW hierarchy.
        Win32Native.SendMessageTimeoutW(
            hProgman,
            0x052C,
            new UIntPtr(0xD),
            new IntPtr(0x1),
            Win32Native.SMTO_NORMAL,
            500,
            out _);

        var monitor = Win32Native.MonitorFromWindow(
            monitorRefHwnd != IntPtr.Zero ? monitorRefHwnd : wallpaperHwnd,
            Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (!Win32Native.GetMonitorInfo(monitor, ref mi))
        {
            return false;
        }

        // Check Windows 11 24H2+ (Build 26100+) hierarchy where SHELLDLL_DefView & WorkerW live inside Progman.
        var hShellDefView = Win32Native.FindWindowExW(hProgman, IntPtr.Zero, "SHELLDLL_DefView", null);
        var hChildWorkerW = Win32Native.FindWindowExW(hProgman, IntPtr.Zero, "WorkerW", null);
        if (hShellDefView != IntPtr.Zero && hChildWorkerW != IntPtr.Zero)
        {
            PrepareWallpaperWindowStyles(wallpaperHwnd);
            Win32Native.SetParent(wallpaperHwnd, hProgman);
            PositionInParentMonitorBounds(wallpaperHwnd, hProgman, hShellDefView, mi.rcMonitor);
            Win32Native.SetWindowPos(
                hChildWorkerW,
                wallpaperHwnd,
                0, 0, 0, 0,
                Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
            return true;
        }

        // Fallback for Windows 10 / Windows 11 <=23H2 sibling WorkerW layout.
        var hLegacyWorker = FindLegacyBackgroundWorkerW();
        if (hLegacyWorker != IntPtr.Zero)
        {
            PrepareWallpaperWindowStyles(wallpaperHwnd);
            Win32Native.SetParent(wallpaperHwnd, hLegacyWorker);
            PositionInParentMonitorBounds(wallpaperHwnd, hLegacyWorker, IntPtr.Zero, mi.rcMonitor);
            return true;
        }

        return false;
    }

    public static void Detach(IntPtr wallpaperHwnd)
    {
        if (wallpaperHwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Win32Native.ShowWindow(wallpaperHwnd, Win32Native.SW_HIDE);
            Win32Native.SetParent(wallpaperHwnd, IntPtr.Zero);
        }
        catch
        {
        }
    }

    private static void PrepareWallpaperWindowStyles(IntPtr hwnd)
    {
        var style = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_STYLE).ToInt64();
        style &= ~(Win32Native.WS_CAPTION | Win32Native.WS_BORDER | Win32Native.WS_DLGFRAME | Win32Native.WS_THICKFRAME | Win32Native.WS_SYSMENU | Win32Native.WS_POPUP);
        style |= Win32Native.WS_CHILD;
        Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_STYLE, new IntPtr(style));

        var exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        exStyle = (exStyle & ~IslandWindowInterop.WS_EX_APPWINDOW & ~Win32Native.WS_EX_TOPMOST)
                  | Win32Native.WS_EX_LAYERED
                  | Win32Native.WS_EX_TOOLWINDOW
                  | Win32Native.WS_EX_NOACTIVATE
                  | Win32Native.WS_EX_TRANSPARENT;
        Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(exStyle));

        Win32Native.SetLayeredWindowAttributes(hwnd, 0, 255, Win32Native.LWA_ALPHA);
    }

    private static void PositionInParentMonitorBounds(
        IntPtr wallpaperHwnd,
        IntPtr parentHwnd,
        IntPtr insertAfterHwnd,
        Win32Native.RECT monitorRect)
    {
        Win32Native.GetWindowRect(parentHwnd, out var parentRect);
        var relX = monitorRect.Left - parentRect.Left;
        var relY = monitorRect.Top - parentRect.Top;
        var width = Math.Max(1, monitorRect.Right - monitorRect.Left);
        var height = Math.Max(1, monitorRect.Bottom - monitorRect.Top);

        Win32Native.SetWindowPos(
            wallpaperHwnd,
            insertAfterHwnd,
            relX,
            relY,
            width,
            height,
            Win32Native.SWP_NOACTIVATE | Win32Native.SWP_FRAMECHANGED);
    }

    private static IntPtr FindLegacyBackgroundWorkerW()
    {
        var target = IntPtr.Zero;
        Win32Native.EnumWindows((topHandle, _) =>
        {
            var shellView = Win32Native.FindWindowExW(topHandle, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (shellView != IntPtr.Zero)
            {
                target = Win32Native.FindWindowExW(IntPtr.Zero, topHandle, "WorkerW", null);
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return target;
    }
}
