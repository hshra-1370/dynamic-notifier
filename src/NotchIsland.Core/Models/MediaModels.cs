namespace NotchIsland.Core.Models;

public enum MediaPlaybackState
{
    Closed = 0,
    Opened = 1,
    Changing = 2,
    Stopped = 3,
    Playing = 4,
    Paused = 5
}

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

public sealed record AlbumPalette(
    RgbColor Accent,
    RgbColor Secondary,
    RgbColor SurfaceTint,
    RgbColor MutedText)
{
    public static AlbumPalette Default { get; } = new(
        Accent: new RgbColor(244, 114, 182),
        Secondary: new RgbColor(139, 92, 246),
        SurfaceTint: new RgbColor(28, 18, 36),
        MutedText: new RgbColor(216, 180, 226));
}

public sealed record MediaTrackInfo
{
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string AlbumTitle { get; init; } = string.Empty;
    public string SourceAppId { get; init; } = string.Empty;
    public string SourceAppName { get; init; } = string.Empty;
    public MediaPlaybackState PlaybackState { get; init; } = MediaPlaybackState.Closed;
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTimeOffset TimelineUpdatedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool CanPlayPause { get; init; }
    public bool CanNext { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanSeek { get; init; }
    public byte[]? ThumbnailBytes { get; init; }
    public AlbumPalette Palette { get; init; } = AlbumPalette.Default;

    public bool HasTrack => !string.IsNullOrWhiteSpace(Title);

    public string CacheKey =>
        $"{Artist.Trim().ToLowerInvariant()}|{Title.Trim().ToLowerInvariant()}|{AlbumTitle.Trim().ToLowerInvariant()}";

    public TimeSpan InterpolatePosition(DateTimeOffset now)
    {
        if (PlaybackState != MediaPlaybackState.Playing)
        {
            return ClampPosition(Position);
        }

        var elapsed = now - TimelineUpdatedAt;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        return ClampPosition(Position + elapsed);
    }

    private TimeSpan ClampPosition(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }
        if (Duration > TimeSpan.Zero && value > Duration)
        {
            return Duration;
        }
        return value;
    }
}
