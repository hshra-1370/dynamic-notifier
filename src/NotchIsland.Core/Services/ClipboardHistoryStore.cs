using System.Text.Json;
using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Thread-safe, DPAPI-encrypted local store for clipboard history and pinned snippets.
/// </summary>
public sealed class ClipboardHistoryStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    private readonly object _gate = new();
    private readonly object _saveStateGate = new();
    private readonly object _ioGate = new();
    private readonly string _storePath;
    private readonly IClipboardCrypto _crypto;
    private readonly TimeSpan _persistDebounce;
    private readonly List<ClipboardEntry> _entries;
    private long _version = 1;
    private long _flushedVersion = 1;
    private long _pendingVersion;
    private List<ClipboardEntry>? _pendingSnapshot;
    private CancellationTokenSource? _debounceCts;
    private bool _disposed;

    public ClipboardHistoryStore(
        string? storePath = null,
        IClipboardCrypto? crypto = null,
        TimeSpan? persistDebounce = null)
    {
        _storePath = storePath ?? GetDefaultPath();
        _crypto = crypto ?? new DpapiClipboardCrypto();
        _persistDebounce = persistDebounce.GetValueOrDefault(TimeSpan.Zero);
        _entries = LoadFromDisk();
    }

    public event EventHandler? Changed;

    public string StorePath => _storePath;

    public long Version
    {
        get
        {
            lock (_gate)
            {
                return _version;
            }
        }
    }

    public IReadOnlyList<ClipboardEntry> Query(ClipboardFilterTab filter, int maxResults = 100)
    {
        lock (_gate)
        {
            IEnumerable<ClipboardEntry> seq = filter switch
            {
                ClipboardFilterTab.Text => _entries.Where(e => e.Kind == ClipboardItemKind.Text),
                ClipboardFilterTab.Links => _entries.Where(e => e.Kind == ClipboardItemKind.Link),
                ClipboardFilterTab.Images => _entries.Where(e => e.Kind == ClipboardItemKind.Image),
                ClipboardFilterTab.Files => _entries.Where(e => e.Kind == ClipboardItemKind.Files),
                ClipboardFilterTab.Pinned => _entries.Where(e => e.IsPinned),
                _ => _entries
            };

            // Show pinned items first within All/type views or strictly newest-first?
            // Pinned items stay easy to reach via the Pinned tab while recent order keeps newest on top.
            return seq
                .OrderByDescending(e => e.IsPinned)
                .ThenByDescending(e => e.CreatedAt)
                .Take(maxResults)
                .ToList();
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public void AddOrPromote(ClipboardEntry entry, int maxUnpinnedItems = 80)
    {
        ArgumentNullException.ThrowIfNull(entry);

        List<ClipboardEntry> snapshot;
        long version;
        lock (_gate)
        {
            var existingIdx = _entries.FindIndex(e => string.Equals(e.ContentHash, entry.ContentHash, StringComparison.Ordinal));
            if (existingIdx >= 0)
            {
                var existing = _entries[existingIdx];
                _entries.RemoveAt(existingIdx);
                _entries.Insert(0, entry with
                {
                    Id = existing.Id,
                    IsPinned = existing.IsPinned,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
            else
            {
                _entries.Insert(0, entry);
            }

            TrimUnpinnedOverflow(Math.Clamp(maxUnpinnedItems, 5, 500));
            version = ++_version;
            snapshot = _entries.ToList();
        }

        QueueOrSaveSnapshot(snapshot, version);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool TogglePin(Guid id)
    {
        bool? newState = null;
        List<ClipboardEntry>? snapshot = null;
        long version = 0;
        lock (_gate)
        {
            var idx = _entries.FindIndex(e => e.Id == id);
            if (idx < 0)
            {
                return false;
            }

            var current = _entries[idx];
            var toggled = !current.IsPinned;
            _entries[idx] = current with { IsPinned = toggled };
            newState = toggled;
            version = ++_version;
            snapshot = _entries.ToList();
        }

        QueueOrSaveSnapshot(snapshot, version);
        Changed?.Invoke(this, EventArgs.Empty);
        return newState.Value;
    }

    public bool Delete(Guid id)
    {
        List<ClipboardEntry> snapshot;
        long version;
        lock (_gate)
        {
            var removed = _entries.RemoveAll(e => e.Id == id) > 0;
            if (!removed)
            {
                return false;
            }
            version = ++_version;
            snapshot = _entries.ToList();
        }

        QueueOrSaveSnapshot(snapshot, version);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public int ClearUnpinned()
    {
        int removedCount;
        List<ClipboardEntry> snapshot;
        long version;
        lock (_gate)
        {
            removedCount = _entries.RemoveAll(e => !e.IsPinned);
            if (removedCount == 0)
            {
                return 0;
            }
            version = ++_version;
            snapshot = _entries.ToList();
        }

        QueueOrSaveSnapshot(snapshot, version);
        Changed?.Invoke(this, EventArgs.Empty);
        return removedCount;
    }

    public void Flush()
    {
        List<ClipboardEntry>? snapshot = null;
        long version = 0;
        lock (_saveStateGate)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;

            if (_pendingSnapshot is not null && _pendingVersion > _flushedVersion)
            {
                snapshot = _pendingSnapshot;
                version = _pendingVersion;
                _pendingSnapshot = null;
            }
        }

        if (snapshot is not null)
        {
            WriteSnapshotToDisk(snapshot, version);
        }
    }

    public void Dispose()
    {
        lock (_saveStateGate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }

        Flush();
    }

    private void TrimUnpinnedOverflow(int maxUnpinnedItems)
    {
        var unpinnedCount = _entries.Count(e => !e.IsPinned);
        while (unpinnedCount > maxUnpinnedItems)
        {
            var oldestUnpinnedIdx = _entries.FindLastIndex(e => !e.IsPinned);
            if (oldestUnpinnedIdx < 0)
            {
                break;
            }
            _entries.RemoveAt(oldestUnpinnedIdx);
            unpinnedCount--;
        }
    }

    private List<ClipboardEntry> LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_storePath))
            {
                return new List<ClipboardEntry>();
            }

            var encrypted = File.ReadAllBytes(_storePath);
            if (encrypted.Length == 0)
            {
                return new List<ClipboardEntry>();
            }

            var plaintext = _crypto.Unprotect(encrypted);
            var loaded = JsonSerializer.Deserialize<List<ClipboardEntry>>(plaintext, JsonOptions);
            return loaded ?? new List<ClipboardEntry>();
        }
        catch
        {
            return new List<ClipboardEntry>();
        }
    }

    private void QueueOrSaveSnapshot(List<ClipboardEntry> snapshot, long version)
    {
        if (_persistDebounce <= TimeSpan.Zero)
        {
            WriteSnapshotToDisk(snapshot, version);
            return;
        }

        CancellationToken token;
        lock (_saveStateGate)
        {
            if (_disposed)
            {
                return;
            }

            _pendingSnapshot = snapshot;
            _pendingVersion = version;
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            token = _debounceCts.Token;
        }

        var delay = _persistDebounce;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                FlushVersion(version);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        });
    }

    private void FlushVersion(long minVersion)
    {
        List<ClipboardEntry>? snapshot = null;
        long version = 0;
        lock (_saveStateGate)
        {
            if (_disposed || _pendingSnapshot is null || _pendingVersion < minVersion || _pendingVersion <= _flushedVersion)
            {
                return;
            }

            snapshot = _pendingSnapshot;
            version = _pendingVersion;
            _pendingSnapshot = null;
        }

        WriteSnapshotToDisk(snapshot, version);
    }

    private void WriteSnapshotToDisk(List<ClipboardEntry> snapshot, long version)
    {
        lock (_ioGate)
        {
            if (version <= _flushedVersion)
            {
                return;
            }

            try
            {
                var dir = Path.GetDirectoryName(_storePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var plaintext = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
                var encrypted = _crypto.Protect(plaintext);

                var tempPath = $"{_storePath}.{Guid.NewGuid():N}.tmp";
                try
                {
                    File.WriteAllBytes(tempPath, encrypted);
                    for (var attempt = 1; attempt <= 5; attempt++)
                    {
                        try
                        {
                            File.Move(tempPath, _storePath, overwrite: true);
                            _flushedVersion = Math.Max(_flushedVersion, version);
                            break;
                        }
                        catch (IOException) when (attempt < 5)
                        {
                            Thread.Sleep(8 * attempt);
                        }
                        catch (UnauthorizedAccessException) when (attempt < 5)
                        {
                            Thread.Sleep(8 * attempt);
                        }
                    }
                }
                finally
                {
                    if (File.Exists(tempPath))
                    {
                        try
                        {
                            File.Delete(tempPath);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
                // Keep running cleanly in-memory if disk write is blocked transiently.
            }
        }
    }

    private static string GetDefaultPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var target = Path.Combine(localAppData, "DynamicNotifier", "clipboard.dat");
        var legacy = Path.Combine(localAppData, "NotchIsland", "clipboard.dat");
        SettingsService.TryMigrateLegacyFile(legacy, target);
        return target;
    }
}
