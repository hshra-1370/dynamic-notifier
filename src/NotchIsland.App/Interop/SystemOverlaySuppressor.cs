using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using NotchIsland.Core.Services;

namespace NotchIsland.App.Interop;

/// <summary>
/// Intercepts and hides native Windows 10/11 Volume/Brightness hardware OSD popups
/// and default Shell toast notification banners cleanly.
/// </summary>
public sealed class SystemOverlaySuppressor : IDisposable
{
    private static readonly uint CurrentPid = (uint)Environment.ProcessId;
    private static readonly uint[] ToastHookEvents =
    [
        Win32Native.EVENT_OBJECT_LOCATIONCHANGE,
        Win32Native.EVENT_OBJECT_NAMECHANGE,
        Win32Native.EVENT_OBJECT_UNCLOAKED
    ];

    private readonly ConcurrentDictionary<uint, string> _processNameCache = new();
    private readonly ConcurrentDictionary<nint, long> _lastSuppressedTickByHwnd = new();
    private readonly ConcurrentDictionary<nint, long> _lastExternalOverlayTickByHwnd = new();
    private readonly List<IntPtr> _winEventHooks = new();
    private Win32Native.WinEventDelegate? _winEventDelegate;
    private bool _suppressVolumeOsd;
    private bool _suppressToastBanners;
    private bool _suppressExternalPopups;
    private bool _disposed;

    public event EventHandler? ToastBannerSuppressed;
    public event EventHandler<IntPtr>? ExternalNotificationOverlayDetected;

    public void Configure(bool suppressVolumeOsd, bool suppressToastBanners, bool suppressExternalPopups = true)
    {
        if (_disposed)
        {
            return;
        }

        _suppressVolumeOsd = suppressVolumeOsd;
        _suppressToastBanners = suppressToastBanners;
        _suppressExternalPopups = suppressExternalPopups;

        UninstallHooks();

        if (_suppressVolumeOsd || _suppressToastBanners || _suppressExternalPopups)
        {
            InstallHooks();
            ScanAndSuppressVisibleOverlays();
        }
    }

    public void ScanAndSuppressVisibleOverlays()
    {
        if (_disposed || (!_suppressVolumeOsd && !_suppressToastBanners && !_suppressExternalPopups))
        {
            return;
        }

        Win32Native.EnumWindows((hwnd, _) =>
        {
            InspectAndMaybeHide(hwnd);
            return true;
        }, IntPtr.Zero);
    }

    private void InstallHooks()
    {
        _winEventDelegate = OnWinEvent;
        AddWinEventHook(Win32Native.EVENT_OBJECT_SHOW);

        if (_suppressToastBanners || _suppressExternalPopups)
        {
            foreach (var evt in ToastHookEvents)
            {
                AddWinEventHook(evt);
            }
        }
    }

    private void AddWinEventHook(uint eventId)
    {
        if (_winEventDelegate is null)
        {
            return;
        }

        var hook = Win32Native.SetWinEventHook(
            eventId,
            eventId,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            Win32Native.WINEVENT_OUTOFCONTEXT | Win32Native.WINEVENT_SKIPOWNPROCESS);
        if (hook != IntPtr.Zero)
        {
            _winEventHooks.Add(hook);
        }
    }

    private void UninstallHooks()
    {
        foreach (var hook in _winEventHooks)
        {
            if (hook != IntPtr.Zero)
            {
                Win32Native.UnhookWinEvent(hook);
            }
        }
        _winEventHooks.Clear();
        _winEventDelegate = null;
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed ||
            hwnd == IntPtr.Zero ||
            idObject != Win32Native.OBJID_WINDOW ||
            idChild != Win32Native.CHILDID_SELF)
        {
            return;
        }

