using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NotchIsland.App.Services;

/// <summary>
/// Records the monitor screen natively to H.264 MP4 using Windows MediaStreamSource + MediaTranscoder
/// without requiring external binaries.
/// </summary>
public sealed class ScreenRecorderService : IDisposable
{
    public string RecordingsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        "DynamicNotifier",
        "Recordings");

    private readonly object _gate = new();
    private CancellationTokenSource? _sessionCts;
    private Task<string?>? _recordingTask;
    private MediaStreamSource? _mediaStreamSource;
    private volatile bool _stopRequested;
    private bool _disposed;

    public bool IsRecording { get; private set; }
    public string? CurrentOutputPath { get; private set; }

    public event EventHandler<TimeSpan>? ElapsedUpdated;

    public async Task<bool> StartAsync(int leftPx, int topPx, int widthPx, int heightPx)
    {
        if (_disposed || IsRecording)
        {
            return false;
        }

        // H.264 requires even pixel dimensions.
        var evenWidth = Math.Max(2, widthPx & ~1);
        var evenHeight = Math.Max(2, heightPx & ~1);

        Directory.CreateDirectory(RecordingsDirectory);
        var outPath = Path.Combine(RecordingsDirectory, $"Recording_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
        CurrentOutputPath = outPath;
        _stopRequested = false;

        var cts = new CancellationTokenSource();
        _sessionCts = cts;

        try
        {
            // Create destination file cleanly via StorageFile.
            await File.WriteAllBytesAsync(outPath, Array.Empty<byte>());
            var storageFile = await StorageFile.GetFileFromPathAsync(outPath);
            var outStream = await storageFile.OpenAsync(FileAccessMode.ReadWrite);

            var rawProps = VideoEncodingProperties.CreateUncompressed(
                MediaEncodingSubtypes.Bgra8,
                (uint)evenWidth,
                (uint)evenHeight);
            rawProps.FrameRate.Numerator = 20;
            rawProps.FrameRate.Denominator = 1;

            var videoDesc = new VideoStreamDescriptor(rawProps);
            var mss = new MediaStreamSource(videoDesc)
            {
                BufferTime = TimeSpan.Zero,
                IsLive = true
            };
            _mediaStreamSource = mss;

            var sw = Stopwatch.StartNew();
            var lastNotifyMs = -1000L;
            var frameInterval = TimeSpan.FromMilliseconds(50); // 20 FPS
            var nextFrameAt = TimeSpan.Zero;

            mss.SampleRequested += async (_, args) =>
            {
                var deferral = args.Request.GetDeferral();
                try
                {
                    if (_stopRequested || cts.IsCancellationRequested)
                    {
                        args.Request.Sample = null; // Clean End-of-Stream so MP4 finalizes cleanly
                        return;
                    }

                    var remaining = nextFrameAt - sw.Elapsed;
                    if (remaining > TimeSpan.FromMilliseconds(2))
                    {
                        try
                        {
                            await Task.Delay(remaining, cts.Token);
                        }
                        catch (OperationCanceledException)
                        {
                            args.Request.Sample = null;
                            return;
                        }
                    }

                    if (_stopRequested || cts.IsCancellationRequested)
                    {
                        args.Request.Sample = null;
                        return;
                    }

                    var timestamp = sw.Elapsed;
                    nextFrameAt = timestamp + frameInterval;

                    // MediaTranscoder treats raw Bgra8 MediaStreamSample buffers as bottom-up DIB scanlines.
                    var pixels = ScreenCaptureService.CaptureRegionRawBgra(leftPx, topPx, evenWidth, evenHeight, topDown: false);
                    if (pixels is null)
                    {
                        args.Request.Sample = null;
                        return;
                    }

                    for (var i = 3; i < pixels.Length; i += 4)
                    {
                        pixels[i] = 255;
                    }

                    var sample = MediaStreamSample.CreateFromBuffer(pixels.AsBuffer(), timestamp);
                    sample.Duration = frameInterval;
                    sample.KeyFrame = true;
                    args.Request.Sample = sample;

                    if (timestamp.TotalMilliseconds - lastNotifyMs >= 450)
                    {
                        lastNotifyMs = (long)timestamp.TotalMilliseconds;
                        ElapsedUpdated?.Invoke(this, timestamp);
                    }
                }
                catch
                {
                    args.Request.Sample = null;
                }
                finally
                {
                    deferral.Complete();
                }
            };

            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Audio = null;
            profile.Video.Width = (uint)evenWidth;
            profile.Video.Height = (uint)evenHeight;
            profile.Video.FrameRate.Numerator = 20;
            profile.Video.FrameRate.Denominator = 1;
            profile.Video.Bitrate = 6_000_000;

            var transcoder = new MediaTranscoder
            {
                HardwareAccelerationEnabled = true
            };

            var prep = await transcoder.PrepareMediaStreamSourceTranscodeAsync(mss, outStream, profile);
            if (!prep.CanTranscode)
            {
                outStream.Dispose();
                TryDeleteEmpty(outPath);
                return false;
            }

            IsRecording = true;
            var transcodeOp = prep.TranscodeAsync();
            _recordingTask = Task.Run<string?>(async () =>
            {
                try
                {
                    await transcodeOp;
                }
                catch
                {
                }
                finally
                {
                    await outStream.FlushAsync();
                    outStream.Dispose();
                }
                return File.Exists(outPath) && new FileInfo(outPath).Length > 0 ? outPath : null;
            });

            return true;
        }
        catch
        {
            IsRecording = false;
            TryDeleteEmpty(outPath);
            return false;
        }
    }

    public async Task<string?> StopAsync()
    {
        if (!IsRecording)
        {
            return null;
        }

        _stopRequested = true;
        _sessionCts?.Cancel();

        string? resultPath = null;
        if (_recordingTask is not null)
        {
            try
            {
                resultPath = await _recordingTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
            }
        }

        CleanupSession();
        return resultPath;
    }

    private void CleanupSession()
    {
        IsRecording = false;
        _mediaStreamSource = null;
        _recordingTask = null;
        _sessionCts?.Dispose();
        _sessionCts = null;
    }

    private static void TryDeleteEmpty(string path)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length == 0)
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _stopRequested = true;
        _sessionCts?.Cancel();
    }
}
