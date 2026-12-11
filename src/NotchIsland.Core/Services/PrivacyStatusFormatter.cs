using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Parses Windows CapabilityAccessManager keys/process names into friendly app labels
/// and formats compact pill/tooltip privacy summaries showing which source uses mic, camera, or screen.
/// </summary>
public static class PrivacyStatusFormatter
{
    public static string ExtractNonPackagedExeBaseName(string keyName)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return string.Empty;
        }

        // Windows Registry encodes non-packaged executable paths using '#' separators.
        var lastHash = keyName.LastIndexOf('#');
        var file = lastHash >= 0 ? keyName[(lastHash + 1)..] : keyName;
        return Path.GetFileNameWithoutExtension(file);
    }

    public static string ExtractNonPackagedAppName(string keyName) =>
        FormatFriendlyAppName(ExtractNonPackagedExeBaseName(keyName));

    public static string ExtractPackagedAppName(string packageFamily)
    {
        if (string.IsNullOrWhiteSpace(packageFamily))
        {
            return string.Empty;
        }

        var underscore = packageFamily.IndexOf('_');
        var raw = underscore > 0 ? packageFamily[..underscore] : packageFamily;
        var dot = raw.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < raw.Length)
        {
            raw = raw[(dot + 1)..];
        }

        return FormatFriendlyAppName(raw);
    }

    public static string FormatFriendlyAppName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "App";
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "obs64" or "obs32" => "OBS Studio",
            "chrome" => "Chrome",
            "msedge" => "Edge",
            "firefox" => "Firefox",
            "brave" => "Brave",
            "opera" => "Opera",
            "vivaldi" => "Vivaldi",
            "discord" => "Discord",
            "telegram" => "Telegram",
            "whatsapp" or "whatsappdesktop" => "WhatsApp",
            "slack" => "Slack",
            "skype" or "skypeapp" => "Skype",
            "zoom" => "Zoom",
            "webex" or "ciscojabber" => "Webex",
            "ms-teams" or "teams" or "msteams" => "Teams",
            "snippingtool" or "screenclippinghost" or "screensketch" => "Snipping Tool",
            "sharex" => "ShareX",
            "greenshot" => "Greenshot",
            "lightshot" => "Lightshot",
            "loom" => "Loom",
            "windowscamera" => "Camera",
            "soundrecorder" => "Sound Recorder",
            "radeonsoftware" or "amdrsserv" => "AMD Software",
            "nvcontainer" => "NVIDIA",
            _ => raw.Trim()
        };
    }

    public static string FormatCompactPillLabel(PrivacyStatusInfo status)
    {
        if (!status.AnyActive)
        {
            return string.Empty;
        }

        var channels = new List<(string Label, string Apps)>(3);
        if (status.IsMicInUse)
        {
            channels.Add(("Mic", JoinCompactApps(status.MicApps, "Mic")));
        }

        if (status.IsCameraInUse)
        {
            channels.Add(("Cam", JoinCompactApps(status.CameraApps, "Camera")));
        }

        if (status.IsScreenCaptureInUse)
        {
            channels.Add(("Screen", JoinCompactApps(status.ScreenApps, "Screen")));
        }

        if (channels.Count > 1 && channels.All(c => string.Equals(c.Apps, channels[0].Apps, StringComparison.OrdinalIgnoreCase)))
        {
            var combinedChannels = string.Join(" & ", channels.Select(c => c.Label));
            return $"{combinedChannels}: {channels[0].Apps}";
        }

        return string.Join(" · ", channels.Select(c => $"{c.Label}: {c.Apps}"));
    }

    public static string FormatMediaPillLabel(PrivacyStatusInfo status)
    {
        if (!status.AnyActive)
        {
            return string.Empty;
        }

        var distinctApps = status.MicApps
            .Concat(status.CameraApps)
            .Concat(status.ScreenApps)
            .Where(static a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctApps.Count == 1)
        {
            return distinctApps[0];
        }

        if (distinctApps.Count > 1)
        {
            return $"{distinctApps[0]} +{distinctApps.Count - 1}";
        }

        return FormatCompactPillLabel(status);
    }

    public static string FormatDetailedTooltip(PrivacyStatusInfo status)
    {
        if (!status.AnyActive)
        {
            return "No active microphone, camera, or screen capture";
        }

        var lines = new List<string>(3);
        if (status.IsMicInUse)
        {
            lines.Add($"Microphone: {JoinAllApps(status.MicApps, "Active")}");
        }

        if (status.IsCameraInUse)
        {
            lines.Add($"Camera: {JoinAllApps(status.CameraApps, "Active")}");
        }

        if (status.IsScreenCaptureInUse)
        {
            lines.Add($"Screen: {JoinAllApps(status.ScreenApps, "Active")}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string JoinCompactApps(IReadOnlyList<string> apps, string fallback)
    {
        if (apps.Count == 0)
        {
            return fallback;
        }

        return apps.Count == 1
            ? apps[0]
            : $"{apps[0]} +{apps.Count - 1}";
    }

    public static bool IsScreenshotToolProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        return processName.Trim().ToLowerInvariant() switch
        {
            "snippingtool" or
            "screenclippinghost" or
            "screensketch" or
            "sharex" or
            "greenshot" or
            "lightshot" or
            "picpick" or
            "flameshot" => true,
            _ => false
        };
    }

    public static string InferScreenshotSourceFromFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Windows Screenshot";
        }

        var name = Path.GetFileName(fileName).Trim();
        // Windows 11 Snipping Tool saves "Screenshot YYYY-MM-DD HHMMSS.png", whereas Win+PrtScn saves "Screenshot (N).png".
        if (name.StartsWith("Screenshot 20", StringComparison.OrdinalIgnoreCase))
        {
            return "Snipping Tool";
        }

        return "Windows Screenshot";
    }

    private static string JoinAllApps(IReadOnlyList<string> apps, string fallback) =>
        apps.Count > 0 ? string.Join(", ", apps) : fallback;
}
