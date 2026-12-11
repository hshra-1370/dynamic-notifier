using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using NotchIsland.App.Interop;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NotchIsland.App.Services;

/// <summary>
/// Captures desktop monitors or arbitrary screen regions cleanly via GDI BitBlt,
/// saves crisp PNGs under Pictures\NotchIsland\Captures, and copies to clipboard.
/// </summary>
public sealed class ScreenCaptureService
{
    public string CapturesDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        "DynamicNotifier",
        "Captures");

    public static (int Left, int Top, int Width, int Height) GetMonitorPixelBounds(IntPtr windowHwnd)
    {
        var monitor = Win32Native.MonitorFromWindow(windowHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (Win32Native.GetMonitorInfo(monitor, ref mi))
        {
            var r = mi.rcMonitor;
            return (r.Left, r.Top, Math.Max(2, r.Right - r.Left), Math.Max(2, r.Bottom - r.Top));
        }

        return GetVirtualScreenBounds();
    }

    public static (int Left, int Top, int Width, int Height) GetVirtualScreenBounds()
    {
        var x = Win32Native.GetSystemMetrics(Win32Native.SM_XVIRTUALSCREEN);
        var y = Win32Native.GetSystemMetrics(Win32Native.SM_YVIRTUALSCREEN);
        var w = Win32Native.GetSystemMetrics(Win32Native.SM_CXVIRTUALSCREEN);
        var h = Win32Native.GetSystemMetrics(Win32Native.SM_CYVIRTUALSCREEN);
        return (x, y, Math.Max(2, w), Math.Max(2, h));
    }

    public static byte[]? CaptureRegionRawBgra(int leftPx, int topPx, int widthPx, int heightPx, bool topDown = true)
    {
        if (widthPx <= 0 || heightPx <= 0)
        {
            return null;
        }

        var screenDc = Win32Native.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return null;
        }

        var memDc = IntPtr.Zero;
        var dib = IntPtr.Zero;
        var oldObj = IntPtr.Zero;

        try
        {
            memDc = Win32Native.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
            {
                return null;
            }

            var bmi = new Win32Native.BITMAPINFO
            {
                bmiHeader = new Win32Native.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<Win32Native.BITMAPINFOHEADER>(),
                    biWidth = widthPx,
                    // Negative height produces top-down BGRA32 for WPF/PNG; positive height produces bottom-up DIB scanlines expected by Media Foundation uncompressed Bgra8.
                    biHeight = topDown ? -heightPx : heightPx,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = Win32Native.BI_RGB,
                    biSizeImage = (uint)(widthPx * heightPx * 4)
                }
            };

            dib = Win32Native.CreateDIBSection(memDc, ref bmi, Win32Native.DIB_RGB_COLORS, out var pBits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || pBits == IntPtr.Zero)
            {
                return null;
            }

            oldObj = Win32Native.SelectObject(memDc, dib);
            if (!Win32Native.BitBlt(memDc, 0, 0, widthPx, heightPx, screenDc, leftPx, topPx, Win32Native.SRCCOPY | Win32Native.CAPTUREBLT))
            {
                return null;
            }

            var byteCount = widthPx * heightPx * 4;
            var pixels = new byte[byteCount];
            Marshal.Copy(pBits, pixels, 0, byteCount);
            return pixels;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                Win32Native.SelectObject(memDc, oldObj);
            }
            if (dib != IntPtr.Zero)
            {
                Win32Native.DeleteObject(dib);
            }
            if (memDc != IntPtr.Zero)
            {
                Win32Native.DeleteDC(memDc);
            }
            Win32Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public async Task<(string FilePath, int Width, int Height)?> CaptureRegionToPngAndClipboardAsync(
        int leftPx,
        int topPx,
        int widthPx,
        int heightPx,
        string filePrefix = "Screenshot")
    {
        var bgra = CaptureRegionRawBgra(leftPx, topPx, widthPx, heightPx);
        if (bgra is null)
        {
            return null;
        }

        // Ensure opaque alpha across captured desktop pixels.
        for (var i = 3; i < bgra.Length; i += 4)
        {
            bgra[i] = 255;
        }

        Directory.CreateDirectory(CapturesDirectory);
        var fileName = $"{filePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        var fullPath = Path.Combine(CapturesDirectory, fileName);

        using var memStream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, memStream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            (uint)widthPx,
            (uint)heightPx,
            96.0,
            96.0,
            bgra);
        await encoder.FlushAsync();

        var pngBytes = new byte[memStream.Size];
        memStream.Seek(0);
        await memStream.ReadAsync(pngBytes.AsBuffer(), (uint)pngBytes.Length, InputStreamOptions.None);
        await File.WriteAllBytesAsync(fullPath, pngBytes);

        // Copy image to Windows Clipboard cleanly (triggers DPAPI clipboard history too).
        try
        {
            var clipStream = new InMemoryRandomAccessStream();
            await clipStream.WriteAsync(pngBytes.AsBuffer());
            clipStream.Seek(0);

            var package = new DataPackage();
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(clipStream));
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch
        {
        }

        return (fullPath, widthPx, heightPx);
    }
}
