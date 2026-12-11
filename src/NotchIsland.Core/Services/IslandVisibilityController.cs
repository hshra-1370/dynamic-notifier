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
/// based on desktop visibility, top-edge mouse peek, and user interaction.
/// </summary>
public sealed class IslandVisibilityController
{
    private DateTimeOffset? _peekUntil;
    private bool _topEdgeLatched;

    public bool IsPeeking => _peekUntil.HasValue;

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
