namespace NotchIsland.Core.Services;

public enum PrivacyChannel
{
    Microphone = 0,
    Camera = 1,
    Screen = 2
}

/// <summary>
/// Tracks active privacy source apps per channel and retains recently finished sources
/// for a configurable grace period (5-10 seconds) so users can inspect what just accessed mic, camera, or screen.
/// </summary>
public sealed class PrivacyHoldTracker
{
    private readonly TimeSpan _holdDuration;
    private readonly Dictionary<PrivacyChannel, Dictionary<string, DateTimeOffset>> _seenByChannel = new()
    {
        [PrivacyChannel.Microphone] = new(StringComparer.OrdinalIgnoreCase),
        [PrivacyChannel.Camera] = new(StringComparer.OrdinalIgnoreCase),
        [PrivacyChannel.Screen] = new(StringComparer.OrdinalIgnoreCase)
    };

    public PrivacyHoldTracker(TimeSpan? holdDuration = null)
    {
        var resolved = holdDuration ?? TimeSpan.FromSeconds(7);
        _holdDuration = resolved < TimeSpan.Zero ? TimeSpan.Zero : resolved;
    }

    public TimeSpan HoldDuration => _holdDuration;

    public void RecordActivity(PrivacyChannel channel, string appName, DateTimeOffset timestampUtc)
    {
        if (string.IsNullOrWhiteSpace(appName))
        {
            return;
        }

        var map = _seenByChannel[channel];
        if (!map.TryGetValue(appName, out var existing) || timestampUtc > existing)
        {
            map[appName] = timestampUtc;
        }
    }

    public (IReadOnlyList<string> MicApps, IReadOnlyList<string> CameraApps, IReadOnlyList<string> ScreenApps) Resolve(
        IEnumerable<string> activeMicApps,
        IEnumerable<string> activeCamApps,
        IEnumerable<string> activeScreenApps,
        DateTimeOffset nowUtc)
    {
        UpdateChannel(PrivacyChannel.Microphone, activeMicApps, nowUtc);
        UpdateChannel(PrivacyChannel.Camera, activeCamApps, nowUtc);
        UpdateChannel(PrivacyChannel.Screen, activeScreenApps, nowUtc);

        return (
            GetSortedApps(PrivacyChannel.Microphone),
            GetSortedApps(PrivacyChannel.Camera),
            GetSortedApps(PrivacyChannel.Screen));
    }

    private void UpdateChannel(PrivacyChannel channel, IEnumerable<string> activeApps, DateTimeOffset nowUtc)
    {
        var map = _seenByChannel[channel];

        foreach (var app in activeApps)
        {
            if (!string.IsNullOrWhiteSpace(app))
            {
                map[app] = nowUtc;
            }
        }

        List<string>? expired = null;
        foreach (var (app, seenAt) in map)
        {
            if (nowUtc - seenAt > _holdDuration)
            {
                expired ??= new List<string>();
                expired.Add(app);
            }
        }

        if (expired is not null)
        {
            foreach (var app in expired)
            {
                map.Remove(app);
            }
        }
    }

    private IReadOnlyList<string> GetSortedApps(PrivacyChannel channel)
    {
        var map = _seenByChannel[channel];
        return map.Count == 0
            ? Array.Empty<string>()
            : map.Keys.OrderBy(static x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
