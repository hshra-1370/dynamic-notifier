using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class ToastNotificationParserTests
{
    [Fact]
    public void ParseToast_ExtractsTitleBodyAndFriendlyAppName()
    {
        const string xml = """
            <toast>
              <visual>
                <binding template="ToastGeneric">
                  <text>Alex Morgan</text>
                  <text>Build #412 completed cleanly</text>
                  <text>0 warnings</text>
                  <text placement="attribution">Desktop Client</text>
                </binding>
              </visual>
            </toast>
            """;

        var item = ToastNotificationParser.ParseToast(
            42,
            "Telegram.TelegramDesktop_t5x78a9!Telegram",
            xml,
            DateTimeOffset.UtcNow.ToFileTime());

        Assert.Equal(42, item.Id);
        Assert.Equal("Telegram", item.AppName);
        Assert.Equal("Alex Morgan", item.Title);
        Assert.Equal("Build #412 completed cleanly · 0 warnings", item.Body);
    }

    [Fact]
    public void FormatFriendlyAppName_HandlesPathsAndAumids()
    {
        Assert.Equal("WhatsApp", ToastNotificationParser.FormatFriendlyAppName("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"));
        Assert.Equal("Chrome", ToastNotificationParser.FormatFriendlyAppName(@"C:\Program Files\Google\Chrome\Application\chrome.exe"));
        Assert.Equal("Outlook", ToastNotificationParser.FormatFriendlyAppName("Microsoft.Office.OUTLOOK.EXE.15"));
        Assert.Equal("Bluetooth", ToastNotificationParser.FormatFriendlyAppName("Windows.SystemToast.Bluetooth"));
    }

    [Fact]
    public void ParseToast_HandlesNullTerminatedOrMalformedPayloadGracefully()
    {
        var item = ToastNotificationParser.ParseToast(
            9,
            "Discord",
            "<toast><visual><binding><text>Server Ping\0\0",
            0);

        Assert.Equal("Discord", item.AppName);
        Assert.Equal("Server Ping", item.Title);
        Assert.Equal(string.Empty, item.Body);
    }
}
