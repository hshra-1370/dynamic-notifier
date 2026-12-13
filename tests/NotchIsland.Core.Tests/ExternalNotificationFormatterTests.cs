using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class ExternalNotificationFormatterTests
{
    [Fact]
    public void FormatsSheedThreatNotificationWithGroupCountAndDetails()
    {
        var payload = ExternalNotificationFormatter.Format(
            rawAppName: "آنتی‌ویروس شید",
            rawTitle: "آلودگی یافت شد!",
            rawGroupedCount: "4",
            rawExtraInfo1: "Trojan.Win32.Generic",
            rawExtraInfo2: @"C:\Users\Hossein\Downloads\sample.exe");

        Assert.NotNull(payload);
        Assert.Equal("sheed.antivirus", payload!.AppId);
        Assert.Equal("آنتی‌ویروس شید", payload.AppName);
        Assert.Equal("آلودگی یافت شد! (4)", payload.Title);
        Assert.Equal(@"Trojan.Win32.Generic · C:\Users\Hossein\Downloads\sample.exe", payload.Body);
    }

    [Fact]
    public void IgnoresSingleCountAndDuplicateExtraInfoAndFallsBackAppName()
    {
        var payload = ExternalNotificationFormatter.Format(
            rawAppName: "",
            rawTitle: "  فایل اجرایی   مسدود شد. ",
            rawGroupedCount: "1",
            rawExtraInfo1: @"C:\Temp\app.exe",
            rawExtraInfo2: @"C:\Temp\app.exe");

        Assert.NotNull(payload);
        Assert.Equal("sheed.antivirus", payload!.AppId);
        Assert.Equal("آنتی‌ویروس شید", payload.AppName);
        Assert.Equal("فایل اجرایی مسدود شد.", payload.Title);
        Assert.Equal(@"C:\Temp\app.exe", payload.Body);
    }

    [Fact]
    public void ReturnsNullWhenNoMessageOrExtraTextPresent()
    {
        var payload = ExternalNotificationFormatter.Format("آنتی‌ویروس شید", "  ", "2", "", null);
        Assert.Null(payload);
    }
}
