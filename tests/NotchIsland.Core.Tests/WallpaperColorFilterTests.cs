using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class WallpaperColorFilterTests
{
    [Fact]
    public void BuildMatrix_DefaultSettings_ProducesIdentityMatrix()
    {
        Assert.True(WallpaperColorFilter.IsIdentity(false, 100, 100, 100, 100));

        var m = WallpaperColorFilter.BuildMatrix(false, 100, 100, 100, 100);
        Assert.Equal(1f, m.M11, 3);
        Assert.Equal(0f, m.M12, 3);
        Assert.Equal(0f, m.M13, 3);
        Assert.Equal(0f, m.M21, 3);
        Assert.Equal(1f, m.M22, 3);
        Assert.Equal(0f, m.M23, 3);
        Assert.Equal(0f, m.M31, 3);
        Assert.Equal(0f, m.M32, 3);
        Assert.Equal(1f, m.M33, 3);
    }

    [Fact]
    public void BuildMatrix_GrayscaleMode_OutputsLuminanceUniformlyAcrossRgb()
    {
        Assert.False(WallpaperColorFilter.IsIdentity(true, 100, 100, 100, 100));

        var m = WallpaperColorFilter.BuildMatrix(true, 100, 100, 100, 100);
        // Pure red input (1, 0, 0) yields equal BT.709 luminance on R, G, B.
        Assert.Equal(0.2126f, m.M11, 3);
        Assert.Equal(0.2126f, m.M12, 3);
        Assert.Equal(0.2126f, m.M13, 3);
        // Pure green input (0, 1, 0) yields equal BT.709 luminance on R, G, B.
        Assert.Equal(0.7152f, m.M21, 3);
        Assert.Equal(0.7152f, m.M22, 3);
        Assert.Equal(0.7152f, m.M23, 3);
    }

    [Fact]
    public void BuildMatrix_ChannelGains_ScaleIndependentChannels()
    {
        var m = WallpaperColorFilter.BuildMatrix(false, 100, 150, 50, 0);
        Assert.Equal(1.5f, m.M11, 3);
        Assert.Equal(0.5f, m.M22, 3);
        Assert.Equal(0.0f, m.M33, 3);
    }

    [Fact]
    public void IslandSettings_Clone_PreservesWallpaperColorSettings()
    {
        var original = new IslandSettings
        {
            WallpaperGrayscale = true,
            WallpaperHueDegrees = 125,
            WallpaperSaturationPercent = 35,
            WallpaperBrightnessPercent = 115,
            WallpaperContrastPercent = 130,
            WallpaperRedPercent = 140,
            WallpaperGreenPercent = 85,
            WallpaperBluePercent = 60
        };

        var copy = original.Clone();
        Assert.True(copy.WallpaperGrayscale);
        Assert.Equal(125, copy.WallpaperHueDegrees);
        Assert.Equal(35, copy.WallpaperSaturationPercent);
        Assert.Equal(115, copy.WallpaperBrightnessPercent);
        Assert.Equal(130, copy.WallpaperContrastPercent);
        Assert.Equal(140, copy.WallpaperRedPercent);
        Assert.Equal(85, copy.WallpaperGreenPercent);
        Assert.Equal(60, copy.WallpaperBluePercent);
    }

    [Fact]
    public void BuildMatrix_HueRotation120Degrees_ShiftsRedTowardGreenAndPreservesGray()
    {
        Assert.False(WallpaperColorFilter.IsIdentity(false, 100, 100, 100, 100, hueDegrees: 120));

        var m = WallpaperColorFilter.BuildMatrix(false, 100, 100, 100, 100, hueDegrees: 120);
        // Input pure Red (1, 0, 0) yields row 0: should shift green component strongly positive.
        Assert.True(m.M12 > m.M11);
        Assert.True(m.M12 > 0.35f);

        // Input neutral gray (0.5, 0.5, 0.5) must stay neutral (0.5, 0.5, 0.5).
        var rOut = 0.5f * m.M11 + 0.5f * m.M21 + 0.5f * m.M31 + m.M51;
        var gOut = 0.5f * m.M12 + 0.5f * m.M22 + 0.5f * m.M32 + m.M52;
        var bOut = 0.5f * m.M13 + 0.5f * m.M23 + 0.5f * m.M33 + m.M53;
        Assert.Equal(0.5f, rOut, 2);
        Assert.Equal(0.5f, gOut, 2);
        Assert.Equal(0.5f, bOut, 2);
    }

    [Fact]
    public void BuildMatrix_BrightnessAndContrast_ProduceExpectedScaleAndOffset()
    {
        var brightHalf = WallpaperColorFilter.BuildMatrix(false, 100, 100, 100, 100, brightnessPercent: 50, contrastPercent: 100);
        Assert.Equal(0.5f, brightHalf.M11, 3);
        Assert.Equal(0f, brightHalf.M51, 3);

        var contrastHigh = WallpaperColorFilter.BuildMatrix(false, 100, 100, 100, 100, brightnessPercent: 100, contrastPercent: 150);
        Assert.Equal(1.5f, contrastHigh.M11, 3);
        Assert.Equal(-0.25f, contrastHigh.M51, 3);
    }
}
