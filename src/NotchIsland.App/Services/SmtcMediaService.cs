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
    private int _pendingSessionRefresh;
    private int _pendingTrackRefresh;
    private int _drainLoopRunning;
    private string? _lastThumbnailTrackKey;
    private byte[]? _lastThumbnailBytes;
    private AlbumPalette _lastPalette = AlbumPalette.Default;
    private volatile bool _disposed;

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
        if (_disposed)
        {
            return;
        }

        Interlocked.Exchange(ref _pendingSessionRefresh, 1);
        ScheduleRefreshDrain();
    }

    private void OnSessionPropertyChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        if (_disposed || !ReferenceEquals(sender, _activeSession))
        {
            return;
        }

        Interlocked.Exchange(ref _pendingTrackRefresh, 1);
        ScheduleRefreshDrain();
    }

    private void ScheduleRefreshDrain()
    {
        if (_disposed)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _drainLoopRunning, 1, 0) == 0)
        {
            _ = DrainRefreshesAsync();
        }
    }

    private Task RefreshSessionAsync()
    {
        if (_disposed || _manager is null)
        {
            return Task.CompletedTask;
        }

        Interlocked.Exchange(ref _pendingSessionRefresh, 1);
        return DrainRefreshesAsync();
    }

    private async Task DrainRefreshesAsync()
    {
        try
        {
            await _refreshGate.WaitAsync().ConfigureAwait(false);
            try
            {
                while (!_disposed && _manager is not null)
                {
                    var needSession = Interlocked.Exchange(ref _pendingSessionRefresh, 0) != 0;
                    var needTrack = Interlocked.Exchange(ref _pendingTrackRefresh, 0) != 0;
                    if (!needSession && !needTrack)
                    {
                        break;
                    }

                    if (needSession)
                    {
                        GlobalSystemMediaTransportControlsSession? next = null;
                        try
                        {
                            next = PickPreferredSession(_manager);
                        }
                        catch
                        {
                        }

                        if (!ReferenceEquals(next, _activeSession))
                        {
                            DetachSession(_activeSession);
                            _activeSession = next;
                            AttachSession(_activeSession);
                            needTrack = true;
                        }
                    }

                    if (needTrack && !_disposed)
                    {
                        await RefreshTrackStateAsync(_activeSession).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                _refreshGate.Release();
            }
        }
        catch
        {
        }
        finally
        {
            Interlocked.Exchange(ref _drainLoopRunning, 0);
            // Catch events that arrived between loop exit and clearing _drainLoopRunning.
            if (!_disposed &&
                _manager is not null &&
                (Volatile.Read(ref _pendingSessionRefresh) != 0 || Volatile.Read(ref _pendingTrackRefresh) != 0))
            {
                ScheduleRefreshDrain();
            }
        }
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
            if (_disposed || !ReferenceEquals(session, _activeSession))
            {
                return;
            }

            var playback = session.GetPlaybackInfo();
            var controls = playback?.Controls;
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
                if (_disposed)
                {
                    return;
                }
                palette = await BitmapColorExtractor.ExtractPaletteAsync(thumbBytes);
                _lastThumbnailTrackKey = draftKey;
                _lastThumbnailBytes = thumbBytes;
                _lastPalette = palette;
            }

            var updatedAt = timeline is null || timeline.LastUpdatedTime == default
                ? DateTimeOffset.UtcNow
                : timeline.LastUpdatedTime;
            var position = timeline?.Position ?? TimeSpan.Zero;
            var duration = timeline is null
                ? TimeSpan.Zero
                : (timeline.EndTime > TimeSpan.Zero ? timeline.EndTime : timeline.MaxSeekTime);

            var track = new MediaTrackInfo
            {
                Title = title,
                Artist = artist,
                AlbumTitle = album,
                SourceAppId = sourceAppId,
                SourceAppName = MapFriendlySourceName(sourceAppId),
                PlaybackState = playback is not null ? MapPlaybackState(playback.PlaybackStatus) : MediaPlaybackState.Closed,
                Position = position,
                Duration = duration,
                TimelineUpdatedAt = updatedAt,
                CanPlayPause = controls is not null && (controls.IsPlayEnabled || controls.IsPauseEnabled),
                CanNext = controls?.IsNextEnabled ?? false,
                CanPrevious = controls?.IsPreviousEnabled ?? false,
                CanSeek = controls?.IsPlaybackPositionEnabled ?? false,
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
            var status = current.GetPlaybackInfo()?.PlaybackStatus;
            if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                return current;
            }
        }

        var sessions = manager.GetSessions();
        foreach (var candidate in sessions)
        {
            if (candidate.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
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
    }
}
