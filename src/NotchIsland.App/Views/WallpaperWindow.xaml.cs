using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using NotchIsland.App.Interop;
using NotchIsland.Core.Services;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Playback;
using WinRT.Interop;

namespace NotchIsland.App.Views;

/// <summary>
/// Hardware-accelerated Win2D + MediaFoundation FrameServer video surface (HDR / 10-bit capable)
/// with dual pre-rolled ping-pong looping and real-time GPU color spectrum grading (grayscale + R/G/B gains).
/// </summary>
public sealed partial class WallpaperWindow : Window
{
    private readonly IntPtr _monitorRefHwnd;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _loopTimer;
    private readonly object _renderLock = new();

    private readonly MediaPlayer?[] _players = new MediaPlayer?[2];
    private readonly MediaSource?[] _sources = new MediaSource?[2];
    private readonly bool[] _warming = new bool[2];
    private readonly bool[] _warmed = new bool[2];
    private readonly bool[] _pendingWarmAfterSeek = new bool[2];

    private CanvasDevice? _canvasDevice;
    private CanvasSwapChain? _swapChain;
    private CanvasRenderTarget? _videoFrameTarget;
    private readonly ColorMatrixEffect _colorEffect = new();

    private string _loadedPath = string.Empty;
    private bool _attached;
    private bool _isPlaying;
    private bool _muteAudio = true;
    private bool _closed;
    private volatile int _activeSlot;
    private DateTimeOffset _lastSwapAt = DateTimeOffset.MinValue;

    private bool _isIdentityColor = true;
    private bool _hasRenderedAtLeastOnce;
    private bool _pausedRedrawPending;
    private float _swapChainWidthDip = 1920f;
    private float _swapChainHeightDip = 1080f;
    private float _swapChainDpi = 96f;

    public WallpaperWindow(IntPtr monitorRefHwnd)
    {
        _monitorRefHwnd = monitorRefHwnd;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        InitializeComponent();

        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        try
        {
            appWindow.IsShownInSwitchers = false;
        }
        catch
        {
        }

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = false;
        }

        InitializeCanvasDevice();

        for (var slot = 0; slot < 2; slot++)
        {
            var capturedSlot = slot;
            var player = new MediaPlayer
            {
                IsVideoFrameServerEnabled = true,
                RealTimePlayback = true,
                IsLoopingEnabled = false,
                AutoPlay = false,
                IsMuted = true
            };
            player.MediaOpened += (_, _) => _dispatcher.TryEnqueue(() => OnPlayerMediaOpened(capturedSlot));
            player.MediaEnded += (_, _) => _dispatcher.TryEnqueue(() => OnPlayerMediaEnded(capturedSlot));
            player.PlaybackSession.SeekCompleted += (_, _) => _dispatcher.TryEnqueue(() => OnPlayerSeekCompleted(capturedSlot));
            player.VideoFrameAvailable += (sender, _) => OnVideoFrameAvailable(capturedSlot, sender);
            _players[slot] = player;
        }

        _loopTimer = _dispatcher.CreateTimer();
        _loopTimer.Interval = TimeSpan.FromMilliseconds(25);
        _loopTimer.Tick += (_, _) => CheckLoopBoundary();

