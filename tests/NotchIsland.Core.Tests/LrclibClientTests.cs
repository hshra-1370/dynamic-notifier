using System.Net;
using System.Text;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class LrclibClientTests
{
    [Fact]
    public void ParseSyncedLrc_HandlesMultiTimestampAndOffsetAndSorts()
    {
        const string lrc = """
            [ti:Lightfall]
            [offset:500]
            [00:12.50][00:40.00] Chorus line
            [00:05.000] First line
            [00:20.25]
            """;

        var lines = LrclibClient.ParseSyncedLrc(lrc);

        Assert.Equal(4, lines.Count);
        Assert.Equal("First line", lines[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(4500), lines[0].Timestamp);
        Assert.Equal("Chorus line", lines[1].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(12000), lines[1].Timestamp);
        Assert.True(lines[2].IsInstrumental);
        Assert.Equal("Chorus line", lines[3].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(39500), lines[3].Timestamp);
    }

    [Fact]
    public void FindActiveLineIndex_TracksPlaybackPosition()
    {
        var lines = new List<LyricLine>
        {
            new(TimeSpan.FromSeconds(5), "One", true),
            new(TimeSpan.FromSeconds(12), "Two", true),
            new(TimeSpan.FromSeconds(25), "Three", true)
        };
        var result = new LyricsResult("k", lines, HasSyncedLyrics: true, IsInstrumental: false);

        Assert.Equal(-1, result.FindActiveLineIndex(TimeSpan.FromSeconds(2)));
        Assert.Equal(0, result.FindActiveLineIndex(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, result.FindActiveLineIndex(TimeSpan.FromSeconds(18)));
        Assert.Equal(2, result.FindActiveLineIndex(TimeSpan.FromSeconds(40)));
    }

    [Fact]
    public async Task GetLyricsAsync_FallsBackToSearchAndCleansYouTubeNoise()
    {
        var requestedUrls = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            requestedUrls.Add(url);

            if (url.Contains("/api/get", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            const string searchJson = """
                [
                  {
                    "id": 101,
                    "trackName": "Lightfall",
                    "artistName": "NotchPixel",
                    "duration": 119.0,
                    "instrumental": false,
                    "syncedLyrics": "[00:01.00] Hello world\n[00:05.00] Second line"
                  }
                ]
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(searchJson, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var client = new LrclibClient(http);

        var track = new MediaTrackInfo
        {
            Title = "Lightfall (Official Video)",
            Artist = "NotchPixel - Topic",
            Duration = TimeSpan.FromSeconds(119)
        };

        var lyrics = await client.GetLyricsAsync(track);

        Assert.True(lyrics.HasSyncedLyrics);
        Assert.Equal(2, lyrics.Lines.Count);
        Assert.Equal("Hello world", lyrics.Lines[0].Text);
        Assert.Contains(requestedUrls, u => u.Contains("track_name=Lightfall", StringComparison.Ordinal));
        Assert.Contains(requestedUrls, u => u.Contains("artist_name=NotchPixel", StringComparison.Ordinal));
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
