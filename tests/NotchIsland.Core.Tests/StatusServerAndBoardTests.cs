using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class StatusServerAndBoardTests
{
    [Fact]
    public void StatusBoard_UpsertsSyncsAndPrunesExpiredItems()
    {
        var board = new StatusBoardService();
        var t0 = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

        var item = board.Upsert(new LocalStatusPayload
        {
            Id = "vite-build",
            Title = "Vite Build",
            Detail = "Running...",
            State = "running",
            Progress = 45,
            TtlSeconds = 10
        }, t0);

        Assert.Equal(AgentRunState.Running, item.State);
        Assert.Equal(45, item.ProgressPercent);
        Assert.Single(board.GetAll(t0.AddSeconds(5)));

        // Auto-detected agents coexist cleanly with manual status pushes
        board.SyncAgents(
        [
            new BuildOrAgentStatusItem
            {
                Id = "agent-proc-claude-code",
                Title = "Claude Code",
                Detail = "Working...",
                Source = "ai-agent",
                State = AgentRunState.Running,
                IsAgent = true,
                UpdatedAt = t0.AddSeconds(6)
            }
        ]);
        Assert.Equal(2, board.GetAll(t0.AddSeconds(6)).Count);

        // Expired manual status gets pruned cleanly while agent remains
        var afterExpiry = board.GetAll(t0.AddSeconds(11));
        Assert.Single(afterExpiry);
        Assert.True(afterExpiry[0].IsAgent);
    }

    [Fact]
    public async Task LocalStatusHttpServer_ServesHealthPostGetAndDelete()
    {
        var port = GetFreeLoopbackPort();
        var board = new StatusBoardService();
        using var server = new LocalStatusHttpServer(board);
        server.Configure(enabled: true, port: port);

        Assert.True(server.IsRunning, server.LastError);

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        var healthJson = await http.GetStringAsync("/health");
        Assert.Contains("\"ok\": true", healthJson);

        var postBody = """{"id":"ci-1","title":"Tests","detail":"Running suite","state":"running","progress":60}""";
        var postResp = await http.PostAsync("/api/status", new StringContent(postBody, Encoding.UTF8, "application/json"));
        postResp.EnsureSuccessStatusCode();

        var listJson = await http.GetStringAsync("/api/status");
        using var doc = JsonDocument.Parse(listJson);
        var items = doc.RootElement.GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal("Tests", items[0].GetProperty("Title").GetString());

        var delResp = await http.DeleteAsync("/api/status/ci-1");
        delResp.EnsureSuccessStatusCode();
        Assert.Empty(board.GetAll());
    }

    private static int GetFreeLoopbackPort()
    {
        using var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }
}
