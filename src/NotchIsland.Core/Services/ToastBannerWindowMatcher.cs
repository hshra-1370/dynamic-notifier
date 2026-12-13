namespace NotchIsland.Core.Services;

/// <summary>
/// Evaluates Win32 window metadata to identify native Windows 10/11 toast notification banners
/// without matching interactive Shell panels such as Notification Center or Quick Settings.
/// </summary>
public static class ToastBannerWindowMatcher
{
    private static readonly string[] ExcludedTitles =
    [
        "Notification Center",
        "Action center",
        "Control Center",
        "Quick settings",
        "Start",
        "Search",
        "Task Switching",
        "Snap Assist",
        "Jump List",
        "Calendar"
    ];

    public static bool IsToastHostProcess(string? processName) =>
        !string.IsNullOrWhiteSpace(processName) &&
        (processName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
         processName.Equals("ShellHost", StringComparison.OrdinalIgnoreCase));

    public static bool IsExternalNotificationOverlayHostProcess(string? processName) =>
        !string.IsNullOrWhiteSpace(processName) &&
        processName.Equals("SheedNotification", StringComparison.OrdinalIgnoreCase);

    public static bool IsExternalNotificationOverlayWindow(
        string? processName,
        string? className,
        string? title,
        bool isForegroundWindow)
    {
        if (isForegroundWindow || !IsExternalNotificationOverlayHostProcess(processName))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(className) ||
            !className.StartsWith("HwndWrapper[", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(title) &&
               title.Trim().Equals("Sheed Notification", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSupportedWindowClass(string? className) =>
        !string.IsNullOrWhiteSpace(className) &&
        (className.Equals("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) ||
         className.Equals("XamlExplorerHostIslandWindow", StringComparison.OrdinalIgnoreCase));

    public static bool IsNativeToastBannerWindow(
        string processName,
        string className,
        string title,
        bool isTopMost,
        bool isNoActivate,
        bool isForegroundWindow,
        double dipWidth,
        double dipHeight,
        int winLeft,
        int winRight,
        int winBottom,
        int workLeft,
        int workRight,
        int monitorLeft,
        int monitorTop,
        int monitorRight,
        int monitorBottom,
        double scale)
    {
        if (!IsToastHostProcess(processName) || !IsSupportedWindowClass(className))
        {
            return false;
        }

        if (isForegroundWindow)
        {
            return false;
        }

        foreach (var excluded in ExcludedTitles)
        {
            if (title.Contains(excluded, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (className.Equals("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) &&
            title.Equals("New notification", StringComparison.OrdinalIgnoreCase))
        {
            return dipWidth is >= 160 and <= 640 &&
                   dipHeight is >= 36 and <= 800;
        }

        if (!isTopMost || !isNoActivate)
        {
            return false;
        }

        if (dipWidth is < 220 or > 580 || dipHeight is < 48 or > 680)
        {
            return false;
        }

        var safeScale = scale > 0 ? scale : 1.0;
        var monCenterX = (monitorLeft + monitorRight) / 2;
        var monCenterY = (monitorTop + monitorBottom) / 2;
        var winCenterX = (winLeft + winRight) / 2;

        var nearBottom = winBottom >= monCenterY;
        var nearSideEdge = winRight >= workRight - (int)(140 * safeScale) ||
                           winLeft <= workLeft + (int)(140 * safeScale);
        var notCentered = Math.Abs(winCenterX - monCenterX) > (int)(160 * safeScale);

        return nearBottom && nearSideEdge && notCentered;
    }
}
