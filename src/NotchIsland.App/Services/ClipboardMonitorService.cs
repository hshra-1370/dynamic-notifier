using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using NotchIsland.App.Interop;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NotchIsland.App.Services;

/// <summary>
/// Listens for Windows clipboard updates, filters out password managers & sensitive flags,
/// and stores entries encrypted via DPAPI in <see cref="ClipboardHistoryStore"/>.
/// </summary>
public sealed class ClipboardMonitorService
{
    private const int MaxTextBytes = 256 * 1024;
    private const uint MaxImageDimension = 1600;

    private static readonly uint FmtCanIncludeInHistory =
        Win32Native.RegisterClipboardFormatW("CanIncludeInClipboardHistory");
    private static readonly uint FmtExcludeMonitor =
        Win32Native.RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint FmtClipboardIgnore =
        Win32Native.RegisterClipboardFormatW("Clipboard Viewer Ignore");

    private readonly ClipboardHistoryStore _store;
    private readonly SettingsService _settingsService;
    private readonly SemaphoreSlim _captureGate = new(1, 1);
    private DateTimeOffset _suppressUntil = DateTimeOffset.MinValue;

    public ClipboardMonitorService(ClipboardHistoryStore store, SettingsService settingsService)
    {
        _store = store;
        _settingsService = settingsService;
    }

    public ClipboardHistoryStore Store => _store;

    public async Task OnClipboardUpdatedAsync()
    {
        var settings = _settingsService.Current;
        if (!settings.SaveClipboardHistory || DateTimeOffset.UtcNow < _suppressUntil)
        {
            return;
        }

        await _captureGate.WaitAsync();
        try
        {
            if (DateTimeOffset.UtcNow < _suppressUntil)
            {
                return;
            }

            if (ShouldIgnoreClipboardContent(out var sourceProcessName))
            {
                return;
            }

            // Clipboard can briefly be locked by the copying application.
            DataPackageView? content = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    content = Clipboard.GetContent();
                    break;
                }
                catch
                {
                    await Task.Delay(45);
                }
            }

            if (content is null)
            {
                return;
            }

