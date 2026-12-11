namespace NotchIsland.Core.Models;

/// <summary>
/// Represents a system toast notification surfaced inside the Dynamic Island.
/// </summary>
public sealed record SystemNotificationItem(
    long Id,
    string AppId,
    string AppName,
    string Title,
    string Body,
    DateTimeOffset Timestamp);
