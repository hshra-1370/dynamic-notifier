using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;

namespace NotchIsland.App.Services;

/// <summary>
/// On-demand webcam mirror preview via WinRT MediaCapture + MediaFrameReader.
/// Immediately releases the camera hardware whenever stopped so the webcam LED turns off.
/// </summary>
public sealed class CameraMirrorService : IAsyncDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly SoftwareBitmapSource _bitmapSource = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    private MediaCapture? _capture;
    private MediaFrameReader? _frameReader;
    private bool _isFrameUpdating;
    private bool _disposed;

    public CameraMirrorService(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public SoftwareBitmapSource ImageSource => _bitmapSource;

    public bool IsRunning { get; private set; }

    public string? LastError { get; private set; }

    public async Task<bool> StartAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed || IsRunning)
            {
                return IsRunning;
            }

            LastError = null;
            var groups = await MediaFrameSourceGroup.FindAllAsync();
            MediaFrameSourceGroup? selectedGroup = null;
            MediaFrameSourceInfo? selectedInfo = null;

            foreach (var group in groups)
            {
                var info = group.SourceInfos.FirstOrDefault(s =>
                    s.SourceKind == MediaFrameSourceKind.Color &&
                    (s.MediaStreamType == MediaStreamType.VideoPreview || s.MediaStreamType == MediaStreamType.VideoRecord));
                if (info is not null)
                {
                    selectedGroup = group;
                    selectedInfo = info;
                    break;
                }
            }

            if (selectedGroup is null || selectedInfo is null)
            {
                LastError = "No webcam detected on this PC.";
                return false;
            }

            _capture = new MediaCapture();
            var settings = new MediaCaptureInitializationSettings
            {
                SourceGroup = selectedGroup,
                SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                StreamingCaptureMode = StreamingCaptureMode.Video
            };

            await _capture.InitializeAsync(settings);

            var frameSource = _capture.FrameSources[selectedInfo.Id];
            _frameReader = await _capture.CreateFrameReaderAsync(frameSource);
            _frameReader.FrameArrived += OnFrameArrived;

            var status = await _frameReader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                LastError = $"Camera start failed ({status}).";
                await StopInternalAsync();
                return false;
            }

            IsRunning = true;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            await StopInternalAsync();
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await StopInternalAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopInternalAsync()
    {
        IsRunning = false;

        if (_frameReader is not null)
        {
            _frameReader.FrameArrived -= OnFrameArrived;
            try
            {
                await _frameReader.StopAsync();
            }
            catch
            {
            }
            _frameReader.Dispose();
            _frameReader = null;
        }

        if (_capture is not null)
        {
            _capture.Dispose();
            _capture = null;
        }
    }

    private void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (!IsRunning || _isFrameUpdating)
        {
            return;
        }

        using var frameRef = sender.TryAcquireLatestFrame();
        var softwareBitmap = frameRef?.VideoMediaFrame?.SoftwareBitmap;
        if (softwareBitmap is null)
        {
            return;
        }

        try
        {
            SoftwareBitmap converted;
            if (softwareBitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8 ||
                softwareBitmap.BitmapAlphaMode != BitmapAlphaMode.Premultiplied)
            {
                converted = SoftwareBitmap.Convert(
                    softwareBitmap,
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied);
            }
            else
            {
                converted = SoftwareBitmap.Copy(softwareBitmap);
            }

            _isFrameUpdating = true;
            var enqueued = _dispatcher.TryEnqueue(async () =>
            {
                try
                {
                    if (IsRunning)
                    {
                        await _bitmapSource.SetBitmapAsync(converted);
                    }
                }
                catch
                {
                }
                finally
                {
                    converted.Dispose();
                    _isFrameUpdating = false;
                }
            });

            if (!enqueued)
            {
                converted.Dispose();
                _isFrameUpdating = false;
            }
        }
        catch
        {
            _isFrameUpdating = false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        await StopAsync();
        _gate.Dispose();
    }
}
