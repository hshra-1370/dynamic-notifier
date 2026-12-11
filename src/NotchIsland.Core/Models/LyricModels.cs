namespace NotchIsland.Core.Models;

public sealed record LyricLine(TimeSpan Timestamp, string Text, bool IsSynced)
{
    public bool IsInstrumental => string.IsNullOrWhiteSpace(Text);
}

public sealed record LyricsResult(
    string TrackKey,
    IReadOnlyList<LyricLine> Lines,
    bool HasSyncedLyrics,
    bool IsInstrumental)
{
    public static LyricsResult Empty(string trackKey) =>
        new(trackKey, Array.Empty<LyricLine>(), HasSyncedLyrics: false, IsInstrumental: false);

    public int FindActiveLineIndex(TimeSpan position)
    {
        if (!HasSyncedLyrics || Lines.Count == 0)
        {
            return -1;
        }

        // Slight lookahead makes lyric highlight feel tight on beat.
        var target = position + TimeSpan.FromMilliseconds(120);
        var low = 0;
        var high = Lines.Count - 1;
        var best = -1;

        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (Lines[mid].Timestamp <= target)
            {
                best = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return best;
    }
}
