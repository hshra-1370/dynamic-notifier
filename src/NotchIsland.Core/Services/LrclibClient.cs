using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Fetches and parses synchronized and plain lyrics from LRCLIB (https://lrclib.net).
/// </summary>
public sealed partial class LrclibClient
{
    private const string BaseUrl = "https://lrclib.net";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, LyricsResult> _cache = new();

    public LrclibClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("DynamicNotifier/1.2.0 (Windows Dynamic Island)");
        }
    }

    public async Task<LyricsResult> GetLyricsAsync(MediaTrackInfo track, CancellationToken cancellationToken = default)
    {
        if (!track.HasTrack)
        {
            return LyricsResult.Empty(string.Empty);
        }

        if (_cache.TryGetValue(track.CacheKey, out var cached))
        {
            return cached;
        }

        var cleanedTitle = CleanTitle(track.Title);
        var cleanedArtist = CleanArtist(track.Artist);

        var record = await TryGetExactAsync(cleanedArtist, cleanedTitle, track.AlbumTitle, track.Duration, cancellationToken)
            ?? await TrySearchBestAsync(cleanedArtist, cleanedTitle, track.Duration, cancellationToken);

        var result = record is null
            ? LyricsResult.Empty(track.CacheKey)
            : ToLyricsResult(track.CacheKey, record);

        _cache.TryAdd(track.CacheKey, result);
        return result;
    }

    public static IReadOnlyList<LyricLine> ParseSyncedLrc(string? lrcContent)
    {
        if (string.IsNullOrWhiteSpace(lrcContent))
        {
            return Array.Empty<LyricLine>();
        }

        var lines = new List<LyricLine>();
        var offsetMs = 0;

        using var reader = new StringReader(lrcContent);
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var offsetMatch = OffsetTagRegex().Match(line);
            if (offsetMatch.Success && int.TryParse(offsetMatch.Groups[1].Value, out var parsedOffset))
            {
                offsetMs = parsedOffset;
                continue;
            }

            var matches = TimestampRegex().Matches(line);
            if (matches.Count == 0)
            {
                continue;
            }

            var lastMatch = matches[^1];
            var text = line[(lastMatch.Index + lastMatch.Length)..].Trim();

            foreach (Match match in matches)
            {
                if (!int.TryParse(match.Groups[1].Value, out var minutes) ||
                    !int.TryParse(match.Groups[2].Value, out var seconds))
                {
                    continue;
                }

                var fracRaw = match.Groups[3].Value;
                var millis = fracRaw.Length switch
                {
                    0 => 0,
                    1 => int.Parse(fracRaw) * 100,
                    2 => int.Parse(fracRaw) * 10,
                    _ => int.Parse(fracRaw[..3])
                };

                var ts = TimeSpan.FromMinutes(minutes)
                    + TimeSpan.FromSeconds(seconds)
                    + TimeSpan.FromMilliseconds(millis)
                    - TimeSpan.FromMilliseconds(offsetMs);

                if (ts < TimeSpan.Zero)
                {
                    ts = TimeSpan.Zero;
                }

                lines.Add(new LyricLine(ts, text, IsSynced: true));
            }
        }

        lines.Sort(static (a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return lines;
    }

    public static LyricsResult ToLyricsResult(string trackKey, LrclibRecord record)
    {
        if (record.Instrumental)
        {
            return new LyricsResult(trackKey, Array.Empty<LyricLine>(), HasSyncedLyrics: false, IsInstrumental: true);
        }

        var synced = ParseSyncedLrc(record.SyncedLyrics);
        if (synced.Count > 0)
        {
            return new LyricsResult(trackKey, synced, HasSyncedLyrics: true, IsInstrumental: false);
        }

        if (!string.IsNullOrWhiteSpace(record.PlainLyrics))
        {
            var plain = record.PlainLyrics
                .Split('\n')
                .Select(static l => l.TrimEnd('\r'))
                .Select(static l => new LyricLine(TimeSpan.Zero, l, IsSynced: false))
                .ToList();

            return new LyricsResult(trackKey, plain, HasSyncedLyrics: false, IsInstrumental: false);
        }

        return LyricsResult.Empty(trackKey);
    }

    private async Task<LrclibRecord?> TryGetExactAsync(
        string artist,
        string title,
        string album,
        TimeSpan duration,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var query = new List<string>
        {
            $"artist_name={Uri.EscapeDataString(artist)}",
            $"track_name={Uri.EscapeDataString(title)}"
        };

        if (!string.IsNullOrWhiteSpace(album))
        {
            query.Add($"album_name={Uri.EscapeDataString(album)}");
        }

        if (duration.TotalSeconds >= 5)
        {
            query.Add($"duration={(int)Math.Round(duration.TotalSeconds)}");
        }

        var url = $"{BaseUrl}/api/get?{string.Join('&', query)}";
        using var response = await _http.GetAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound || !response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(ct);
        return JsonSerializer.Deserialize<LrclibRecord>(json, JsonOptions);
    }

    private async Task<LrclibRecord?> TrySearchBestAsync(
        string artist,
        string title,
        TimeSpan duration,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var url = string.IsNullOrWhiteSpace(artist)
            ? $"{BaseUrl}/api/search?q={Uri.EscapeDataString(title)}"
            : $"{BaseUrl}/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";

        using var response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(ct);
        var candidates = JsonSerializer.Deserialize<List<LrclibRecord>>(json, JsonOptions);
        if (candidates is null || candidates.Count == 0)
        {
            return null;
        }

        return candidates
            .OrderByDescending(c => !string.IsNullOrWhiteSpace(c.SyncedLyrics))
            .ThenBy(c => duration.TotalSeconds >= 5 && c.Duration.HasValue
                ? Math.Abs(c.Duration.Value - duration.TotalSeconds)
                : 0.0)
            .FirstOrDefault();
    }

    private static string CleanTitle(string title)
    {
        var cleaned = NoiseSuffixRegex().Replace(title, string.Empty).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? title.Trim() : cleaned;
    }

    private static string CleanArtist(string artist)
    {
        // YouTube / browsers often append " - Topic" to artist channels.
        var cleaned = artist.Trim();
        if (cleaned.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[..^" - Topic".Length].Trim();
        }
        return cleaned;
    }

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex TimestampRegex();

    [GeneratedRegex(@"^\[offset:\s*([+-]?\d+)\]$", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTagRegex();

    [GeneratedRegex(@"\s*[\(\[](?:official\s*(?:music\s*)?(?:video|audio|lyric\s*video)|lyrics?|hd|4k|remastered(?:\s*\d{4})?)[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseSuffixRegex();

    public sealed record LrclibRecord(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("trackName")] string? TrackName,
        [property: JsonPropertyName("artistName")] string? ArtistName,
        [property: JsonPropertyName("albumName")] string? AlbumName,
        [property: JsonPropertyName("duration")] double? Duration,
        [property: JsonPropertyName("instrumental")] bool Instrumental,
        [property: JsonPropertyName("plainLyrics")] string? PlainLyrics,
        [property: JsonPropertyName("syncedLyrics")] string? SyncedLyrics);
}
