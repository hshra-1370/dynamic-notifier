using System.Runtime.InteropServices;
using System.Text;

namespace NotchIsland.App.Interop;

/// <summary>
/// Inspects Windows Z-order and monitor bounds to determine whether the user is viewing the Desktop
/// or whether the cursor has reached the top-edge reveal zone.
/// </summary>
public static class DesktopVisibilityDetector
{
    private static readonly HashSet<string> IgnoredShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Shell_InputSwitchTopLevelWindow",
        "Windows.UI.Core.CoreWindow",
        "DummyDWMListenerWindow",
        "EdgeUiInputWndClass",
        "EdgeUiInputTopWndClass",
        "ForegroundStaging",
        "NativeHWNDHost",
        "IME",
        "MSCTFIME UI",
        "CiceroUIWndFrame",
        "TrayNotifyWnd",
        "NotifyIconOverflowWindow",
        "ControlCenterWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Xaml_WindowedPopupClass",
        "CEF-OSC-WIDGET"
    };

    private static readonly uint CurrentPid = (uint)Environment.ProcessId;
    private static readonly int MonitorInfoSize = Marshal.SizeOf<Win32Native.MONITORINFO>();

    [ThreadStatic]
    private static StringBuilder? t_classNameBuffer;

    public static bool IsDesktopVisibleOnWindowMonitor(IntPtr islandHwnd)
    {
        InspectMonitorVisibility(islandHwnd, out var isDesktopVisible, out _);
        return isDesktopVisible;
    }

    /// <summary>
    /// Inspects Win32 Z-order once to report both whether desktop icons are uncovered
    /// and whether an opaque normal window covers virtually the entire monitor work area.
    /// </summary>
    public static void InspectMonitorVisibility(
        IntPtr islandHwnd,
        out bool isDesktopVisible,
        out bool isWallpaperOccluded)
    {
        var monitor = Win32Native.MonitorFromWindow(islandHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = MonitorInfoSize };
        if (!Win32Native.GetMonitorInfo(monitor, ref mi))
        {
            isDesktopVisible = true;
            isWallpaperOccluded = false;
            return;
        }

        var monRect = mi.rcMonitor;
        var workRect = mi.rcWork;
        var shellHwnd = Win32Native.GetShellWindow();
        var foundCoveringWindow = false;
        var foundOpaqueFullCover = false;
        var sb = t_classNameBuffer ??= new StringBuilder(128);

        Win32Native.EnumWindows((hwnd, _) =>
        {
            if (!TryInspectCandidateWindow(hwnd, islandHwnd, sb, minWidth: 80, minHeight: 80, out var r, out var className, out var exStyle))
            {
                return true;
            }

            // Must intersect the target monitor meaningfully.
            var interW = Math.Min(r.Right, monRect.Right) - Math.Max(r.Left, monRect.Left);
            var interH = Math.Min(r.Bottom, monRect.Bottom) - Math.Max(r.Top, monRect.Top);
            if (interW < 80 || interH < 80)
            {
                return true;
            }

            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;

            // If Z-order reaches the actual Desktop host (GetShellWindow/Progman or the WorkerW
            // hosting SHELLDLL_DefView) before any normal app window, the Desktop is on top.
            // Ignore unrelated auxiliary WorkerW windows created by Explorer/Chromium/overlays.
            if (IsDesktopHostWindow(hwnd, className, shellHwnd))
            {
                if (w >= 200 && h >= 200)
                {
                    return false;
                }
                return true;
            }

            if (IgnoredShellClasses.Contains(className))
            {
                return true;
            }

            var isToolWindow = (exStyle & Win32Native.WS_EX_TOOLWINDOW) != 0;
            var isAppWindow = (exStyle & IslandWindowInterop.WS_EX_APPWINDOW) != 0;
            if (isToolWindow && !isAppWindow)
            {
                return true;
            }

            if (IsClickThroughLayered(exStyle))
            {
                return true;
            }

            foundCoveringWindow = true;

            // Treat non-layered windows covering the full work area as opaque occlusion for background video wallpaper.
            if ((exStyle & Win32Native.WS_EX_LAYERED) == 0 &&
                r.Left <= workRect.Left + 8 &&
                r.Top <= workRect.Top + 8 &&
                r.Right >= workRect.Right - 8 &&
                r.Bottom >= workRect.Bottom - 8)
            {
                foundOpaqueFullCover = true;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        isDesktopVisible = !foundCoveringWindow;
        isWallpaperOccluded = foundOpaqueFullCover;
    }

    /// <summary>
    /// Walks windows strictly above <paramref name="islandHwnd"/> in Win32 Z-order and returns
    /// the first visible external window overlapping the given screen rectangle, or IntPtr.Zero.
    /// </summary>
    public static IntPtr FindObscuringWindowAbove(IntPtr islandHwnd, int left, int top, int right, int bottom)
    {
        if (islandHwnd == IntPtr.Zero ||
            right <= left ||
            bottom <= top)
        {
            return IntPtr.Zero;
        }

        var shellHwnd = Win32Native.GetShellWindow();
        var sb = t_classNameBuffer ??= new StringBuilder(128);
        var prev = Win32Native.GetWindow(islandHwnd, Win32Native.GW_HWNDPREV);

        for (var i = 0; prev != IntPtr.Zero && i < 256; i++)
        {
            if (TryInspectCandidateWindow(prev, islandHwnd, sb, minWidth: 1, minHeight: 1, out var r, out var className, out var exStyle) &&
                Core.Services.IslandVisibilityController.DoRectsIntersect(
                    r.Left, r.Top, r.Right, r.Bottom,
                    left, top, right, bottom) &&
                !IsDesktopHostWindow(prev, className, shellHwnd) &&
                !IgnoredShellClasses.Contains(className) &&
                !IsClickThroughLayered(exStyle))
            {
                return prev;
            }

            prev = Win32Native.GetWindow(prev, Win32Native.GW_HWNDPREV);
        }

        return IntPtr.Zero;
    }

    private static bool TryInspectCandidateWindow(
        IntPtr hwnd,
        IntPtr islandHwnd,
        StringBuilder classNameBuffer,
        int minWidth,
        int minHeight,
        out Win32Native.RECT rect,
        out string className,
        out long exStyle)
    {
        rect = default;
        className = string.Empty;
        exStyle = 0;

        if (hwnd == IntPtr.Zero ||
            hwnd == islandHwnd ||
            !Win32Native.IsWindowVisible(hwnd) ||
            Win32Native.IsIconic(hwnd))
        {
            return false;
        }

        if (!Win32Native.GetWindowRect(hwnd, out rect) ||
            rect.Right - rect.Left < minWidth ||
            rect.Bottom - rect.Top < minHeight)
        {
            return false;
        }

        Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == CurrentPid)
        {
            return false;
        }

        if (Win32Native.DwmGetWindowAttribute(hwnd, Win32Native.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 &&
            cloaked != 0)
        {
            return false;
        }

        classNameBuffer.Clear();
        Win32Native.GetClassNameW(hwnd, classNameBuffer, classNameBuffer.Capacity);
        className = classNameBuffer.ToString();
        exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        return true;
    }

    private static bool IsDesktopHostWindow(IntPtr hwnd, string className, IntPtr shellHwnd) =>
        (shellHwnd != IntPtr.Zero && hwnd == shellHwnd) ||
        className.Equals("Progman", StringComparison.OrdinalIgnoreCase) ||
        (className.Equals("WorkerW", StringComparison.OrdinalIgnoreCase) &&
         Win32Native.FindWindowExW(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero);

    private static bool IsClickThroughLayered(long exStyle) =>
        (exStyle & Win32Native.WS_EX_LAYERED) != 0 &&
        (exStyle & Win32Native.WS_EX_TRANSPARENT) != 0;

    public static bool IsCursorAtTopEdgeZone(IntPtr islandHwnd, double notchWidthDip)
    {
        if (!Win32Native.GetCursorPos(out var pt))
        {
            return false;
        }

        var monitor = Win32Native.MonitorFromWindow(islandHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = MonitorInfoSize };
        if (!Win32Native.GetMonitorInfo(monitor, ref mi))
        {
            return false;
        }

        var dpi = Win32Native.GetDpiForWindow(islandHwnd);
        var dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;
        var m = mi.rcMonitor;

        return Core.Services.IslandVisibilityController.IsCursorInNotchTopEdgeZone(
            cursorX: pt.X,
            cursorY: pt.Y,
            monitorLeft: m.Left,
            monitorTop: m.Top,
            monitorRight: m.Right,
            dpiScale: dpiScale,
            notchWidthDip: notchWidthDip);
    }
}
