using System.Text.Json.Serialization;

namespace NotchIsland.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClipboardItemKind
{
    Text = 0,
    Link = 1,
    Image = 2,
    Files = 3
}

public enum ClipboardFilterTab
{
    All = 0,
    Text = 1,
    Links = 2,
    Images = 3,
    Files = 4,
    Pinned = 5
}

public sealed record ClipboardEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public ClipboardItemKind Kind { get; init; }
    public string PreviewText { get; init; } = string.Empty;
    public string? FullText { get; init; }
    public byte[]? ImagePngBytes { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    public IReadOnlyList<string>? FilePaths { get; init; }
    public string SourceApp { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool IsPinned { get; init; }
    public string ContentHash { get; init; } = string.Empty;
}
