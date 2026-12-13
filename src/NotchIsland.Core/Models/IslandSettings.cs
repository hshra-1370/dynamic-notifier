using System.Text.Json.Serialization;

namespace NotchIsland.Core.Models;

/// <summary>
/// Controls whether the Dynamic Island sits flush at the top edge (Notch) or floats below it (Island).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IslandShape
{
    Island = 0,
    Notch = 1
}

/// <summary>
/// Visual surface style for the island shell.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IslandTheme
{
    LiquidGlass = 0,
    PureBlack = 1
}

/// <summary>
/// Persisted user preferences for NotchIsland.
/// </summary>
public sealed class IslandSettings
{
    public const string DefaultFontFamily = "Segoe UI Variable";
    public const double DefaultFontSize = 13.5;
    public const double DefaultAnimationSpeedMultiplier = 1.0;
    public const double DefaultIslandTopOffsetDip = 10.0;

    public IslandShape Shape { get; set; } = IslandShape.Island;
    public double IslandTopOffsetDip { get; set; } = DefaultIslandTopOffsetDip;
    public IslandTheme Theme { get; set; } = IslandTheme.LiquidGlass;
    public double GlassOpacityPercent { get; set; } = 18.0;
    public double GlassBlurPercent { get; set; } = 40.0;
    public string FontFamily { get; set; } = DefaultFontFamily;
    public double FontSize { get; set; } = DefaultFontSize;
    public bool ExpandOnHover { get; set; } = true;
    public int HoverOpenDelayMs { get; set; } = 160;
    public int HoverCloseDelayMs { get; set; } = 320;
    public double AnimationSpeedMultiplier { get; set; } = DefaultAnimationSpeedMultiplier;
    public bool ShowLyricsByDefault { get; set; } = false;
    public bool HideWhenFullscreen { get; set; } = false;
    public bool ShowOnlyOnDesktop { get; set; } = true;
    public int TopEdgeRevealSeconds { get; set; } = 10;
    public double ScalePercent { get; set; } = 100.0;
    public bool SaveClipboardHistory { get; set; } = true;
    public int MaxClipboardItems { get; set; } = 80;
    public bool ShowSystemFlyouts { get; set; } = true;
    public bool ShowPrivacyDots { get; set; } = true;
    public bool ShowQuickControlsBrightness { get; set; } = true;
    public bool ShowQuickControlsPowerModes { get; set; } = true;
    public int SettingsSchemaVersion { get; set; } = 1;
    public bool SuppressNativeVolumeFlyout { get; set; } = true;
    public bool ShowSystemNotifications { get; set; } = true;
    public bool SuppressDefaultNotificationBanners { get; set; } = true;
    public bool RedirectExternalNotificationPopups { get; set; } = true;
    public bool EnableLocalServer { get; set; } = true;
    public int LocalServerPort { get; set; } = 17420;
    public bool MonitorAiAgents { get; set; } = true;
    public bool EnableVideoWallpaper { get; set; } = false;
    public string VideoWallpaperPath { get; set; } = string.Empty;
    public bool MuteVideoWallpaper { get; set; } = true;
    public bool WallpaperGrayscale { get; set; } = false;
    public double WallpaperHueDegrees { get; set; } = 0.0;
    public double WallpaperSaturationPercent { get; set; } = 100.0;
    public double WallpaperBrightnessPercent { get; set; } = 100.0;
    public double WallpaperContrastPercent { get; set; } = 100.0;
    public double WallpaperRedPercent { get; set; } = 100.0;
    public double WallpaperGreenPercent { get; set; } = 100.0;
    public double WallpaperBluePercent { get; set; } = 100.0;

    /// <summary>
    /// Map of action -> human-readable shortcut string (e.g. "Ctrl+Alt+N").
    /// </summary>
    public Dictionary<HotkeyAction, string> Hotkeys { get; set; } = HotkeyDefaults.CreateDefaultMap();

    public IslandSettings Clone()
    {
        return new IslandSettings
        {
            Shape = Shape,
            IslandTopOffsetDip = IslandTopOffsetDip,
            Theme = Theme,
            GlassOpacityPercent = GlassOpacityPercent,
            GlassBlurPercent = GlassBlurPercent,
            FontFamily = FontFamily,
            FontSize = FontSize,
            ExpandOnHover = ExpandOnHover,
            HoverOpenDelayMs = HoverOpenDelayMs,
            HoverCloseDelayMs = HoverCloseDelayMs,
            AnimationSpeedMultiplier = AnimationSpeedMultiplier,
            ShowLyricsByDefault = ShowLyricsByDefault,
            HideWhenFullscreen = HideWhenFullscreen,
            ShowOnlyOnDesktop = ShowOnlyOnDesktop,
            TopEdgeRevealSeconds = TopEdgeRevealSeconds,
            ScalePercent = ScalePercent,
            SaveClipboardHistory = SaveClipboardHistory,
            MaxClipboardItems = MaxClipboardItems,
            ShowSystemFlyouts = ShowSystemFlyouts,
            ShowPrivacyDots = ShowPrivacyDots,
            ShowQuickControlsBrightness = ShowQuickControlsBrightness,
            ShowQuickControlsPowerModes = ShowQuickControlsPowerModes,
            SettingsSchemaVersion = SettingsSchemaVersion,
            SuppressNativeVolumeFlyout = SuppressNativeVolumeFlyout,
            ShowSystemNotifications = ShowSystemNotifications,
            SuppressDefaultNotificationBanners = SuppressDefaultNotificationBanners,
            RedirectExternalNotificationPopups = RedirectExternalNotificationPopups,
            EnableLocalServer = EnableLocalServer,
            LocalServerPort = LocalServerPort,
            MonitorAiAgents = MonitorAiAgents,
            EnableVideoWallpaper = EnableVideoWallpaper,
            VideoWallpaperPath = VideoWallpaperPath,
            MuteVideoWallpaper = MuteVideoWallpaper,
            WallpaperGrayscale = WallpaperGrayscale,
            WallpaperHueDegrees = WallpaperHueDegrees,
            WallpaperSaturationPercent = WallpaperSaturationPercent,
            WallpaperBrightnessPercent = WallpaperBrightnessPercent,
            WallpaperContrastPercent = WallpaperContrastPercent,
            WallpaperRedPercent = WallpaperRedPercent,
            WallpaperGreenPercent = WallpaperGreenPercent,
            WallpaperBluePercent = WallpaperBluePercent,
            Hotkeys = new Dictionary<HotkeyAction, string>(Hotkeys)
        };
    }
}
