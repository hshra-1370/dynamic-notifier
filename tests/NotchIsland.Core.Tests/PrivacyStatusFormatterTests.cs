using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using Xunit;

namespace NotchIsland.Core.Tests;

public sealed class PrivacyStatusFormatterTests
{
    [Fact]
    public void ExtractNonPackagedNames_ParseRegistryPaths()
    {
        const string key = @"C:#Program Files#Google#Chrome#Application#chrome.exe";
        Assert.Equal("chrome", PrivacyStatusFormatter.ExtractNonPackagedExeBaseName(key));
        Assert.Equal("Chrome", PrivacyStatusFormatter.ExtractNonPackagedAppName(key));
    }

    [Fact]
    public void ExtractPackagedAppName_StripsPublisherAndFamilyHash()
    {
        Assert.Equal("Camera", PrivacyStatusFormatter.ExtractPackagedAppName("Microsoft.WindowsCamera_8wekyb3d8bbwe"));
        Assert.Equal("Teams", PrivacyStatusFormatter.ExtractPackagedAppName("MSTeams_8wekyb3d8bbwe"));
        Assert.Equal("Snipping Tool", PrivacyStatusFormatter.ExtractPackagedAppName("Microsoft.ScreenSketch_8wekyb3d8bbwe"));
    }

    [Fact]
    public void PrivacyHoldTracker_HoldsRecentlyStoppedAppsForGraceWindow()
    {
        var tracker = new PrivacyHoldTracker(TimeSpan.FromSeconds(7));
        var t0 = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

        // App starts using mic & takes a brief screenshot recorded via timestamp.
        tracker.RecordActivity(PrivacyChannel.Screen, "Snipping Tool", t0);
        var res0 = tracker.Resolve(new[] { "Discord" }, Array.Empty<string>(), Array.Empty<string>(), t0);
        Assert.Equal(new[] { "Discord" }, res0.MicApps);
        Assert.Equal(new[] { "Snipping Tool" }, res0.ScreenApps);

        // Usage stops at t0 + 1s: both stay visible up to t0 + 7s.
        var res5 = tracker.Resolve(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), t0.AddSeconds(5));
        Assert.Equal(new[] { "Discord" }, res5.MicApps);
        Assert.Equal(new[] { "Snipping Tool" }, res5.ScreenApps);

        // After 7 seconds pass cleanly (>7s), both expire.
        var res8 = tracker.Resolve(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), t0.AddSeconds(7.1));
        Assert.Empty(res8.MicApps);
        Assert.Empty(res8.ScreenApps);
    }

    [Fact]
    public void FormatCompactPillLabel_CombinesSameAppChannels()
    {
        var status = new PrivacyStatusInfo(
            IsMicInUse: true,
            IsCameraInUse: true,
            IsScreenCaptureInUse: false,
            MicApps: new[] { "Discord" },
            CameraApps: new[] { "Discord" },
            ScreenApps: Array.Empty<string>(),
            CallDuration: TimeSpan.FromSeconds(15));

        Assert.Equal("Mic & Cam: Discord", PrivacyStatusFormatter.FormatCompactPillLabel(status));
        Assert.Equal("Discord", PrivacyStatusFormatter.FormatMediaPillLabel(status));
    }

    [Fact]
    public void FormatCompactPillLabel_ShowsDistinctChannelsAndMultipleApps()
    {
        var status = new PrivacyStatusInfo(
            IsMicInUse: true,
            IsCameraInUse: false,
            IsScreenCaptureInUse: true,
            MicApps: new[] { "Discord", "Telegram" },
            CameraApps: Array.Empty<string>(),
            ScreenApps: new[] { "OBS Studio" },
            CallDuration: TimeSpan.FromMinutes(2));

        Assert.Equal("Mic: Discord +1 · Screen: OBS Studio", PrivacyStatusFormatter.FormatCompactPillLabel(status));
        Assert.Equal("Discord +2", PrivacyStatusFormatter.FormatMediaPillLabel(status));
        Assert.Equal(
            $"Microphone: Discord, Telegram{Environment.NewLine}Screen: OBS Studio",
            PrivacyStatusFormatter.FormatDetailedTooltip(status));
    }

    [Fact]
    public void FormatCompactPillLabel_ReturnsEmptyWhenIdle()
    {
        Assert.Equal(string.Empty, PrivacyStatusFormatter.FormatCompactPillLabel(PrivacyStatusInfo.Idle));
        Assert.Equal(string.Empty, PrivacyStatusFormatter.FormatMediaPillLabel(PrivacyStatusInfo.Idle));
    }

    [Fact]
    public void ScreenshotHelpers_IdentifyToolsAndWindowsScreenshotNames()
    {
        Assert.True(PrivacyStatusFormatter.IsScreenshotToolProcess("SnippingTool"));
        Assert.True(PrivacyStatusFormatter.IsScreenshotToolProcess("ScreenClippingHost"));
        Assert.True(PrivacyStatusFormatter.IsScreenshotToolProcess("ShareX"));
        Assert.False(PrivacyStatusFormatter.IsScreenshotToolProcess("chrome"));

        Assert.Equal("Snipping Tool", PrivacyStatusFormatter.InferScreenshotSourceFromFileName("Screenshot 2026-12-11 175327.png"));
        Assert.Equal("Windows Screenshot", PrivacyStatusFormatter.InferScreenshotSourceFromFileName("Screenshot (21).png"));
    }
}
