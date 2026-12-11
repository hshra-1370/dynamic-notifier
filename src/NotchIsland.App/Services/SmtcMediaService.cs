using System.Runtime.InteropServices.WindowsRuntime;
using NotchIsland.Core.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NotchIsland.App.Services;

/// <summary>
/// Bridges Windows GlobalSystemMediaTransportControls (SMTC) to reactive track state & transport actions.
/// </summary>
public sealed class SmtcMediaService : IDisposable
{
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private string? _lastThumbnailTrackKey;
    private byte[]? _lastThumbnailBytes;
    private AlbumPalette _lastPalette = AlbumPalette.Default;
    private bool _disposed;

    public event EventHandler<MediaTrackInfo>? TrackChanged;

    public MediaTrackInfo CurrentTrack { get; private set; } = new();

    public async Task InitializeAsync()
    {
        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        if (_disposed)
        {
            return;
        }

        _manager.CurrentSessionChanged += OnSessionsUpdated;
        _manager.SessionsChanged += OnSessionsUpdated;
        await RefreshSessionAsync();
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            await session.TryTogglePlayPauseAsync();
        }
        catch
        {
            // Ignore transient WinRT COM errors if session exited mid-call.
        }
    }

    public async Task NextAsync()
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            await session.TrySkipNextAsync();
        }
        catch
        {
        }
    }

    public async Task PreviousAsync()
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            await session.TrySkipPreviousAsync();
        }
        catch
        {
        }
    }

    public async Task SeekAsync(TimeSpan position)
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            var clampedTicks = Math.Max(0L, position.Ticks);
            await session.TryChangePlaybackPositionAsync(clampedTicks);
        }
        catch
        {
        }
    }

    private void OnSessionsUpdated(GlobalSystemMediaTransportControlsSessionManager sender, object args)
    {
        _ = RefreshSessionAsync();
    }

    private void OnSessionPropertyChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = RefreshTrackStateAsync(sender);
    }

    private async Task RefreshSessionAsync()
    {
        if (_disposed || _manager is null)
        {
            return;
        }

        await _refreshGate.WaitAsync();
        try
        {
            var next = PickPreferredSession(_manager);
            if (!ReferenceEquals(next, _activeSession))
            {
                DetachSession(_activeSession);
                _activeSession = next;
                AttachSession(_activeSession);
            }
        }
        finally
        {
            _refreshGate.Release();
        }

        await RefreshTrackStateAsync(_activeSession);
    }

    private async Task RefreshTrackStateAsync(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_disposed)
        {
            return;
        }

        if (session is null)
        {
            CurrentTrack = new MediaTrackInfo();
            TrackChanged?.Invoke(this, CurrentTrack);
            return;
        }

        try
        {
            var mediaProps = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            var title = mediaProps?.Title?.Trim() ?? string.Empty;
            var artist = mediaProps?.Artist?.Trim() ?? string.Empty;
            var album = mediaProps?.AlbumTitle?.Trim() ?? string.Empty;
            var sourceAppId = session.SourceAppUserModelId ?? string.Empty;

            var draftKey = $"{artist.ToLowerInvariant()}|{title.ToLowerInvariant()}|{album.ToLowerInvariant()}";
            byte[]? thumbBytes = _lastThumbnailBytes;
            var palette = _lastPalette;

            if (!string.Equals(draftKey, _lastThumbnailTrackKey, StringComparison.Ordinal) || _lastThumbnailBytes is null)
            {
                thumbBytes = await ReadThumbnailBytesAsync(mediaProps?.Thumbnail);
                palette = await BitmapColorExtractor.ExtractPaletteAsync(thumbBytes);
                _lastThumbnailTrackKey = draftKey;
                _lastThumbnailBytes = thumbBytes;
                _lastPalette = palette;
            }

            var updatedAt = timeline.LastUpdatedTime == default
                ? DateTimeOffset.UtcNow
                : timeline.LastUpdatedTime;

            var track = new MediaTrackInfo
            {
                Title = title,
                Artist = artist,
                AlbumTitle = album,
                SourceAppId = sourceAppId,
                SourceAppName = MapFriendlySourceName(sourceAppId),
                PlaybackState = MapPlaybackState(playback.PlaybackStatus),
                Position = timeline.Position,
                Duration = timeline.EndTime > TimeSpan.Zero ? timeline.EndTime : timeline.MaxSeekTime,
                TimelineUpdatedAt = updatedAt,
                CanPlayPause = playback.Controls.IsPlayEnabled || playback.Controls.IsPauseEnabled,
                CanNext = playback.Controls.IsNextEnabled,
                CanPrevious = playback.Controls.IsPreviousEnabled,
                CanSeek = playback.Controls.IsPlaybackPositionEnabled,
                ThumbnailBytes = thumbBytes,
                Palette = palette
            };

            CurrentTrack = track;
            TrackChanged?.Invoke(this, track);
        }
        catch
        {
            // Ignore transient session disposal races while switching players.
        }
    }

    private static GlobalSystemMediaTransportControlsSession? PickPreferredSession(
        GlobalSystemMediaTransportControlsSessionManager manager)
    {
        var current = manager.GetCurrentSession();
        if (current is not null)
        {
            var status = current.GetPlaybackInfo().PlaybackStatus;
            if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                return current;
            }
        }

        var sessions = manager.GetSessions();
        foreach (var candidate in sessions)
        {
            if (candidate.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                return candidate;
            }
        }

        return current ?? sessions.FirstOrDefault();
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (session is null)
        {
            return;
        }
        session.MediaPropertiesChanged += OnSessionPropertyChanged;
        session.PlaybackInfoChanged += OnSessionPropertyChanged;
        session.TimelinePropertiesChanged += OnSessionPropertyChanged;
    }

    private void DetachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (session is null)
        {
            return;
        }
        session.MediaPropertiesChanged -= OnSessionPropertyChanged;
        session.PlaybackInfoChanged -= OnSessionPropertyChanged;
        session.TimelinePropertiesChanged -= OnSessionPropertyChanged;
    }

    private static async Task<byte[]?> ReadThumbnailBytesAsync(IRandomAccessStreamReference? thumbnailRef)
    {
        if (thumbnailRef is null)
        {
            return null;
        }

        try
        {
            using var stream = await thumbnailRef.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 8 * 1024 * 1024)
            {
                return null;
            }

            var bytes = new byte[stream.Size];
            await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, InputStreamOptions.None);
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    private static MediaPlaybackState MapPlaybackState(GlobalSystemMediaTransportControlsSessionPlaybackStatus status) => status switch
    {
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed => MediaPlaybackState.Closed,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => MediaPlaybackState.Opened,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => MediaPlaybackState.Changing,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => MediaPlaybackState.Stopped,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaPlaybackState.Playing,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaPlaybackState.Paused,
        _ => MediaPlaybackState.Closed
    };

    private static string MapFriendlySourceName(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return "Media";
        }

        var lower = appId.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("applemusic")) return "Apple Music";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("foobar")) return "foobar2000";
        if (lower.Contains("zune") || lower.Contains("mediaplayer")) return "Media Player";

        var dot = appId.LastIndexOf('\\');
        var file = dot >= 0 ? appId[(dot + 1)..] : appId;
        var bang = file.IndexOf('!');
        if (bang > 0)
        {
            file = file[..bang];
        }
        return file.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        DetachSession(_activeSession);
        _activeSession = null;

        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnSessionsUpdated;
            _manager.SessionsChanged -= OnSessionsUpdated;
            _manager = null;
        }

        _refreshGate.Dispose();
    }
}
