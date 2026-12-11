using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class AlbumColorExtractorTests
{
    [Fact]
    public void ExtractFromBgra_EmptyBuffer_ReturnsDefaultPalette()
    {
        var palette = AlbumColorExtractor.ExtractFromBgra(ReadOnlySpan<byte>.Empty, 0, 0);
        Assert.Equal(AlbumPalette.Default, palette);
    }

    [Fact]
    public void ExtractFromBgra_VibrantPinkImage_PicksPinkAccentAndDarkSurface()
    {
        const int w = 16;
        const int h = 16;
        var buffer = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            // BGRA for vivid pink (#F43F8C)
            buffer[i * 4] = 0x8C;
            buffer[i * 4 + 1] = 0x3F;
            buffer[i * 4 + 2] = 0xF4;
            buffer[i * 4 + 3] = 0xFF;
        }

        var palette = AlbumColorExtractor.ExtractFromBgra(buffer, w, h);

        Assert.True(palette.Accent.R > palette.Accent.G);
        Assert.True(palette.Accent.R > 180);
        Assert.True(palette.SurfaceTint.R < 65);
        Assert.True(palette.SurfaceTint.G < 65);
        Assert.True(palette.SurfaceTint.B < 70);
    }
}
