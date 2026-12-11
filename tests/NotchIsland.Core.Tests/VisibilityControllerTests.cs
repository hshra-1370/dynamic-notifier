using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class VisibilityControllerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 4, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DesktopOnly_VisibleOnDesktop_HiddenWhenAppCoversDesktop()
    {
        var ctrl = new IslandVisibilityController();

        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: true, atTop: false, now: T0)));
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, now: T0.AddSeconds(1))));
    }

    [Fact]
    public void DesktopOnly_TopEdgeHoverRevealsForConfiguredDurationThenHides()
    {
        var ctrl = new IslandVisibilityController();

        // Hidden while inside an app
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, now: T0)));

        // Move cursor to top edge -> reveals
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: true, now: T0.AddSeconds(1), revealSec: 10)));

        // Move cursor away -> stays visible during 10-second peek window
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, now: T0.AddSeconds(6), revealSec: 10)));
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, now: T0.AddSeconds(10.9), revealSec: 10)));

        // Expires after 10 seconds -> hides automatically
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, now: T0.AddSeconds(11.1), revealSec: 10)));
    }

    [Fact]
    public void DesktopOnly_StaysVisibleWhileHoveringOrExpanded_ThenCountsDownAfterLeaving()
    {
        var ctrl = new IslandVisibilityController();

        // Trigger peek at T0
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: true, now: T0, revealSec: 10)));

        // User keeps pointer inside or card expanded for 25 seconds -> still visible
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, inside: true, expanded: true, now: T0.AddSeconds(25), revealSec: 10)));

        // User leaves & collapses at T0 + 25 -> timer starts fresh for 10s
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, now: T0.AddSeconds(30), revealSec: 10)));
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, now: T0.AddSeconds(35.1), revealSec: 10)));
    }

    [Fact]
    public void DesktopOnly_SettingsAndFlyoutsAndManualHide_BehaveProperly()
    {
        var ctrl = new IslandVisibilityController();

        // Settings open keeps visible over apps
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, settingsOpen: true, now: T0)));

        // System flyout briefly shows even over apps, then hides once finished
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, flyout: true, now: T0.AddSeconds(1))));
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, flyout: false, now: T0.AddSeconds(3))));

        // Manual hide hides even on desktop
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: true, atTop: true, manualHide: true, now: T0.AddSeconds(4))));

        // Disabling ShowOnlyOnDesktop keeps always visible
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(showOnlyOnDesktop: false, isDesktop: false, atTop: false, now: T0.AddSeconds(5))));
    }

    [Fact]
    public void DesktopOnly_CursorParkedAtTopEdgeStillHidesAfterDuration_UntilCursorLeavesAndReEnters()
    {
        var ctrl = new IslandVisibilityController();

        // Trigger top-edge peek for 5 seconds
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: true, now: T0, revealSec: 5)));

        // Cursor remains parked at top edge during the 5s window -> still visible
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: true, now: T0.AddSeconds(3), revealSec: 5)));

        // After 5s, even if cursor remained parked at top edge (not expanded), it hides
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: true, now: T0.AddSeconds(5.2), revealSec: 5)));

        // Moving cursor away unlatches top-edge, then moving back triggers a new 5s peek
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: false, now: T0.AddSeconds(6), revealSec: 5)));
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, atTop: true, now: T0.AddSeconds(6.2), revealSec: 5)));
    }

    [Fact]
    public void DesktopOnly_PrivacyIndicatorPeeksOverAppsAndHidesWhenCleared()
    {
        var ctrl = new IslandVisibilityController();

        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, privacyActive: false, now: T0)));
        Assert.True(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, privacyActive: true, now: T0.AddSeconds(1))));
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, privacyActive: false, now: T0.AddSeconds(8))));
        Assert.False(ctrl.EvaluateShouldBeVisible(MakeInput(isDesktop: false, manualHide: true, privacyActive: true, now: T0.AddSeconds(9))));
    }

    private static VisibilityInput MakeInput(
        bool showOnlyOnDesktop = true,
        int revealSec = 10,
        bool isDesktop = true,
        bool atTop = false,
        bool inside = false,
        bool expanded = false,
        bool pinned = false,
        bool settingsOpen = false,
        bool flyout = false,
        bool toast = false,
        bool manualHide = false,
        bool privacyActive = false,
        DateTimeOffset? now = null)
    {
        return new VisibilityInput(
            ShowOnlyOnDesktop: showOnlyOnDesktop,
            RevealDurationSeconds: revealSec,
            IsDesktopVisible: isDesktop,
            IsCursorAtTopEdge: atTop,
            IsPointerInsideIsland: inside,
            IsExpanded: expanded,
            IsPinnedOpen: pinned,
            IsSettingsOpen: settingsOpen,
            IsFlyoutActive: flyout,
            IsToastActive: toast,
            IsManuallyHidden: manualHide,
            Now: now ?? T0,
            IsPrivacyActive: privacyActive);
    }
}
