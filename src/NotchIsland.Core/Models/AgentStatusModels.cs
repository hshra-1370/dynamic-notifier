using System.Text.Json.Serialization;

namespace NotchIsland.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AgentRunState
{
    Idle = 0,
    Running = 1,
    Success = 2,
    Error = 3,
    Warning = 4,
    Info = 5
}

/// <summary>
/// Represents a tracked AI coding agent or a script/build status pushed via localhost CLI/HTTP.
/// </summary>
public sealed record BuildOrAgentStatusItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string Source { get; init; } = "localhost";
    public AgentRunState State { get; init; } = AgentRunState.Info;
    public int? ProgressPercent { get; init; }
    public bool IsAgent { get; init; }
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAt { get; init; }
}

/// <summary>
/// JSON payload accepted by POST /api/status on the localhost listener.
/// </summary>
public sealed class LocalStatusPayload
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Detail { get; set; }
    public string? Source { get; set; }
    public string? State { get; set; }
    public int? Progress { get; set; }
    public bool? IsAgent { get; set; }
    public int? TtlSeconds { get; set; }
}