        Closed += OnWallpaperClosed;
    }

    public bool IsAttached => _attached;

    public void EnsureAttached()
    {
        if (_closed || _attached)
        {
            return;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        if (DesktopWallpaperHost.AttachBehindIcons(hwnd, _monitorRefHwnd))
        {
            Win32Native.ShowWindow(hwnd, Win32Native.SW_SHOWNA);
            _attached = true;
            SyncSwapChainFromWindowBounds();
        }
    }

    public void Reposition()
    {
        if (_closed)
        {
            return;
        }

        _attached = false;
        EnsureAttached();
    }

    public void ApplySettingsAndPlay(
        string videoPath,
        bool mute,
        bool shouldPlay,
        bool grayscale = false,
        double saturationPercent = 100.0,
        double redPercent = 100.0,
        double greenPercent = 100.0,
        double bluePercent = 100.0,
        double hueDegrees = 0.0,
        double brightnessPercent = 100.0,
        double contrastPercent = 100.0)
    {
        if (_closed || string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath))
        {
            return;
        }

        EnsureAttached();
        ApplyColorGrade(
            grayscale,
            saturationPercent,
            redPercent,
            greenPercent,
            bluePercent,
            hueDegrees,
            brightnessPercent,
            contrastPercent);

        _muteAudio = mute;
        for (var i = 0; i < 2; i++)
        {
            if (_players[i] is { } p)
            {
                p.IsMuted = i == _activeSlot ? _muteAudio : true;
            }
        }

        if (!string.Equals(_loadedPath, videoPath, StringComparison.OrdinalIgnoreCase))
        {
            LoadVideoOnBothPlayers(videoPath);
        }

        SetPlaybackActive(shouldPlay);
    }

    public void ApplyColorGrade(
        bool grayscale,
        double saturationPercent,
        double redPercent,
        double greenPercent,
        double bluePercent,
        double hueDegrees = 0.0,
        double brightnessPercent = 100.0,
        double contrastPercent = 100.0)
    {
        if (_closed)
        {
            return;
        }

        var isIdentity = WallpaperColorFilter.IsIdentity(
            grayscale,
            saturationPercent,
            redPercent,
            greenPercent,
            bluePercent,
            hueDegrees,
            brightnessPercent,
            contrastPercent);
        var m = WallpaperColorFilter.BuildMatrix(
            grayscale,
            saturationPercent,
            redPercent,
            greenPercent,
            bluePercent,
            hueDegrees,
            brightnessPercent,
            contrastPercent);

        var needsPausedRedraw = false;
        lock (_renderLock)
        {
            _isIdentityColor = isIdentity;
            _colorEffect.ColorMatrix = new Matrix5x4
            {
                M11 = m.M11,
                M12 = m.M12,
                M13 = m.M13,
                M14 = 0f,
                M21 = m.M21,
                M22 = m.M22,
                M23 = m.M23,
                M24 = 0f,
                M31 = m.M31,
                M32 = m.M32,
                M33 = m.M33,
                M34 = 0f,
                M41 = 0f,
                M42 = 0f,
                M43 = 0f,
                M44 = 1f,
                M51 = m.M51,
                M52 = m.M52,
                M53 = m.M53,
                M54 = 0f
            };

            if (!_isPlaying && _hasRenderedAtLeastOnce)
            {
                needsPausedRedraw = true;
            }
        }

        if (needsPausedRedraw && !_pausedRedrawPending)
        {
            _pausedRedrawPending = true;
            _dispatcher.TryEnqueue(() =>
            {
                _pausedRedrawPending = false;
                if (!_closed && !_isPlaying)
                {
                    RedrawCurrentFrameSafely();
                }
            });
        }
    }

    public void SetPlaybackActive(bool active)
    {
        if (_closed)
        {
            return;
        }

        var activePlayer = _players[_activeSlot];
        if (activePlayer is null)
        {
            return;
        }

        if (active && !_isPlaying)
        {
            activePlayer.IsMuted = _muteAudio;
            activePlayer.Play();
            _isPlaying = true;
            if (!activePlayer.IsLoopingEnabled)
            {
                _loopTimer.Start();
            }
        }
        else if (!active && _isPlaying)
        {
            _loopTimer.Stop();
            for (var i = 0; i < 2; i++)
            {
                try
                {
                    _players[i]?.Pause();
                }
                catch
                {
                }
            }
            _isPlaying = false;
        }
    }

    private void InitializeCanvasDevice()
    {
        try
        {
            // Own a dedicated CanvasDevice so closing or resetting WallpaperWindow never disposes CanvasDevice.GetSharedDevice().
            _canvasDevice = new CanvasDevice();
            _canvasDevice.DeviceLost += OnCanvasDeviceLost;
        }
        catch
        {
            _canvasDevice = null;
        }
    }

    private void OnCanvasDeviceLost(CanvasDevice sender, object args)
    {
        if (!_closed)
        {
            _dispatcher.TryEnqueue(RecreateDeviceResources);
        }
    }

    private void RecreateDeviceResources()
    {
        if (_closed)
        {
            return;
        }

        lock (_renderLock)
        {
            _videoFrameTarget?.Dispose();
            _videoFrameTarget = null;
            _swapChain?.Dispose();
            _swapChain = null;
            if (_canvasDevice is not null)
            {
                _canvasDevice.DeviceLost -= OnCanvasDeviceLost;
                _canvasDevice.Dispose();
                _canvasDevice = null;
            }
            InitializeCanvasDevice();
        }

        SyncSwapChainFromWindowBounds();
    }

    private void VideoSwapChainPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width > 1 && e.NewSize.Height > 1)
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var dpi = Math.Max(96f, (float)Win32Native.GetDpiForWindow(hwnd));
            EnsureSwapChainSize((float)e.NewSize.Width, (float)e.NewSize.Height, dpi);
        }
    }

    private void SyncSwapChainFromWindowBounds()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var dpi = Math.Max(96f, (float)Win32Native.GetDpiForWindow(hwnd));
        var scale = dpi / 96f;

        if (VideoSwapChainPanel.ActualWidth > 1 && VideoSwapChainPanel.ActualHeight > 1)
        {
            EnsureSwapChainSize((float)VideoSwapChainPanel.ActualWidth, (float)VideoSwapChainPanel.ActualHeight, dpi);
            return;
        }

        if (Win32Native.GetWindowRect(hwnd, out var rect))
        {
            var wDip = Math.Max(1f, (rect.Right - rect.Left) / scale);
            var hDip = Math.Max(1f, (rect.Bottom - rect.Top) / scale);
            EnsureSwapChainSize(wDip, hDip, dpi);
        }
    }

    private void EnsureSwapChainSize(float widthDip, float heightDip, float dpi)
    {
        if (_closed)
        {
            return;
        }

        var w = Math.Max(1f, widthDip);
        var h = Math.Max(1f, heightDip);
        var targetDpi = Math.Max(96f, dpi);

        CanvasSwapChain? createdSwapChain = null;
        lock (_renderLock)
        {
            if (_canvasDevice is null)
            {
                return;
            }

            if (_swapChain is null)
            {
                _swapChainWidthDip = w;
                _swapChainHeightDip = h;
                _swapChainDpi = targetDpi;
                _swapChain = new CanvasSwapChain(
                    _canvasDevice,
                    w,
                    h,
                    targetDpi,
                    DirectXPixelFormat.B8G8R8A8UIntNormalized,
                    2,
                    CanvasAlphaMode.Ignore);
                createdSwapChain = _swapChain;
            }
            else if (Math.Abs(_swapChainWidthDip - w) >= 1f ||
                     Math.Abs(_swapChainHeightDip - h) >= 1f ||
                     Math.Abs(_swapChainDpi - targetDpi) >= 1f)
            {
                _swapChainWidthDip = w;
                _swapChainHeightDip = h;
                _swapChainDpi = targetDpi;
                _swapChain.ResizeBuffers(w, h, targetDpi);
            }
        }

        if (createdSwapChain is not null)
        {
            VideoSwapChainPanel.SwapChain = createdSwapChain;
        }
    }

    private void LoadVideoOnBothPlayers(string videoPath)
    {
        _loopTimer.Stop();
        _loadedPath = videoPath;
        _isPlaying = false;
        _activeSlot = 0;

        lock (_renderLock)
        {
            _hasRenderedAtLeastOnce = false;
            _videoFrameTarget?.Dispose();
            _videoFrameTarget = null;
        }

        var uri = new Uri(videoPath);
        for (var i = 0; i < 2; i++)
        {
            var player = _players[i];
            if (player is null)
            {
                continue;
            }

            _warming[i] = false;
            _warmed[i] = false;
            _pendingWarmAfterSeek[i] = false;
            player.Pause();
            player.IsLoopingEnabled = false;
            player.IsMuted = i == 0 ? _muteAudio : true;

            _sources[i]?.Dispose();
            _sources[i] = MediaSource.CreateFromUri(uri);
            player.Source = _sources[i];
        }
    }

    private void OnPlayerMediaOpened(int slot)
    {
        if (_closed)
        {
            return;
        }

        var player = _players[slot];
        if (player is null)
        {
            return;
        }

        var duration = player.PlaybackSession.NaturalDuration;
        if (slot == _activeSlot && duration > TimeSpan.Zero && duration < TimeSpan.FromMilliseconds(450))
        {
            // Very short clips (<450ms) loop natively on slot 0 without dual seek racing.
            player.IsLoopingEnabled = true;
            _loopTimer.Stop();
            if (_isPlaying && player.PlaybackSession.PlaybackState != MediaPlaybackState.Playing)
            {
                player.IsMuted = _muteAudio;
                player.Play();
            }
            return;
        }

        if (slot == _activeSlot && _isPlaying)
        {
            if (player.PlaybackSession.PlaybackState != MediaPlaybackState.Playing)
            {
                player.IsMuted = _muteAudio;
                player.Play();
            }
            return;
        }

        if (((slot != _activeSlot && !_warmed[slot]) || (slot == _activeSlot && !_isPlaying && !_hasRenderedAtLeastOnce)) && !_warming[slot])
        {
            // Pre-decode frame 0 so standby loop handoff or paused startup never shows a blank black frame.
            _warming[slot] = true;
            player.IsMuted = true;
            player.Play();
        }
    }

    private void OnPlayerSeekCompleted(int slot)
    {
        if (_closed || slot == _activeSlot || !_pendingWarmAfterSeek[slot])
        {
            return;
        }

        _pendingWarmAfterSeek[slot] = false;
        if (_players[slot] is { Source: not null } standby)
        {
            _warming[slot] = true;
            standby.IsMuted = true;
            standby.Play();
        }
    }

    private void OnVideoFrameAvailable(int slot, MediaPlayer sender)
    {
        if (_closed)
        {
            return;
        }

        if (_warming[slot])
        {
            _warming[slot] = false;
            _warmed[slot] = true;
            if (slot == _activeSlot && !_isPlaying && !_hasRenderedAtLeastOnce)
            {
                try
                {
                    lock (_renderLock)
                    {
                        RenderFrameLocked(sender);
                    }
                }
                catch (Exception ex) when (_canvasDevice is not null && _canvasDevice.IsDeviceLost(ex.HResult))
                {
                    _dispatcher.TryEnqueue(RecreateDeviceResources);
                }
                catch
                {
                }
            }
            if (slot != _activeSlot || !_isPlaying)
            {
                _dispatcher.TryEnqueue(() =>
                {
                    if (_closed || (slot == _activeSlot && _isPlaying))
                    {
                        return;
                    }
                    if (_players[slot] is { } standby)
                    {
                        try
                        {
                            standby.Pause();
                        }
                        catch
                        {
                        }
                    }
                });
                return;
            }
        }

        if (slot != _activeSlot)
        {
            return;
        }

        _warmed[slot] = true;

        try
        {
            lock (_renderLock)
            {
                RenderFrameLocked(sender);
            }
        }
        catch (Exception ex) when (_canvasDevice is not null && _canvasDevice.IsDeviceLost(ex.HResult))
        {
            _dispatcher.TryEnqueue(RecreateDeviceResources);
        }
        catch
        {
        }
    }

    private void RedrawCurrentFrameSafely()
    {
        try
        {
            lock (_renderLock)
            {
                RenderFrameLocked(sourcePlayer: null);
            }
        }
        catch (Exception ex) when (_canvasDevice is not null && _canvasDevice.IsDeviceLost(ex.HResult))
        {
            _dispatcher.TryEnqueue(RecreateDeviceResources);
        }
        catch
        {
        }
    }

    private void RenderFrameLocked(MediaPlayer? sourcePlayer)
    {
        if (_closed || _canvasDevice is null || _swapChain is null)
        {
            return;
        }

        if (sourcePlayer is not null)
        {
            var session = sourcePlayer.PlaybackSession;
            var vw = (int)session.NaturalVideoWidth;
            var vh = (int)session.NaturalVideoHeight;
            if (vw <= 0 || vh <= 0)
            {
                return;
            }

            if (_videoFrameTarget is null ||
                (int)_videoFrameTarget.SizeInPixels.Width != vw ||
                (int)_videoFrameTarget.SizeInPixels.Height != vh)
            {
                _videoFrameTarget?.Dispose();
                _videoFrameTarget = new CanvasRenderTarget(
                    _canvasDevice,
                    vw,
                    vh,
                    96f,
                    DirectXPixelFormat.B8G8R8A8UIntNormalized,
                    CanvasAlphaMode.Premultiplied);
            }

            sourcePlayer.CopyFrameToVideoSurface(_videoFrameTarget);
            _hasRenderedAtLeastOnce = true;
        }
        else if (!_hasRenderedAtLeastOnce || _videoFrameTarget is null)
        {
            return;
        }

        var panelW = Math.Max(1.0, _swapChainWidthDip);
        var panelH = Math.Max(1.0, _swapChainHeightDip);
        var srcSize = _videoFrameTarget.Size;
        var srcRect = new Windows.Foundation.Rect(0, 0, srcSize.Width, srcSize.Height);
        var scale = Math.Max(panelW / srcSize.Width, panelH / srcSize.Height);
        var drawW = srcSize.Width * scale;
        var drawH = srcSize.Height * scale;
        var destRect = new Windows.Foundation.Rect(
            (panelW - drawW) * 0.5,
            (panelH - drawH) * 0.5,
            drawW,
            drawH);

        using (var ds = _swapChain.CreateDrawingSession(Colors.Black))
        {
            if (_isIdentityColor)
            {
                ds.DrawImage(_videoFrameTarget, destRect, srcRect);
            }
            else
            {
                _colorEffect.Source = _videoFrameTarget;
                ds.DrawImage(_colorEffect, destRect, srcRect);
            }
        }

        _swapChain.Present(0);
    }

    private void CheckLoopBoundary()
    {
        if (_closed || !_isPlaying)
        {
            return;
        }

        var active = _players[_activeSlot];
        if (active is null || active.IsLoopingEnabled)
        {
            return;
        }

        var duration = active.PlaybackSession.NaturalDuration;
        if (duration < TimeSpan.FromMilliseconds(450))
        {
            return;
        }

        var pos = active.PlaybackSession.Position;
        if (pos >= duration - TimeSpan.FromMilliseconds(65))
        {
            SwapToStandbyAndRewindOld();
        }
    }

    private void OnPlayerMediaEnded(int slot)
    {
        if (_closed || !_isPlaying || slot != _activeSlot)
        {
            return;
        }

        var active = _players[slot];
        if (active is null || active.IsLoopingEnabled)
        {
            return;
        }

        SwapToStandbyAndRewindOld();
    }

    private void SwapToStandbyAndRewindOld()
    {
        var now = DateTimeOffset.UtcNow;
        if ((now - _lastSwapAt).TotalMilliseconds < 220)
        {
            return;
        }
        _lastSwapAt = now;

        var oldSlot = _activeSlot;
        var nextSlot = 1 - oldSlot;
        var oldPlayer = _players[oldSlot];
        var nextPlayer = _players[nextSlot];

        if (nextPlayer is not null && nextPlayer.Source is not null && _warmed[nextSlot])
        {
            _activeSlot = nextSlot;
            nextPlayer.IsMuted = _muteAudio;
            nextPlayer.Play();

            if (oldPlayer is not null)
            {
                try
                {
                    _warmed[oldSlot] = false;
                    _warming[oldSlot] = false;
                    _pendingWarmAfterSeek[oldSlot] = true;
                    oldPlayer.IsMuted = true;
                    oldPlayer.Pause();
                    oldPlayer.PlaybackSession.Position = TimeSpan.Zero;
                }
                catch
                {
                    _pendingWarmAfterSeek[oldSlot] = false;
                }
            }
        }
        else if (oldPlayer is not null)
        {
            try
            {
                oldPlayer.PlaybackSession.Position = TimeSpan.Zero;
                oldPlayer.Play();
            }
            catch
            {
            }
        }
    }

    private void OnWallpaperClosed(object sender, WindowEventArgs args)
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        _loopTimer.Stop();

        var hwnd = WindowNative.GetWindowHandle(this);
        DesktopWallpaperHost.Detach(hwnd);

        for (var i = 0; i < 2; i++)
        {
            if (_players[i] is { } p)
            {
                try
                {
                    p.Pause();
                    p.Source = null;
                    p.Dispose();
                }
                catch
                {
                }
                _players[i] = null;
            }

            _sources[i]?.Dispose();
            _sources[i] = null;
        }

        lock (_renderLock)
        {
            _colorEffect.Source = null;
            _colorEffect.Dispose();
            _videoFrameTarget?.Dispose();
            _videoFrameTarget = null;
            _swapChain?.Dispose();
            _swapChain = null;
            if (_canvasDevice is not null)
            {
                _canvasDevice.DeviceLost -= OnCanvasDeviceLost;
                _canvasDevice.Dispose();
                _canvasDevice = null;
            }
        }
    }
}