            var entry = await ExtractEntryAsync(content, sourceProcessName);
            if (entry is not null)
            {
                _store.AddOrPromote(entry, settings.MaxClipboardItems);
            }
        }
        catch
        {
        }
        finally
        {
            _captureGate.Release();
        }
    }

    public async Task<bool> CopyEntryToClipboardAsync(ClipboardEntry entry)
    {
        try
        {
            _suppressUntil = DateTimeOffset.UtcNow.AddMilliseconds(900);
            var pkg = new DataPackage();

            switch (entry.Kind)
            {
                case ClipboardItemKind.Text:
                case ClipboardItemKind.Link:
                    if (string.IsNullOrEmpty(entry.FullText))
                    {
                        return false;
                    }
                    pkg.SetText(entry.FullText);
                    break;

                case ClipboardItemKind.Image:
                    if (entry.ImagePngBytes is null || entry.ImagePngBytes.Length == 0)
                    {
                        return false;
                    }
                    var stream = new InMemoryRandomAccessStream();
                    await stream.WriteAsync(entry.ImagePngBytes.AsBuffer());
                    stream.Seek(0);
                    pkg.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
                    break;

                case ClipboardItemKind.Files:
                    if (entry.FilePaths is null || entry.FilePaths.Count == 0)
                    {
                        return false;
                    }
                    var items = new List<IStorageItem>();
                    foreach (var path in entry.FilePaths)
                    {
                        try
                        {
                            if (File.Exists(path))
                            {
                                items.Add(await StorageFile.GetFileFromPathAsync(path));
                            }
                            else if (Directory.Exists(path))
                            {
                                items.Add(await StorageFolder.GetFolderFromPathAsync(path));
                            }
                        }
                        catch
                        {
                        }
                    }

                    if (items.Count == 0)
                    {
                        return false;
                    }
                    pkg.SetStorageItems(items);
                    break;

                default:
                    return false;
            }

            Clipboard.SetContent(pkg);
            Clipboard.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool ShouldIgnoreClipboardContent(out string sourceProcessName)
    {
        sourceProcessName = GetClipboardOwnerProcessName();
        if (ClipboardFilter.IsBlockedPasswordManagerProcess(sourceProcessName))
        {
            return true;
        }

        if (FmtExcludeMonitor != 0 && Win32Native.IsClipboardFormatAvailable(FmtExcludeMonitor))
        {
            return true;
        }

        if (FmtClipboardIgnore != 0 && Win32Native.IsClipboardFormatAvailable(FmtClipboardIgnore))
        {
            return true;
        }

        if (FmtCanIncludeInHistory != 0 && Win32Native.IsClipboardFormatAvailable(FmtCanIncludeInHistory))
        {
            if (TryReadClipboardDword(FmtCanIncludeInHistory, out var canInclude) && canInclude == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryReadClipboardDword(uint format, out int value)
    {
        value = 1;
        if (!Win32Native.OpenClipboard(IntPtr.Zero))
        {
            return false;
        }

        try
        {
            var handle = Win32Native.GetClipboardData(format);
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            var ptr = Win32Native.GlobalLock(handle);
            if (ptr == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                var size = Win32Native.GlobalSize(handle).ToUInt64();
                if (size >= 4)
                {
                    value = System.Runtime.InteropServices.Marshal.ReadInt32(ptr);
                    return true;
                }
                return false;
            }
            finally
            {
                Win32Native.GlobalUnlock(handle);
            }
        }
        finally
        {
            Win32Native.CloseClipboard();
        }
    }

    private static string GetClipboardOwnerProcessName()
    {
        try
        {
            var hwnd = Win32Native.GetClipboardOwner();
            if (hwnd == IntPtr.Zero)
            {
                hwnd = Win32Native.GetForegroundWindow();
            }
            if (hwnd == IntPtr.Zero)
            {
                return string.Empty;
            }

            Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
            {
                return string.Empty;
            }

            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task<ClipboardEntry?> ExtractEntryAsync(DataPackageView content, string sourceApp)
    {
        if (content.Contains(StandardDataFormats.StorageItems))
        {
            var items = await content.GetStorageItemsAsync();
            var paths = items
                .Select(i => i.Path)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();

            if (paths.Count > 0)
            {
                var firstName = Path.GetFileName(paths[0]);
                if (string.IsNullOrWhiteSpace(firstName))
                {
                    firstName = paths[0];
                }

                var preview = paths.Count == 1
                    ? firstName
                    : $"{paths.Count} files · {firstName}";

                return new ClipboardEntry
                {
                    Kind = ClipboardItemKind.Files,
                    PreviewText = preview,
                    FilePaths = paths,
                    SourceApp = sourceApp,
                    ContentHash = ClipboardFilter.ComputeFilesHash(paths)
                };
            }
        }

        if (content.Contains(StandardDataFormats.Bitmap))
        {
            var bitmapRef = await content.GetBitmapAsync();
            var encoded = await EncodePngThumbnailAsync(bitmapRef);
            if (encoded is { } img && img.Bytes.Length > 0)
            {
                return new ClipboardEntry
                {
                    Kind = ClipboardItemKind.Image,
                    PreviewText = $"Image · {img.Width} × {img.Height}",
                    ImagePngBytes = img.Bytes,
                    ImageWidth = img.Width,
                    ImageHeight = img.Height,
                    SourceApp = sourceApp,
                    ContentHash = ClipboardFilter.ComputeHash(img.Bytes)
                };
            }
        }

        if (content.Contains(StandardDataFormats.Text))
        {
            var text = await content.GetTextAsync();
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (text.Length > MaxTextBytes)
            {
                text = text[..MaxTextBytes];
            }

            var kind = ClipboardFilter.ClassifyText(text);
            return new ClipboardEntry
            {
                Kind = kind,
                PreviewText = ClipboardFilter.BuildPreviewText(text),
                FullText = text,
                SourceApp = sourceApp,
                ContentHash = ClipboardFilter.ComputeTextHash(kind, text)
            };
        }

        return null;
    }

    private static async Task<(byte[] Bytes, int Width, int Height)?> EncodePngThumbnailAsync(
        IRandomAccessStreamReference? bitmapRef)
    {
        if (bitmapRef is null)
        {
            return null;
        }

        try
        {
            using var srcStream = await bitmapRef.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(srcStream);
            var origW = decoder.PixelWidth;
            var origH = decoder.PixelHeight;
            if (origW == 0 || origH == 0)
            {
                return null;
            }

            var targetW = origW;
            var targetH = origH;
            if (Math.Max(origW, origH) > MaxImageDimension)
            {
                var ratio = MaxImageDimension / (double)Math.Max(origW, origH);
                targetW = Math.Max(1, (uint)Math.Round(origW * ratio));
                targetH = Math.Max(1, (uint)Math.Round(origH * ratio));
            }

            var transform = new BitmapTransform
            {
                ScaledWidth = targetW,
                ScaledHeight = targetH,
                InterpolationMode = BitmapInterpolationMode.Fant
            };

            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.DoNotColorManage);

            var pixels = pixelData.DetachPixelData();

            using var outStream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                targetW,
                targetH,
                96,
                96,
                pixels);
            await encoder.FlushAsync();

            var bytes = new byte[outStream.Size];
            outStream.Seek(0);
            await outStream.ReadAsync(bytes.AsBuffer(), (uint)outStream.Size, InputStreamOptions.None);
            return (bytes, (int)origW, (int)origH);
        }
        catch
        {
            return null;
        }
    }
}
