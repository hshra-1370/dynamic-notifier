using System.Runtime.InteropServices.WindowsRuntime;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NotchIsland.App.Services;

/// <summary>
/// Decodes encoded album art image bytes via WinRT BitmapDecoder and extracts an <see cref="AlbumPalette"/>.
/// </summary>
public static class BitmapColorExtractor
{
    public static async Task<AlbumPalette> ExtractPaletteAsync(byte[]? imageBytes)
    {
        if (imageBytes is null || imageBytes.Length == 0)
        {
            return AlbumPalette.Default;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(imageBytes.AsBuffer());
            stream.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(stream);
            var transform = new BitmapTransform
            {
                ScaledWidth = Math.Min(64, decoder.PixelWidth),
                ScaledHeight = Math.Min(64, decoder.PixelHeight),
                InterpolationMode = BitmapInterpolationMode.Linear
            };

            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);

            var bytes = pixelData.DetachPixelData();
            return AlbumColorExtractor.ExtractFromBgra(
                bytes,
                (int)transform.ScaledWidth,
                (int)transform.ScaledHeight);
        }
        catch
        {
            return AlbumPalette.Default;
        }
    }

    /// <summary>
    /// Decodes and softens album artwork into a compact 48x48 BGRA buffer for smooth ambient backdrops.
    /// </summary>
    public static async Task<(byte[] Pixels, int Width, int Height)?> CreateBlurredAmbientPixelsAsync(
        byte[]? imageBytes,
        int targetSize = 48)
    {
        if (imageBytes is null || imageBytes.Length == 0)
        {
            return null;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(imageBytes.AsBuffer());
            stream.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(stream);
            var size = (uint)Math.Clamp(targetSize, 16, 96);
            var transform = new BitmapTransform
            {
                ScaledWidth = size,
                ScaledHeight = size,
                InterpolationMode = BitmapInterpolationMode.Linear
            };

            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);

            var pixels = pixelData.DetachPixelData();
            ApplyBoxBlurBgra(pixels, (int)size, (int)size, passes: 4);
            return (pixels, (int)size, (int)size);
        }
        catch
        {
            return null;
        }
    }

    private static void ApplyBoxBlurBgra(byte[] pixels, int width, int height, int passes)
    {
        var temp = new byte[pixels.Length];
        for (var pass = 0; pass < passes; pass++)
        {
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var sumB = 0;
                    var sumG = 0;
                    var sumR = 0;
                    var count = 0;

                    for (var dy = -2; dy <= 2; dy++)
                    {
                        var sy = Math.Clamp(y + dy, 0, height - 1);
                        for (var dx = -2; dx <= 2; dx++)
                        {
                            var sx = Math.Clamp(x + dx, 0, width - 1);
                            var idx = (sy * width + sx) * 4;
                            sumB += pixels[idx];
                            sumG += pixels[idx + 1];
                            sumR += pixels[idx + 2];
                            count++;
                        }
                    }

                    var dst = (y * width + x) * 4;
                    temp[dst] = (byte)(sumB / count);
                    temp[dst + 1] = (byte)(sumG / count);
                    temp[dst + 2] = (byte)(sumR / count);
                    temp[dst + 3] = 255;
                }
            }

            global::System.Buffer.BlockCopy(temp, 0, pixels, 0, pixels.Length);
        }
    }
}
