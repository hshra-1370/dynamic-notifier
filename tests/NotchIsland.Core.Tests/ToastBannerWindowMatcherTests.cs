using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class ToastBannerWindowMatcherTests
{
    [Fact]
    public void MatchesEnglishShellExperienceHostToast()
    {
        var match = ToastBannerWindowMatcher.IsNativeToastBannerWindow(
            processName: "ShellExperienceHost",
            className: "Windows.UI.Core.CoreWindow",
            title: "New notification",
            isTopMost: true,
            isNoActivate: true,
            isForegroundWindow: false,
            dipWidth: 396,
            dipHeight: 132,
            winLeft: 1500,
            winRight: 1896,
            winBottom: 1020,
            workLeft: 0,
            workRight: 1920,
            monitorLeft: 0,
            monitorTop: 0,
            monitorRight: 1920,
            monitorBottom: 1080,
            scale: 1.0);

        Assert.True(match);
    }

    [Fact]
    public void MatchesTallStackedToastAbove360Dip()
    {
        var match = ToastBannerWindowMatcher.IsNativeToastBannerWindow(
            processName: "ShellExperienceHost",
            className: "Windows.UI.Core.CoreWindow",
            title: "New notification",
            isTopMost: true,
            isNoActivate: true,
            isForegroundWindow: false,
            dipWidth: 396,
            dipHeight: 490,
            winLeft: 1500,
            winRight: 1896,
            winBottom: 1020,
            workLeft: 0,
            workRight: 1920,
            monitorLeft: 0,
            monitorTop: 0,
            monitorRight: 1920,
            monitorBottom: 1080,
            scale: 1.0);

        Assert.True(match);
    }

    [Fact]
    public void MatchesLocalizedOrShellHostBottomRightBanner()
    {
        var match = ToastBannerWindowMatcher.IsNativeToastBannerWindow(
            processName: "ShellHost",
            className: "XamlExplorerHostIslandWindow",
            title: "اعلان جدید",
            isTopMost: true,
            isNoActivate: true,
            isForegroundWindow: false,
            dipWidth: 380,
            dipHeight: 140,
            winLeft: 1516,
            winRight: 1896,
            winBottom: 1020,
            workLeft: 0,
            workRight: 1920,
            monitorLeft: 0,
            monitorTop: 0,
            monitorRight: 1920,
            monitorBottom: 1080,
            scale: 1.0);

        Assert.True(match);
    }

    [Fact]
    public void ExcludesNotificationCenterQuickSettingsAndForeground()
    {
        Assert.False(ToastBannerWindowMatcher.IsNativeToastBannerWindow(
            processName: "ShellExperienceHost",
            className: "Windows.UI.Core.CoreWindow",
            title: "Notification Center",
            isTopMost: true,
            isNoActivate: false,
            isForegroundWindow: false,
            dipWidth: 396,
            dipHeight: 620,
            winLeft: 1500,
            winRight: 1896,
            winBottom: 1020,
            workLeft: 0,
            workRight: 1920,
            monitorLeft: 0,
            monitorTop: 0,
            monitorRight: 1920,
            monitorBottom: 1080,
            scale: 1.0));

        Assert.False(ToastBannerWindowMatcher.IsNativeToastBannerWindow(
            processName: "ShellHost",
            className: "Windows.UI.Core.CoreWindow",
            title: "Quick settings",
            isTopMost: true,
            isNoActivate: false,
            isForegroundWindow: false,
            dipWidth: 380,
            dipHeight: 420,
            winLeft: 1516,
            winRight: 1896,
            winBottom: 1020,
            workLeft: 0,
            workRight: 1920,
            monitorLeft: 0,
            monitorTop: 0,
            monitorRight: 1920,
            monitorBottom: 1080,
            scale: 1.0));

        Assert.False(ToastBannerWindowMatcher.IsNativeToastBannerWindow(
            processName: "ShellExperienceHost",
            className: "Windows.UI.Core.CoreWindow",
            title: "New notification",
            isTopMost: true,
            isNoActivate: true,
            isForegroundWindow: true,
            dipWidth: 396,
            dipHeight: 132,
            winLeft: 1500,
            winRight: 1896,
            winBottom: 1020,
            workLeft: 0,
            workRight: 1920,
            monitorLeft: 0,
            monitorTop: 0,
            monitorRight: 1920,
            monitorBottom: 1080,
            scale: 1.0));
    }

    [Fact]
    public void ExcludesBottomCenterVolumeOsdFromToastMatcher()
    {
        var match = ToastBannerWindowMatcher.IsNativeToastBannerWindow(
            processName: "ShellHost",
            className: "XamlExplorerHostIslandWindow",
            title: "",
            isTopMost: true,
            isNoActivate: true,
            isForegroundWindow: false,
            dipWidth: 260,
            dipHeight: 68,
            winLeft: 830,
            winRight: 1090,
            winBottom: 1010,
            workLeft: 0,
            workRight: 1920,
            monitorLeft: 0,
            monitorTop: 0,
            monitorRight: 1920,
            monitorBottom: 1080,
            scale: 1.0);

        Assert.False(match);
    }

    [Fact]
    public void MatchesSheedNotificationOverlayWindowAndExcludesAuxiliaryWindows()
    {
        Assert.True(ToastBannerWindowMatcher.IsExternalNotificationOverlayWindow(
            processName: "SheedNotification",
            className: "HwndWrapper[SheedNotification.exe;;b22377f6-c1cc-4a3d-9e64-06d78f395a27]",
            title: "Sheed Notification",
            isForegroundWindow: false));

        Assert.False(ToastBannerWindowMatcher.IsExternalNotificationOverlayWindow(
            processName: "SheedNotification",
            className: "HwndWrapper[SheedNotification.exe;;7c19f102-f90e-4380-b43c-be77e358af65]",
            title: "Hidden Window",
            isForegroundWindow: false));

        Assert.False(ToastBannerWindowMatcher.IsExternalNotificationOverlayWindow(
            processName: "SheedAntivirus",
            className: "HwndWrapper[SheedAntivirus.exe;;516dd242-eb25-4eac-adf0-07c70dad88c8]",
            title: "Sheed Antivirus",
            isForegroundWindow: false));

        Assert.False(ToastBannerWindowMatcher.IsExternalNotificationOverlayWindow(
            processName: "SheedNotification",
            className: "HwndWrapper[SheedNotification.exe;;b22377f6-c1cc-4a3d-9e64-06d78f395a27]",
            title: "Sheed Notification",
            isForegroundWindow: true));
    }
}
