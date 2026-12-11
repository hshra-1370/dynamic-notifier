using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Extracts a balanced dark-mode palette (accent, secondary, surface tint, muted text)
/// from raw BGRA8 album artwork pixels.
/// </summary>
public static class AlbumColorExtractor
{
    private const int HueBuckets = 24;

    public static AlbumPalette ExtractFromBgra(ReadOnlySpan<byte> bgraPixels, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgraPixels.Length < width * height * 4)
        {
            return AlbumPalette.Default;
        }

        var totalPixels = width * height;
        var stride = Math.Max(1, totalPixels / 2500);

        Span<double> bucketWeight = stackalloc double[HueBuckets];
        Span<double> bucketR = stackalloc double[HueBuckets];
        Span<double> bucketG = stackalloc double[HueBuckets];
        Span<double> bucketB = stackalloc double[HueBuckets];

        double sumR = 0, sumG = 0, sumB = 0;
        var sampleCount = 0;

        for (var i = 0; i < totalPixels; i += stride)
        {
            var offset = i * 4;
            var b = bgraPixels[offset];
            var g = bgraPixels[offset + 1];
            var r = bgraPixels[offset + 2];
            var a = bgraPixels[offset + 3];
            if (a < 128)
            {
                continue;
            }

            sumR += r;
            sumG += g;
            sumB += b;
            sampleCount++;

            RgbToHsv(r, g, b, out var hue, out var sat, out var val);
            if (sat < 0.22 || val < 0.18 || val > 0.96 && sat < 0.30)
            {
                continue;
            }

            var bucket = Math.Clamp((int)(hue / 360.0 * HueBuckets), 0, HueBuckets - 1);
            var weight = sat * sat * (0.4 + 0.6 * val);
            bucketWeight[bucket] += weight;
            bucketR[bucket] += r * weight;
            bucketG[bucket] += g * weight;
            bucketB[bucket] += b * weight;
        }

        if (sampleCount == 0)
        {
            return AlbumPalette.Default;
        }

        var primaryBucket = -1;
        var primaryScore = 0.0;
        for (var i = 0; i < HueBuckets; i++)
        {
            if (bucketWeight[i] > primaryScore)
            {
                primaryScore = bucketWeight[i];
                primaryBucket = i;
            }
        }

        RgbColor accent;
        RgbColor secondary;

        if (primaryBucket >= 0 && primaryScore > 0.01)
        {
            var pr = (byte)Math.Clamp(bucketR[primaryBucket] / primaryScore, 0, 255);
            var pg = (byte)Math.Clamp(bucketG[primaryBucket] / primaryScore, 0, 255);
            var pb = (byte)Math.Clamp(bucketB[primaryBucket] / primaryScore, 0, 255);
            accent = EnsureVibrantReadableAccent(new RgbColor(pr, pg, pb));

            var secondaryBucket = -1;
            var secondaryScore = 0.0;
            for (var i = 0; i < HueBuckets; i++)
            {
                var dist = Math.Abs(i - primaryBucket);
                dist = Math.Min(dist, HueBuckets - dist);
                if (dist >= 3 && bucketWeight[i] > secondaryScore)
                {
                    secondaryScore = bucketWeight[i];
                    secondaryBucket = i;
                }
            }

            if (secondaryBucket >= 0 && secondaryScore > primaryScore * 0.20)
            {
                var sr = (byte)Math.Clamp(bucketR[secondaryBucket] / secondaryScore, 0, 255);
                var sg = (byte)Math.Clamp(bucketG[secondaryBucket] / secondaryScore, 0, 255);
                var sb = (byte)Math.Clamp(bucketB[secondaryBucket] / secondaryScore, 0, 255);
                secondary = EnsureVibrantReadableAccent(new RgbColor(sr, sg, sb));
            }
            else
            {
                secondary = ShiftHue(accent, 32);
            }
        }
        else
        {
            var avgR = (byte)Math.Clamp(sumR / sampleCount, 0, 255);
            var avgG = (byte)Math.Clamp(sumG / sampleCount, 0, 255);
            var avgB = (byte)Math.Clamp(sumB / sampleCount, 0, 255);
            accent = EnsureVibrantReadableAccent(new RgbColor(avgR, avgG, avgB));
            secondary = ShiftHue(accent, 25);
        }

        // Rich dark tint for the lyrics drawer backdrop so white lyrics stay legible.
        var surfaceTint = new RgbColor(
            (byte)Math.Clamp(12 + accent.R * 0.14, 10, 56),
            (byte)Math.Clamp(12 + accent.G * 0.14, 10, 56),
            (byte)Math.Clamp(16 + accent.B * 0.16, 12, 64));

        var mutedText = new RgbColor(
            (byte)Math.Clamp(165 + accent.R * 0.32, 160, 245),
            (byte)Math.Clamp(165 + accent.G * 0.32, 160, 245),
            (byte)Math.Clamp(175 + accent.B * 0.30, 165, 250));

        return new AlbumPalette(accent, secondary, surfaceTint, mutedText);
    }

    private static RgbColor EnsureVibrantReadableAccent(RgbColor color)
    {
        RgbToHsv(color.R, color.G, color.B, out var h, out var s, out var v);
        s = Math.Max(s, 0.45);
        v = Math.Clamp(v, 0.68, 0.96);
        return HsvToRgb(h, s, v);
    }

    private static RgbColor ShiftHue(RgbColor color, double degrees)
    {
        RgbToHsv(color.R, color.G, color.B, out var h, out var s, out var v);
        h = (h + degrees + 360.0) % 360.0;
        return HsvToRgb(h, s, Math.Clamp(v * 0.9, 0.55, 0.95));
    }

    private static void RgbToHsv(byte rByte, byte gByte, byte bByte, out double h, out double s, out double v)
    {
        var r = rByte / 255.0;
        var g = gByte / 255.0;
        var b = bByte / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        v = max;
        s = max <= 0 ? 0 : delta / max;

        if (delta <= 1e-6)
        {
            h = 0;
            return;
        }

        if (max == r)
        {
            h = 60.0 * (((g - b) / delta) % 6.0);
        }
        else if (max == g)
        {
            h = 60.0 * (((b - r) / delta) + 2.0);
        }
        else
        {
            h = 60.0 * (((r - g) / delta) + 4.0);
        }

        if (h < 0)
        {
            h += 360.0;
        }
    }

    private static RgbColor HsvToRgb(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        var m = v - c;

        var (r1, g1, b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return new RgbColor(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
    }
}
