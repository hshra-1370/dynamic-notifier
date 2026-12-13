namespace NotchIsland.Core.Services;

public readonly record struct VisibilityInput(
    bool ShowOnlyOnDesktop,
    int RevealDurationSeconds,
    bool IsDesktopVisible,
    bool IsCursorAtTopEdge,
    bool IsPointerInsideIsland,
    bool IsExpanded,
    bool IsPinnedOpen,
    bool IsSettingsOpen,
    bool IsFlyoutActive,
    bool IsToastActive,
    bool IsManuallyHidden,
    DateTimeOffset Now,
    bool IsPrivacyActive = false);

/// <summary>
/// Pure state machine governing when the Dynamic Island should be shown or auto-hidden
/// based on desktop visibility, top-center notch mouse peek, and user interaction.
/// </summary>
public sealed class IslandVisibilityController
{
    public const double DefaultNotchTriggerWidthDip = 114.0;
    public const double DefaultNotchTriggerWidthMultiplier = 3.0;
    public const double DefaultTopEdgeTriggerDip = 4.0;

    private DateTimeOffset? _peekUntil;
    private bool _topEdgeLatched;

    public bool IsPeeking => _peekUntil.HasValue;

    /// <summary>
    /// Evaluates whether the cursor is inside the centered top-edge reveal strip above
    /// the notch/island (3x the collapsed notch width by default) rather than the full top edge.
    /// </summary>
    public static bool IsCursorInNotchTopEdgeZone(
        int cursorX,
        int cursorY,
        int monitorLeft,
        int monitorTop,
        int monitorRight,
        double dpiScale,
        double notchWidthDip,
        double topTriggerDip = DefaultTopEdgeTriggerDip,
        double widthMultiplier = DefaultNotchTriggerWidthMultiplier)
    {
        var monWidth = monitorRight - monitorLeft;
        if (monWidth <= 0)
        {
            return false;
        }

        var safeDpiScale = double.IsFinite(dpiScale) && dpiScale > 0.0 ? dpiScale : 1.0;
        var safeWidthDip = double.IsFinite(notchWidthDip) && notchWidthDip > 0.0
            ? notchWidthDip
            : DefaultNotchTriggerWidthDip;
        var safeTopDip = double.IsFinite(topTriggerDip) && topTriggerDip > 0.0
            ? topTriggerDip
            : DefaultTopEdgeTriggerDip;
        var safeMultiplier = double.IsFinite(widthMultiplier) && widthMultiplier > 0.0
            ? widthMultiplier
            : DefaultNotchTriggerWidthMultiplier;

        var zoneWidthPx = Math.Clamp((int)Math.Ceiling(safeWidthDip * safeMultiplier * safeDpiScale), 1, monWidth);
        var zoneLeft = monitorLeft + ((monWidth - zoneWidthPx) / 2);
        var zoneRight = zoneLeft + zoneWidthPx;
        var topStripPx = Math.Max(4, (int)Math.Ceiling(safeTopDip * safeDpiScale));

        return cursorY >= monitorTop &&
               cursorY <= monitorTop + topStripPx &&
               cursorX >= zoneLeft &&
               cursorX < zoneRight;
    }

    public static bool DoRectsIntersect(
        int aLeft,
        int aTop,
        int aRight,
        int aBottom,
        int bLeft,
        int bTop,
        int bRight,
        int bBottom) =>
        aRight > aLeft &&
        aBottom > aTop &&
        bRight > bLeft &&
        bBottom > bTop &&
        Math.Min(aRight, bRight) > Math.Max(aLeft, bLeft) &&
        Math.Min(aBottom, bBottom) > Math.Max(aTop, bTop);

    public void TriggerPeek(DateTimeOffset now, int durationSeconds)
    {
        var clamped = Math.Clamp(durationSeconds, 2, 120);
        _peekUntil = now.AddSeconds(clamped);
    }

    public void ClearPeek()
    {
        _peekUntil = null;
        _topEdgeLatched = false;
    }

    public bool EvaluateShouldBeVisible(VisibilityInput input)
    {
        if (!input.IsCursorAtTopEdge)
        {
            _topEdgeLatched = false;
        }

        if (input.IsManuallyHidden)
        {
            _peekUntil = null;
            return false;
        }

        if (!input.ShowOnlyOnDesktop)
        {
            _peekUntil = null;
            return true;
        }

        if (input.IsDesktopVisible || input.IsSettingsOpen)
        {
            _peekUntil = null;
            return true;
        }

        var revealDuration = Math.Clamp(input.RevealDurationSeconds, 2, 120);

        if (input.IsExpanded || input.IsPinnedOpen || (input.IsPointerInsideIsland && !input.IsCursorAtTopEdge))
        {
            _peekUntil = input.Now.AddSeconds(revealDuration);
            return true;
        }

        if (input.IsCursorAtTopEdge && !_topEdgeLatched)
        {
            _topEdgeLatched = true;
            _peekUntil = input.Now.AddSeconds(revealDuration);
            return true;
        }

        if (_peekUntil.HasValue && input.Now < _peekUntil.Value)
        {
            return true;
        }

        _peekUntil = null;

        if (input.IsFlyoutActive || input.IsToastActive || input.IsPrivacyActive)
        {
            return true;
        }

        return false;
    }
}
