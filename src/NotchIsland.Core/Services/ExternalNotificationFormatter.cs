using System.Text.RegularExpressions;

namespace NotchIsland.Core.Services;

/// <summary>
/// Normalized notification payload extracted from an external popup overlay window.
/// </summary>
public sealed record ExternalNotificationPayload(
    string AppId,
    string AppName,
    string Title,
    string Body,
    string DedupeKey);

/// <summary>
/// Formats notification fields captured from external desktop alert popups (such as Sheed Notification).
/// </summary>
public static partial class ExternalNotificationFormatter
{
    public static ExternalNotificationPayload? Format(
        string? rawAppName,
        string? rawTitle,
        string? rawGroupedCount,
        string? rawExtraInfo1,
        string? rawExtraInfo2)
    {
        var titleText = Normalize(rawTitle);
        var extra1 = Normalize(rawExtraInfo1);
        var extra2 = Normalize(rawExtraInfo2);

        if (string.IsNullOrEmpty(titleText))
        {
            titleText = !string.IsNullOrEmpty(extra1) ? extra1 : extra2;
            if (string.IsNullOrEmpty(titleText))
            {
                return null;
            }

            if (titleText == extra1)
            {
                extra1 = string.Empty;
            }
            else
            {
                extra2 = string.Empty;
            }
        }

        var appName = Normalize(rawAppName);
        if (string.IsNullOrEmpty(appName))
        {
            appName = "آنتی‌ویروس شید";
        }

        var appId = ResolveSheedAppId(appName);

        if (int.TryParse(Normalize(rawGroupedCount), out var count) && count > 1)
        {
            titleText = $"{titleText} ({count})";
        }

        var bodyParts = new List<string>(2);
        if (!string.IsNullOrEmpty(extra1))
        {
            bodyParts.Add(extra1);
        }
        if (!string.IsNullOrEmpty(extra2) && !string.Equals(extra2, extra1, StringComparison.Ordinal))
        {
            bodyParts.Add(extra2);
        }

        var body = string.Join(" · ", bodyParts);
        var dedupeKey = $"{appId}|{titleText}|{body}";
        return new ExternalNotificationPayload(appId, appName, titleText, body, dedupeKey);
    }

    private static string ResolveSheedAppId(string appName)
    {
        if (appName.Contains("فروشگاه", StringComparison.OrdinalIgnoreCase) ||
            appName.Contains("Store", StringComparison.OrdinalIgnoreCase))
        {
            return "sheed.store";
        }

        if (appName.Contains("شید", StringComparison.OrdinalIgnoreCase) ||
            appName.Contains("Sheed", StringComparison.OrdinalIgnoreCase) ||
            appName.Contains("آنتی", StringComparison.OrdinalIgnoreCase) ||
            appName.Contains("Antivirus", StringComparison.OrdinalIgnoreCase))
        {
            return "sheed.antivirus";
        }

        return "sheed.notification";
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return WhitespaceRegex().Replace(value.Trim(), " ");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