        InspectAndMaybeHide(hwnd);
    }

    private void InspectAndMaybeHide(IntPtr hwnd)
    {
        if (!Win32Native.IsWindowVisible(hwnd))
        {
            return;
        }

        Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == CurrentPid)
        {
            return;
        }

        var procName = GetProcessName(pid);
        if (!IsRelevantOverlayProcess(procName))
        {
            return;
        }

        var classSb = new StringBuilder(128);
        Win32Native.GetClassNameW(hwnd, classSb, classSb.Capacity);
        var className = classSb.ToString();
        if (string.IsNullOrEmpty(className))
        {
            return;
        }

        if (_suppressVolumeOsd && IsNativeVolumeOsdWindow(hwnd, procName, className))
        {
            HideOverlayWindow(hwnd);
            return;
        }

        if (_suppressExternalPopups && IsExternalNotificationOverlay(hwnd, procName, className))
        {
            HideOverlayWindow(hwnd);
            NotifyExternalOverlayThrottled(hwnd);
            return;
        }

        if (_suppressToastBanners && IsNativeToastBannerWindow(hwnd, procName, className))
        {
            HideOverlayWindow(hwnd);
            NotifyToastSuppressedThrottled(hwnd);
        }
    }

    private static bool IsRelevantOverlayProcess(string procName) =>
        procName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
        procName.Equals("ShellHost", StringComparison.OrdinalIgnoreCase) ||
        procName.Equals("explorer", StringComparison.OrdinalIgnoreCase) ||
        ToastBannerWindowMatcher.IsExternalNotificationOverlayHostProcess(procName);

    private static void HideOverlayWindow(IntPtr hwnd)
    {
        Win32Native.ShowWindow(hwnd, Win32Native.SW_HIDE);
        Win32Native.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            Win32Native.SWP_HIDEWINDOW |
            Win32Native.SWP_NOMOVE |
            Win32Native.SWP_NOSIZE |
            Win32Native.SWP_NOZORDER |
            Win32Native.SWP_NOACTIVATE);
    }

    private void NotifyToastSuppressedThrottled(IntPtr hwnd)
    {
        var now = Environment.TickCount64;
        var key = (nint)hwnd;
        if (_lastSuppressedTickByHwnd.TryGetValue(key, out var prev) && now - prev < 400)
        {
            return;
        }

        if (_lastSuppressedTickByHwnd.Count > 64)
        {
            _lastSuppressedTickByHwnd.Clear();
        }

        _lastSuppressedTickByHwnd[key] = now;
        ToastBannerSuppressed?.Invoke(this, EventArgs.Empty);
    }

    private void NotifyExternalOverlayThrottled(IntPtr hwnd)
    {
        var now = Environment.TickCount64;
        var key = (nint)hwnd;
        if (_lastExternalOverlayTickByHwnd.TryGetValue(key, out var prev) && now - prev < 60)
        {
            return;
        }

        if (_lastExternalOverlayTickByHwnd.Count > 64)
        {
            _lastExternalOverlayTickByHwnd.Clear();
        }

        _lastExternalOverlayTickByHwnd[key] = now;
        ExternalNotificationOverlayDetected?.Invoke(this, hwnd);
    }

    private static bool IsExternalNotificationOverlay(IntPtr hwnd, string procName, string className)
    {
        if (!ToastBannerWindowMatcher.IsExternalNotificationOverlayHostProcess(procName))
        {
            return false;
        }

        var titleSb = new StringBuilder(128);
        Win32Native.GetWindowTextW(hwnd, titleSb, titleSb.Capacity);
        var isForeground = Win32Native.GetForegroundWindow() == hwnd;

        return ToastBannerWindowMatcher.IsExternalNotificationOverlayWindow(
            procName,
            className,
            titleSb.ToString(),
            isForeground);
    }

    private bool IsNativeVolumeOsdWindow(IntPtr hwnd, string procName, string className)
    {
        var isModernOsd = className.Equals("XamlExplorerHostIslandWindow", StringComparison.OrdinalIgnoreCase);
        var isLegacyOsd = className.Equals("NativeHWNDHost", StringComparison.OrdinalIgnoreCase);
        if (!isModernOsd && !isLegacyOsd)
        {
            return false;
        }

        if (!procName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
            !procName.Equals("ShellHost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Alt+Tab ("Task Switching") and Snap Assist have non-empty titles; hardware OSD title is empty.
        if (Win32Native.GetWindowTextLengthW(hwnd) > 0)
        {
            return false;
        }

        if (!Win32Native.GetWindowRect(hwnd, out var r))
        {
            return false;
        }

        var dpi = Win32Native.GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var dipW = (r.Right - r.Left) / scale;
        var dipH = (r.Bottom - r.Top) / scale;

        if (isLegacyOsd)
        {
            if (dipW > 320 || dipH > 420 || dipW < 40 || dipH < 40)
            {
                return false;
            }
            return Win32Native.FindWindowExW(hwnd, IntPtr.Zero, "DirectUIHWND", null) != IntPtr.Zero;
        }

        // Modern Windows 11 hardware volume/brightness OSD sits bottom-center and hosts DesktopWindowContentBridge.
        if (dipW < 60 || dipW > 420 || dipH < 30 || dipH > 200)
        {
            return false;
        }

        if (Win32Native.FindWindowExW(hwnd, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null) == IntPtr.Zero)
        {
            return false;
        }

        var monitor = Win32Native.MonitorFromWindow(hwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (!Win32Native.GetMonitorInfo(monitor, ref mi))
        {
            return false;
        }

        var monCenterX = (mi.rcMonitor.Left + mi.rcMonitor.Right) / 2;
        var monCenterY = (mi.rcMonitor.Top + mi.rcMonitor.Bottom) / 2;
        var winCenterX = (r.Left + r.Right) / 2;

        return Math.Abs(winCenterX - monCenterX) <= (int)(160 * scale) &&
               r.Bottom >= monCenterY;
    }

    private static bool IsNativeToastBannerWindow(IntPtr hwnd, string procName, string className)
    {
        if (!ToastBannerWindowMatcher.IsToastHostProcess(procName) ||
            !ToastBannerWindowMatcher.IsSupportedWindowClass(className))
        {
            return false;
        }

        var titleSb = new StringBuilder(128);
        Win32Native.GetWindowTextW(hwnd, titleSb, titleSb.Capacity);
        var title = titleSb.ToString();

        if (!Win32Native.GetWindowRect(hwnd, out var r))
        {
            return false;
        }

        var monitor = Win32Native.MonitorFromWindow(hwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (!Win32Native.GetMonitorInfo(monitor, ref mi))
        {
            return false;
        }

        var exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        var isTopMost = (exStyle & Win32Native.WS_EX_TOPMOST) != 0;
        var isNoActivate = (exStyle & Win32Native.WS_EX_NOACTIVATE) != 0;
        var isForeground = Win32Native.GetForegroundWindow() == hwnd;

        var dpi = Win32Native.GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var dipW = (r.Right - r.Left) / scale;
        var dipH = (r.Bottom - r.Top) / scale;

        return ToastBannerWindowMatcher.IsNativeToastBannerWindow(
            procName,
            className,
            title,
            isTopMost,
            isNoActivate,
            isForeground,
            dipW,
            dipH,
            r.Left,
            r.Right,
            r.Bottom,
            mi.rcWork.Left,
            mi.rcWork.Right,
            mi.rcMonitor.Left,
            mi.rcMonitor.Top,
            mi.rcMonitor.Right,
            mi.rcMonitor.Bottom,
            scale);
    }

    private string GetProcessName(uint pid)
    {
        if (_processNameCache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        if (_processNameCache.Count > 128)
        {
            _processNameCache.Clear();
        }

        var name = string.Empty;
        var handle = Win32Native.OpenProcess(Win32Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(260);
                var cap = sb.Capacity;
                if (Win32Native.QueryFullProcessImageNameW(handle, 0, sb, ref cap) && cap > 0)
                {
                    name = Path.GetFileNameWithoutExtension(sb.ToString());
                }
            }
            finally
            {
                Win32Native.CloseHandle(handle);
            }
        }

        _processNameCache[pid] = name;
        return name;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        UninstallHooks();
        _processNameCache.Clear();
        _lastSuppressedTickByHwnd.Clear();
        _lastExternalOverlayTickByHwnd.Clear();
    }
}
