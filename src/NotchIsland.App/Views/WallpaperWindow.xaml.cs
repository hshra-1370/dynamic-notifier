using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using NotchIsland.App.Interop;
using NotchIsland.Core.Services;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.Media.Core;
using Windows.Media.Playback;
using WinRT.Interop;

namespace NotchIsland.App.Views;

/// <summary>
/// Hardware-accelerated Win2D + MediaFoundation FrameServer video surface
/// with single-decoder native looping, pause-on-occlusion, and real-time GPU color grading.
/// </summary>
public sealed partial class WallpaperWindow : Window
{
    private readonly IntPtr _monitorRefHwnd;
    private readonly DispatcherQueue _dispatcher;
    private readonly object _renderLock = new();

    private MediaPlayer? _player;
    private MediaPlaybackSession? _session;
    private MediaSource? _source;
    private TypedEventHandler<MediaPlayer, object>? _mediaOpenedHandler;
    private TypedEventHandler<MediaPlayer, object>? _videoFrameHandler;
    private int _cachedVideoWidth;
    private int _cachedVideoHeight;
    private bool _warming;

    private CanvasDevice? _canvasDevice;
    private CanvasSwapChain? _swapChain;
    private CanvasRenderTarget? _videoFrameTarget;
    private readonly ColorMatrixEffect _colorEffect = new();

    private string _loadedPath = string.Empty;
    private bool _attached;
    private volatile bool _isPlaying;
    private bool _muteAudio = true;
    private volatile bool _closed;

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

        _player = new MediaPlayer
        {
            IsVideoFrameServerEnabled = true,
            RealTimePlayback = false,
            IsLoopingEnabled = true,
            AutoPlay = false,
            IsMuted = true
        };
        _session = _player.PlaybackSession;

        _mediaOpenedHandler = (_, _) => _dispatcher.TryEnqueue(OnPlayerMediaOpened);
        _videoFrameHandler = (sender, _) => OnVideoFrameAvailable(sender);

        _player.MediaOpened += _mediaOpenedHandler;
        _player.VideoFrameAvailable += _videoFrameHandler;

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
        if (_player is not null)
        {
            _player.IsMuted = _muteAudio;
        }

        if (!string.Equals(_loadedPath, videoPath, StringComparison.OrdinalIgnoreCase))
        {
            LoadVideo(videoPath);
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
        if (_closed || _player is null)
        {
            return;
        }

        if (active && !_isPlaying)
        {
            _warming = false;
            _player.IsMuted = _muteAudio;
            _player.Play();
            _isPlaying = true;
        }
        else if (!active && _isPlaying)
        {
            _isPlaying = false;
            _warming = false;
            try
            {
                _player.Pause();
            }
            catch
            {
            }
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

    private void LoadVideo(string videoPath)
    {
        _loadedPath = videoPath;
        _isPlaying = false;
        _warming = false;
        Volatile.Write(ref _cachedVideoWidth, 0);
        Volatile.Write(ref _cachedVideoHeight, 0);

        lock (_renderLock)
        {
            _hasRenderedAtLeastOnce = false;
            _videoFrameTarget?.Dispose();
            _videoFrameTarget = null;
        }

        if (_player is null)
        {
            return;
        }

        _player.Pause();
        _player.IsLoopingEnabled = true;
        _player.IsMuted = _muteAudio;

        _source?.Dispose();
        _source = MediaSource.CreateFromUri(new Uri(videoPath));
        _player.Source = _source;
    }

    private void OnPlayerMediaOpened()
    {
        if (_closed || _player is null || _session is null)
        {
            return;
        }

        var vw = (int)_session.NaturalVideoWidth;
        var vh = (int)_session.NaturalVideoHeight;
        if (vw > 0 && vh > 0)
        {
            Volatile.Write(ref _cachedVideoWidth, vw);
            Volatile.Write(ref _cachedVideoHeight, vh);
        }

        if (_isPlaying)
        {
            if (_session.PlaybackState != MediaPlaybackState.Playing)
            {
                _player.IsMuted = _muteAudio;
                _player.Play();
            }
            return;
        }

        if (!_hasRenderedAtLeastOnce && !_warming)
        {
            // Decode and present frame 0 once so paused startup displays the wallpaper immediately.
            _warming = true;
            _player.IsMuted = true;
            _player.Play();
        }
    }

    private void OnVideoFrameAvailable(MediaPlayer sender)
    {
        if (_closed)
        {
            return;
        }

        if (_warming)
        {
            _warming = false;
            if (!_isPlaying)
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

                _dispatcher.TryEnqueue(() =>
                {
                    if (!_closed && !_isPlaying && _player is not null)
                    {
                        try
                        {
                            _player.Pause();
                        }
                        catch
                        {
                        }
                    }
                });
                return;
            }
        }

        if (!_isPlaying)
        {
            return;
        }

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
            var vw = Volatile.Read(ref _cachedVideoWidth);
            var vh = Volatile.Read(ref _cachedVideoHeight);
            if (vw <= 0 || vh <= 0)
            {
                var session = _session ?? sourcePlayer.PlaybackSession;
                vw = (int)session.NaturalVideoWidth;
                vh = (int)session.NaturalVideoHeight;
                if (vw > 0 && vh > 0)
                {
                    Volatile.Write(ref _cachedVideoWidth, vw);
                    Volatile.Write(ref _cachedVideoHeight, vh);
                }
            }
            if (vw <= 0 || vh <= 0)
            {
                return;
            }

            // GPU-scale 4K/oversized frames down to monitor swapchain pixel dimensions while preserving aspect ratio.
            var dpiScale = Math.Max(1.0, _swapChainDpi / 96.0);
            var targetPanelPxW = Math.Max(1.0, _swapChainWidthDip * dpiScale);
            var targetPanelPxH = Math.Max(1.0, _swapChainHeightDip * dpiScale);
            var coverScale = Math.Max(targetPanelPxW / vw, targetPanelPxH / vh);
            var copyW = coverScale < 1.0 ? Math.Max(1, (int)Math.Ceiling(vw * coverScale)) : vw;
            var copyH = coverScale < 1.0 ? Math.Max(1, (int)Math.Ceiling(vh * coverScale)) : vh;

            if (_videoFrameTarget is null ||
                (int)_videoFrameTarget.SizeInPixels.Width != copyW ||
                (int)_videoFrameTarget.SizeInPixels.Height != copyH)
            {
                _videoFrameTarget?.Dispose();
                _videoFrameTarget = new CanvasRenderTarget(
                    _canvasDevice,
                    copyW,
                    copyH,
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

    private void OnWallpaperClosed(object sender, WindowEventArgs args)
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        _isPlaying = false;
        _warming = false;

        var hwnd = WindowNative.GetWindowHandle(this);
        DesktopWallpaperHost.Detach(hwnd);

        if (_player is not null)
        {
            if (_mediaOpenedHandler is not null)
            {
                try { _player.MediaOpened -= _mediaOpenedHandler; } catch { }
            }
            if (_videoFrameHandler is not null)
            {
                try { _player.VideoFrameAvailable -= _videoFrameHandler; } catch { }
            }
            _mediaOpenedHandler = null;
            _videoFrameHandler = null;

            try
            {
                _player.Pause();
                _player.Source = null;
                _player.Dispose();
            }
            catch
            {
            }
            _player = null;
        }

        _session = null;
        _source?.Dispose();
        _source = null;

        try
        {
            VideoSwapChainPanel.SwapChain = null;
        }
        catch
        {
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
