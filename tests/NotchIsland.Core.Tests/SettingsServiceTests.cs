using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsFile;

    public SettingsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotchIslandTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsFile = Path.Combine(_tempDir, "settings.json");
    }

    [Fact]
    public void Update_PersistsToDiskAndRaisesEvent()
    {
        var service = new SettingsService(_settingsFile);
        IslandSettings? observed = null;
        service.SettingsChanged += (_, s) => observed = s;

        service.Update(s =>
        {
            s.Shape = IslandShape.Notch;
            s.IslandTopOffsetDip = 24;
            s.Theme = IslandTheme.PureBlack;
            s.GlassOpacityPercent = 12;
            s.GlassBlurPercent = 25;
            s.ScalePercent = 115;
            s.SaveClipboardHistory = false;
            s.ShowSystemFlyouts = false;
            s.ShowPrivacyDots = false;
            s.ShowQuickControlsBrightness = false;
            s.ShowQuickControlsPowerModes = false;
            s.SuppressNativeVolumeFlyout = true;
            s.RedirectExternalNotificationPopups = false;
            s.ShowOnlyOnDesktop = false;
            s.TopEdgeRevealSeconds = 18;
            s.FontFamily = "Cascadia Mono";
            s.FontSize = 16.5;
            s.AnimationSpeedMultiplier = 1.6;
            s.EnableVideoWallpaper = true;
            s.VideoWallpaperPath = @"C:\Videos\loop_hdr.mp4";
            s.MuteVideoWallpaper = false;
            s.Hotkeys[HotkeyAction.ToggleIsland] = "Ctrl+Shift+N";
        });

        Assert.NotNull(observed);
        Assert.Equal(IslandShape.Notch, observed!.Shape);
        Assert.Equal(IslandTheme.PureBlack, observed.Theme);

        var reloaded = new SettingsService(_settingsFile).Current;
        Assert.Equal(IslandShape.Notch, reloaded.Shape);
        Assert.Equal(24, reloaded.IslandTopOffsetDip);
        Assert.Equal(IslandTheme.PureBlack, reloaded.Theme);
        Assert.Equal(12, reloaded.GlassOpacityPercent);
        Assert.Equal(25, reloaded.GlassBlurPercent);
        Assert.Equal(115, reloaded.ScalePercent);
        Assert.False(reloaded.SaveClipboardHistory);
        Assert.False(reloaded.ShowSystemFlyouts);
        Assert.False(reloaded.ShowPrivacyDots);
        Assert.False(reloaded.ShowQuickControlsBrightness);
        Assert.False(reloaded.ShowQuickControlsPowerModes);
        Assert.True(reloaded.SuppressNativeVolumeFlyout);
        Assert.False(reloaded.RedirectExternalNotificationPopups);
        Assert.False(reloaded.ShowOnlyOnDesktop);
        Assert.Equal(18, reloaded.TopEdgeRevealSeconds);
        Assert.Equal("Cascadia Mono", reloaded.FontFamily);
        Assert.Equal(16.5, reloaded.FontSize);
        Assert.Equal(1.6, reloaded.AnimationSpeedMultiplier);
        Assert.True(reloaded.EnableVideoWallpaper);
        Assert.Equal(@"C:\Videos\loop_hdr.mp4", reloaded.VideoWallpaperPath);
        Assert.False(reloaded.MuteVideoWallpaper);
        Assert.Equal("Ctrl+Shift+N", reloaded.Hotkeys[HotkeyAction.ToggleIsland]);
        Assert.Equal(6, reloaded.Hotkeys.Count);
    }

    [Fact]
    public void EnsureDefaults_FallsBackAndClampsTypographySettings()
    {
        var service = new SettingsService(_settingsFile);
        service.Update(s =>
        {
            s.FontFamily = "   ";
            s.FontSize = 99;
        });

        Assert.Equal(IslandSettings.DefaultFontFamily, service.Current.FontFamily);
        Assert.Equal(24.0, service.Current.FontSize);

        service.Update(s => s.FontSize = 0);
        Assert.Equal(IslandSettings.DefaultFontSize, service.Current.FontSize);

        service.Update(s => s.FontSize = 4);
        Assert.Equal(10.0, service.Current.FontSize);

        service.Update(s => s.AnimationSpeedMultiplier = 0);
        Assert.Equal(IslandSettings.DefaultAnimationSpeedMultiplier, service.Current.AnimationSpeedMultiplier);

        service.Update(s => s.AnimationSpeedMultiplier = 9.0);
        Assert.Equal(2.5, service.Current.AnimationSpeedMultiplier);

        service.Update(s => s.AnimationSpeedMultiplier = 0.1);
        Assert.Equal(0.4, service.Current.AnimationSpeedMultiplier);

        service.Update(s => s.IslandTopOffsetDip = 0);
        Assert.Equal(0.0, service.Current.IslandTopOffsetDip);

        service.Update(s => s.IslandTopOffsetDip = -8);
        Assert.Equal(0.0, service.Current.IslandTopOffsetDip);

        service.Update(s => s.IslandTopOffsetDip = 120);
        Assert.Equal(60.0, service.Current.IslandTopOffsetDip);

        service.Update(s => s.IslandTopOffsetDip = double.NaN);
        Assert.Equal(IslandSettings.DefaultIslandTopOffsetDip, service.Current.IslandTopOffsetDip);

        service.Update(s => s.WallpaperHueDegrees = 300);
        Assert.Equal(180.0, service.Current.WallpaperHueDegrees);

        service.Update(s => s.WallpaperHueDegrees = -250);
        Assert.Equal(-180.0, service.Current.WallpaperHueDegrees);

        service.Update(s => s.WallpaperBrightnessPercent = 999);
        Assert.Equal(200.0, service.Current.WallpaperBrightnessPercent);

        service.Update(s => s.WallpaperContrastPercent = -10);
        Assert.Equal(0.0, service.Current.WallpaperContrastPercent);
    }

    [Fact]
    public void LoadFromDisk_LegacySchemaWithoutVersionUpgradesVolumeAndNotificationDefaults()
    {
        File.WriteAllText(_settingsFile, """
            {
              "Shape": "Island",
              "Theme": "LiquidGlass",
              "SuppressNativeVolumeFlyout": false,
              "ShowOnlyOnDesktop": true,
              "TopEdgeRevealSeconds": 5
            }
            """);

        var service = new SettingsService(_settingsFile);
        Assert.Equal(1, service.Current.SettingsSchemaVersion);
        Assert.True(service.Current.SuppressNativeVolumeFlyout);
        Assert.True(service.Current.ShowSystemNotifications);
        Assert.True(service.Current.SuppressDefaultNotificationBanners);
        Assert.Equal(5, service.Current.TopEdgeRevealSeconds);
    }

    [Fact]
    public void LoadFromDisk_LegacyPauseWallpaperProperty_IsIgnoredCleanly()
    {
        File.WriteAllText(_settingsFile, """
            {
              "SettingsSchemaVersion": 1,
              "EnableVideoWallpaper": true,
              "VideoWallpaperPath": "C:\\Videos\\loop_hdr.mp4",
              "PauseWallpaperWhenCovered": true
            }
            """);

        var service = new SettingsService(_settingsFile);
        Assert.True(service.Current.EnableVideoWallpaper);
        Assert.Equal(@"C:\Videos\loop_hdr.mp4", service.Current.VideoWallpaperPath);
        Assert.True(service.Current.RedirectExternalNotificationPopups);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }
}
