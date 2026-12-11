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

    public static bool IsDesktopVisibleOnWindowMonitor(IntPtr islandHwnd)
    {
        var monitor = Win32Native.MonitorFromWindow(islandHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (!Win32Native.GetMonitorInfo(monitor, ref mi))
        {
            return true;
        }

        var monRect = mi.rcMonitor;
        var shellHwnd = Win32Native.GetShellWindow();
        var foundCoveringWindow = false;
        var sb = new StringBuilder(128);

        Win32Native.EnumWindows((hwnd, _) =>
        {
            if (hwnd == islandHwnd || !Win32Native.IsWindowVisible(hwnd) || Win32Native.IsIconic(hwnd))
            {
                return true;
            }

            if (Win32Native.DwmGetWindowAttribute(hwnd, Win32Native.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 &&
                cloaked != 0)
            {
                return true;
            }

            Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == CurrentPid)
            {
                return true;
            }

            if (!Win32Native.GetWindowRect(hwnd, out var r))
            {
                return true;
            }

            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;
            if (w < 80 || h < 80)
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

            sb.Clear();
            Win32Native.GetClassNameW(hwnd, sb, sb.Capacity);
            var className = sb.ToString();

            // If Z-order reaches the actual Desktop host (GetShellWindow/Progman or the WorkerW
            // hosting SHELLDLL_DefView) before any normal app window, the Desktop is on top.
            // Ignore unrelated auxiliary WorkerW windows created by Explorer/Chromium/overlays.
            var isDesktopHost =
                (shellHwnd != IntPtr.Zero && hwnd == shellHwnd) ||
                className.Equals("Progman", StringComparison.OrdinalIgnoreCase) ||
                (className.Equals("WorkerW", StringComparison.OrdinalIgnoreCase) &&
                 Win32Native.FindWindowExW(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero);

            if (isDesktopHost)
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

            var exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            var isToolWindow = (exStyle & Win32Native.WS_EX_TOOLWINDOW) != 0;
            var isAppWindow = (exStyle & IslandWindowInterop.WS_EX_APPWINDOW) != 0;
            if (isToolWindow && !isAppWindow)
            {
                return true;
            }

            var isClickThroughLayered =
                (exStyle & Win32Native.WS_EX_LAYERED) != 0 &&
                (exStyle & Win32Native.WS_EX_TRANSPARENT) != 0;
            if (isClickThroughLayered)
            {
                return true;
            }

            foundCoveringWindow = true;
            return false;
        }, IntPtr.Zero);

        return !foundCoveringWindow;
    }

    public static bool IsCursorAtTopEdgeZone(IntPtr islandHwnd)
    {
        if (!Win32Native.GetCursorPos(out var pt))
        {
            return false;
        }

        var monitor = Win32Native.MonitorFromWindow(islandHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (!Win32Native.GetMonitorInfo(monitor, ref mi))
        {
            return false;
        }

        var m = mi.rcMonitor;
        var monWidth = m.Right - m.Left;
        var marginX = (int)(monWidth * 0.14);

        // Trigger across the top 4px edge (excluding far-left/right window close corners).
        return pt.Y >= m.Top &&
               pt.Y <= m.Top + 4 &&
               pt.X >= m.Left + marginX &&
               pt.X <= m.Right - marginX;
    }
}
