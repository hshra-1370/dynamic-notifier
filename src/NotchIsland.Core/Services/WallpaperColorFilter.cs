namespace NotchIsland.Core.Services;

/// <summary>
/// Computes a 5x4 D2D/Win2D color-matrix transform from hue rotation (-180..180 deg),
/// saturation (0% = grayscale), contrast/brightness, and R/G/B channel gains.
/// </summary>
public static class WallpaperColorFilter
{
    private const double LumR = 0.2126;
    private const double LumG = 0.7152;
    private const double LumB = 0.0722;

    public readonly record struct ColorMatrixValues(
        float M11, float M12, float M13,
        float M21, float M22, float M23,
        float M31, float M32, float M33,
        float M51 = 0f, float M52 = 0f, float M53 = 0f);

    public static bool IsIdentity(
        bool grayscale,
        double saturationPercent,
        double redPercent,
        double greenPercent,
        double bluePercent,
        double hueDegrees = 0.0,
        double brightnessPercent = 100.0,
        double contrastPercent = 100.0)
    {
        var effSat = grayscale ? 0.0 : Math.Clamp(saturationPercent, 0.0, 200.0);
        var wrappedHue = WrapHueDegrees(hueDegrees);
        return Math.Abs(wrappedHue) < 0.25 &&
               Math.Abs(effSat - 100.0) < 0.25 &&
               Math.Abs(Math.Clamp(brightnessPercent, 0.0, 200.0) - 100.0) < 0.25 &&
               Math.Abs(Math.Clamp(contrastPercent, 0.0, 200.0) - 100.0) < 0.25 &&
               Math.Abs(Math.Clamp(redPercent, 0.0, 200.0) - 100.0) < 0.25 &&
               Math.Abs(Math.Clamp(greenPercent, 0.0, 200.0) - 100.0) < 0.25 &&
               Math.Abs(Math.Clamp(bluePercent, 0.0, 200.0) - 100.0) < 0.25;
    }

    public static ColorMatrixValues BuildMatrix(
        bool grayscale,
        double saturationPercent,
        double redPercent,
        double greenPercent,
        double bluePercent,
        double hueDegrees = 0.0,
        double brightnessPercent = 100.0,
        double contrastPercent = 100.0)
    {
        var s = (grayscale ? 0.0 : Math.Clamp(saturationPercent, 0.0, 200.0)) / 100.0;
        var rg = Math.Clamp(redPercent, 0.0, 200.0) / 100.0;
        var gg = Math.Clamp(greenPercent, 0.0, 200.0) / 100.0;
        var bg = Math.Clamp(bluePercent, 0.0, 200.0) / 100.0;
        var bright = Math.Clamp(brightnessPercent, 0.0, 200.0) / 100.0;
        var contrast = Math.Clamp(contrastPercent, 0.0, 200.0) / 100.0;

        // 1. Hue rotation (W3C SVG / Direct2D luminance-preserving matrix, transposed for row vectors)
        var rad = WrapHueDegrees(hueDegrees) * (Math.PI / 180.0);
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);

        var h11 = 0.213 + 0.787 * cos - 0.213 * sin;
        var h12 = 0.213 - 0.213 * cos + 0.143 * sin;
        var h13 = 0.213 - 0.213 * cos - 0.787 * sin;

        var h21 = 0.715 - 0.715 * cos - 0.715 * sin;
        var h22 = 0.715 + 0.285 * cos + 0.140 * sin;
        var h23 = 0.715 - 0.715 * cos + 0.715 * sin;

        var h31 = 0.072 - 0.072 * cos + 0.928 * sin;
        var h32 = 0.072 - 0.072 * cos - 0.283 * sin;
        var h33 = 0.072 + 0.928 * cos + 0.072 * sin;

        // 2. Saturation / grayscale matrix (BT.709 luminance)
        var inv = 1.0 - s;
        var s11 = LumR * inv + s;
        var s12 = LumR * inv;
        var s13 = LumR * inv;
        var s21 = LumG * inv;
        var s22 = LumG * inv + s;
        var s23 = LumG * inv;
        var s31 = LumB * inv;
        var s32 = LumB * inv;
        var s33 = LumB * inv + s;

        // Combine Hue * Saturation (row-vector order)
        var m11 = h11 * s11 + h12 * s21 + h13 * s31;
        var m12 = h11 * s12 + h12 * s22 + h13 * s32;
        var m13 = h11 * s13 + h12 * s23 + h13 * s33;

        var m21 = h21 * s11 + h22 * s21 + h23 * s31;
        var m22 = h21 * s12 + h22 * s22 + h23 * s32;
        var m23 = h21 * s13 + h22 * s23 + h23 * s33;

        var m31 = h31 * s11 + h32 * s21 + h33 * s31;
        var m32 = h31 * s12 + h32 * s22 + h33 * s32;
        var m33 = h31 * s13 + h32 * s23 + h33 * s33;

        // 3. Apply per-channel R/G/B gains + contrast + brightness multiplier
        var cb = contrast * bright;
        var rScale = rg * cb;
        var gScale = gg * cb;
        var bScale = bg * cb;
        var offset = (float)(0.5 * bright * (1.0 - contrast));

        return new ColorMatrixValues(
            M11: (float)(m11 * rScale),
            M12: (float)(m12 * gScale),
            M13: (float)(m13 * bScale),
            M21: (float)(m21 * rScale),
            M22: (float)(m22 * gScale),
            M23: (float)(m23 * bScale),
            M31: (float)(m31 * rScale),
            M32: (float)(m32 * gScale),
            M33: (float)(m33 * bScale),
            M51: offset,
            M52: offset,
            M53: offset);
    }

    private static double WrapHueDegrees(double degrees)
    {
        if (double.IsNaN(degrees) || double.IsInfinity(degrees))
        {
            return 0.0;
        }

        var wrapped = ((degrees + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
        return Math.Abs(wrapped - (-180.0)) < 1e-6 && degrees > 0 ? 180.0 : wrapped;
    }
}
