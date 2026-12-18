using System.Text;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class ClipboardTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _storePath;

    public ClipboardTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotchIslandClipTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _storePath = Path.Combine(_tempDir, "clipboard.dat");
    }

    [Fact]
    public void DpapiCrypto_ProtectsAndRestoresPlaintext()
    {
        var crypto = new DpapiClipboardCrypto();
        var original = Encoding.UTF8.GetBytes("Secret clipboard test payload");

        var protectedBytes = crypto.Protect(original);
        Assert.NotEqual(original, protectedBytes);

        var restored = crypto.Unprotect(protectedBytes);
        Assert.Equal(original, restored);
    }

    [Theory]
    [InlineData("1password", true)]
    [InlineData("Bitwarden.exe", true)]
    [InlineData("keepassxc", true)]
    [InlineData("ProtonPass", true)]
    [InlineData("chrome", false)]
    [InlineData("explorer", false)]
    public void ClipboardFilter_BlocksPasswordManagers(string processName, bool expectedBlocked)
    {
        Assert.Equal(expectedBlocked, ClipboardFilter.IsBlockedPasswordManagerProcess(processName));
    }

    [Theory]
    [InlineData("https://notchpixel.com/press", ClipboardItemKind.Link)]
    [InlineData("http://localhost:5050/status", ClipboardItemKind.Link)]
    [InlineData("just some text", ClipboardItemKind.Text)]
    [InlineData("https://example.com with spaces", ClipboardItemKind.Text)]
    public void ClipboardFilter_ClassifiesLinksVsText(string input, ClipboardItemKind expected)
    {
        Assert.Equal(expected, ClipboardFilter.ClassifyText(input));
    }

    [Fact]
    public void ClipboardHistoryStore_PersistsEncryptedAndPreservesPins()
    {
        var store = new ClipboardHistoryStore(_storePath);

        var link = new ClipboardEntry
        {
            Kind = ClipboardItemKind.Link,
            PreviewText = "https://lrclib.net",
            FullText = "https://lrclib.net",
            ContentHash = ClipboardFilter.ComputeTextHash(ClipboardItemKind.Link, "https://lrclib.net")
        };
        var text = new ClipboardEntry
        {
            Kind = ClipboardItemKind.Text,
            PreviewText = "Hello Notch",
            FullText = "Hello Notch",
            ContentHash = ClipboardFilter.ComputeTextHash(ClipboardItemKind.Text, "Hello Notch")
        };
        var files = new ClipboardEntry
        {
            Kind = ClipboardItemKind.Files,
            PreviewText = "report.pdf",
            FilePaths = new[] { @"C:\report.pdf" },
            ContentHash = ClipboardFilter.ComputeFilesHash(new[] { @"C:\report.pdf" })
        };

        store.AddOrPromote(link);
        store.AddOrPromote(text);
        store.AddOrPromote(files);

        Assert.True(store.TogglePin(link.Id));

        // Verify disk file is encrypted (plaintext link must not appear directly in raw bytes).
        var rawFileBytes = File.ReadAllBytes(_storePath);
        Assert.DoesNotContain("lrclib.net", Encoding.UTF8.GetString(rawFileBytes));

        // Reload from disk with DPAPI and verify entries + pin state.
        var reloaded = new ClipboardHistoryStore(_storePath);
        Assert.Equal(3, reloaded.Count);
        Assert.Single(reloaded.Query(ClipboardFilterTab.Pinned));
        Assert.Single(reloaded.Query(ClipboardFilterTab.Links));
        Assert.Single(reloaded.Query(ClipboardFilterTab.Files));

        // Clear unpinned should keep pinned link intact.
        var cleared = reloaded.ClearUnpinned();
        Assert.Equal(2, cleared);
        Assert.Equal(1, reloaded.Count);
        Assert.Equal(link.Id, reloaded.Query(ClipboardFilterTab.All)[0].Id);
    }

    [Fact]
    public void ClipboardHistoryStore_EvictsOldestUnpinnedWhenFull()
    {
        var store = new ClipboardHistoryStore(_storePath);

        for (var i = 0; i < 8; i++)
        {
            var txt = $"Entry {i}";
            store.AddOrPromote(new ClipboardEntry
            {
                Kind = ClipboardItemKind.Text,
                PreviewText = txt,
                FullText = txt,
                ContentHash = ClipboardFilter.ComputeTextHash(ClipboardItemKind.Text, txt)
            }, maxUnpinnedItems: 5);
        }

        Assert.Equal(5, store.Count);
        var entries = store.Query(ClipboardFilterTab.All);
        Assert.Contains(entries, e => e.FullText == "Entry 7");
        Assert.DoesNotContain(entries, e => e.FullText == "Entry 0");
    }

    [Fact]
    public void ClipboardHistoryStore_DebouncedPersistenceTracksVersionsAndFlushesCleanly()
    {
        using var store = new ClipboardHistoryStore(_storePath, persistDebounce: TimeSpan.FromMilliseconds(120));
        var initialVersion = store.Version;

        for (var i = 0; i < 15; i++)
        {
            var txt = $"Burst item {i}";
            store.AddOrPromote(new ClipboardEntry
            {
                Kind = ClipboardItemKind.Text,
                PreviewText = txt,
                FullText = txt,
                ContentHash = ClipboardFilter.ComputeTextHash(ClipboardItemKind.Text, txt)
            });
        }

        Assert.Equal(initialVersion + 15, store.Version);
        store.Flush();

        var reloaded = new ClipboardHistoryStore(_storePath);
        Assert.Equal(15, reloaded.Count);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }
}
