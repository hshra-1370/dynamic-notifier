using System.Text.RegularExpressions;
using System.Xml.Linq;
using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Parses Windows toast notification XML payloads and formats friendly app names cleanly.
/// </summary>
public static partial class ToastNotificationParser
{
    public static SystemNotificationItem ParseToast(
        long id,
        string? primaryAppId,
        string? rawPayload,
        long arrivalFileTimeUtc)
    {
        var appId = (primaryAppId ?? string.Empty).Trim();
        var appName = FormatFriendlyAppName(appId);
        var (title, body) = ExtractTitleAndBody(rawPayload);

        if (string.IsNullOrWhiteSpace(title))
        {
            title = appName;
        }

        var timestamp = ConvertFileTimeSafe(arrivalFileTimeUtc);
        return new SystemNotificationItem(id, appId, appName, title, body, timestamp);
    }

    public static (string Title, string Body) ExtractTitleAndBody(string? rawPayload)
    {
        if (string.IsNullOrWhiteSpace(rawPayload))
        {
            return (string.Empty, string.Empty);
        }

        var xmlText = rawPayload.Trim('\0', ' ', '\t', '\r', '\n');
        var xmlStart = xmlText.IndexOf('<');
        if (xmlStart > 0)
        {
            xmlText = xmlText[xmlStart..];
        }

        var lines = new List<string>();
        try
        {
            var doc = XDocument.Parse(xmlText, LoadOptions.None);
            foreach (var elem in doc.Descendants())
            {
                if (!elem.Name.LocalName.Equals("text", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var placement = elem.Attribute("placement")?.Value;
                if (string.Equals(placement, "attribution", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var val = NormalizeWhitespace(elem.Value);
                if (!string.IsNullOrWhiteSpace(val))
                {
                    lines.Add(val);
                }
            }
        }
        catch
        {
            foreach (Match match in TextTagRegex().Matches(xmlText))
            {
                var decoded = System.Net.WebUtility.HtmlDecode(match.Groups[1].Value);
                var val = NormalizeWhitespace(decoded);
                if (!string.IsNullOrWhiteSpace(val))
                {
                    lines.Add(val);
                }
            }

            if (lines.Count == 0)
            {
                foreach (Match match in OpenTextTagRegex().Matches(xmlText))
                {
                    var decoded = System.Net.WebUtility.HtmlDecode(match.Groups[1].Value);
                    var val = NormalizeWhitespace(decoded);
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        lines.Add(val);
                    }
                }
            }
        }

        if (lines.Count == 0)
        {
            return (string.Empty, string.Empty);
        }

        var title = lines[0];
        var body = lines.Count > 1 ? string.Join(" · ", lines.Skip(1)) : string.Empty;
        return (title, body);
    }

    public static string FormatFriendlyAppName(string? primaryAppId)
    {
        if (string.IsNullOrWhiteSpace(primaryAppId))
        {
            return "Notification";
        }

        var raw = primaryAppId.Trim();

        // Strip trailing UWP package family / App suffix after '!'
        var bangIdx = raw.IndexOf('!');
        if (bangIdx > 0)
        {
            var appPart = raw[(bangIdx + 1)..];
            raw = raw[..bangIdx];
            if (!appPart.Equals("App", StringComparison.OrdinalIgnoreCase) &&
                !appPart.Equals("Application", StringComparison.OrdinalIgnoreCase) &&
                !appPart.Contains('{') &&
                appPart.Length >= 3)
            {
                raw = appPart;
            }
        }

        // Remove package publisher hash (e.g. _8wekyb3d8bbwe)
        var underscoreIdx = raw.LastIndexOf('_');
        if (underscoreIdx > 0 && raw.Length - underscoreIdx is >= 10 and <= 16)
        {
            raw = raw[..underscoreIdx];
        }

        // If full exe path, get filename without extension
        if (raw.Contains('\\') || raw.Contains('/'))
        {
            var fileName = Path.GetFileNameWithoutExtension(raw);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                raw = fileName;
            }
        }

        var lower = raw.ToLowerInvariant();
        if (lower.Contains("whatsapp")) return "WhatsApp";
        if (lower.Contains("telegram")) return "Telegram";
        if (lower.Contains("discord")) return "Discord";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge") || lower.Contains("microsoftedge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("outlook")) return "Outlook";
        if (lower.Contains("teams")) return "Teams";
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("slack")) return "Slack";
        if (lower.Contains("code") && lower.Contains("visual")) return "VS Code";
        if (lower.Contains("systemtoast"))
        {
            var parts = raw.Split('.', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[^1] : "Windows";
        }

        // Split dotted/prefix namespaces (e.g., 5319275A.WhatsAppDesktop, Microsoft.Todos)
        var dotParts = raw.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var candidate = dotParts.Length > 1 ? dotParts[^1] : raw;
        if (candidate.Equals("EXE", StringComparison.OrdinalIgnoreCase) || int.TryParse(candidate, out _))
        {
            candidate = dotParts.Length > 2 ? dotParts[^2] : raw;
        }

        candidate = candidate.Replace("Desktop", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return "Notification";
        }

        return char.ToUpperInvariant(candidate[0]) + candidate[1..];
    }

    public static DateTimeOffset ConvertFileTimeSafe(long fileTimeUtc)
    {
        if (fileTimeUtc <= 0)
        {
            return DateTimeOffset.Now;
        }

        try
        {
            return DateTimeOffset.FromFileTime(fileTimeUtc).ToLocalTime();
        }
        catch
        {
            return DateTimeOffset.Now;
        }
    }

    private static string NormalizeWhitespace(string input) =>
        WhitespaceRegex().Replace(input.Trim(), " ");

    [GeneratedRegex(@"<text[^>]*>(.*?)</text>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TextTagRegex();

    [GeneratedRegex(@"<text[^>]*>([^<]+)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex OpenTextTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
