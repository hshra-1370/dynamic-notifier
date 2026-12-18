using System.Text;
using Microsoft.Data.Sqlite;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.App.Services;

/// <summary>
/// Watches Windows 11's WPN notification store via isolated snapshot copies (never holding
/// locks on WpnUserService's WAL) and surfaces incoming toast notifications in real time.
/// </summary>
public sealed class WindowsNotificationService : IDisposable
{
    private static readonly string[] StampSuffixes = [string.Empty, "-wal"];
    private static readonly string[] SnapshotSuffixes = [string.Empty, "-wal", "-shm"];

    private readonly string _wpnDir;
    private readonly string _wpnDbPath;
    private readonly string _snapshotDir;
    private readonly object _syncGate = new();
    private readonly List<SystemNotificationItem> _recent = new();

    private FileSystemWatcher? _watcher;
    private Timer? _pollTimer;
    private long _lastSeenId;
    private long _nextExternalId;
    private long _lastFileStampTicks;
    private bool _initialized;
    private bool _enabled;
    private bool _disposed;

    public WindowsNotificationService()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _wpnDir = Path.Combine(localAppData, "Microsoft", "Windows", "Notifications");
        _wpnDbPath = Path.Combine(_wpnDir, "wpndatabase.db");
        _snapshotDir = Path.Combine(localAppData, "NotchIsland", "wpn_snapshot");
    }

    public event EventHandler<SystemNotificationItem>? NotificationReceived;
    public event EventHandler? HistoryChanged;
    public event EventHandler? DatabaseActivityDetected;

    public IReadOnlyList<SystemNotificationItem> GetRecent()
    {
        lock (_syncGate)
        {
            return _recent.ToList();
        }
    }

    public void ClearRecent()
    {
        lock (_syncGate)
        {
            _recent.Clear();
        }
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed || _enabled == enabled)
        {
            return;
        }

        _enabled = enabled;
        if (enabled)
        {
            StartMonitoring();
        }
        else
        {
            StopMonitoring();
        }
    }

    public SystemNotificationItem PublishExternalNotification(
        string appId,
        string appName,
        string title,
        string body,
        DateTimeOffset? timestamp = null)
    {
        var id = Interlocked.Decrement(ref _nextExternalId);
        var item = new SystemNotificationItem(
            id,
            appId,
            appName,
            title,
            body,
            timestamp ?? DateTimeOffset.Now);

        bool notify;
        lock (_syncGate)
        {
            if (_disposed)
            {
                return item;
            }

            _recent.Insert(0, item);
            if (_recent.Count > 40)
            {
                _recent.RemoveRange(40, _recent.Count - 40);
            }
            notify = _enabled;
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
        if (notify)
        {
            NotificationReceived?.Invoke(this, item);
        }

        return item;
    }

    public void TriggerImmediateCheck()
    {
        if (_disposed || !_enabled)
        {
            return;
        }

        _ = Task.Run(() => PollOnce(forceSnapshot: true));
    }

    private void StartMonitoring()
    {
        _ = Task.Run(() =>
        {
            PollOnce(forceSnapshot: true);

            try
            {
                if (Directory.Exists(_wpnDir))
                {
                    _watcher = new FileSystemWatcher(_wpnDir, "wpndatabase.db*")
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                        EnableRaisingEvents = true
                    };
                    _watcher.Changed += (_, _) =>
                    {
                        DatabaseActivityDetected?.Invoke(this, EventArgs.Empty);
                        _ = Task.Run(() => PollOnce(forceSnapshot: false));
                    };
                }
            }
            catch
            {
            }

            var fallbackMs = _watcher is not null ? 4000 : 1200;
            _pollTimer = new Timer(_ => PollOnce(forceSnapshot: false), null, fallbackMs, fallbackMs);
        });
    }

    private void StopMonitoring()
    {
        _watcher?.Dispose();
        _watcher = null;
        _pollTimer?.Dispose();
        _pollTimer = null;
    }

    private void PollOnce(bool forceSnapshot)
    {
        if (_disposed || !_enabled || !File.Exists(_wpnDbPath))
        {
            return;
        }

        List<SystemNotificationItem>? newItems = null;

        lock (_syncGate)
        {
            try
            {
                var stamp = GetDatabaseChangeStamp();
                if (!forceSnapshot && _initialized && stamp == _lastFileStampTicks)
                {
                    return;
                }
                _lastFileStampTicks = stamp;
                if (_initialized)
                {
                    DatabaseActivityDetected?.Invoke(this, EventArgs.Empty);
                }

                var snapDbPath = CopyDatabaseSnapshot();
                if (snapDbPath is null)
                {
                    return;
                }

                var queried = QueryNotifications(snapDbPath, _initialized ? _lastSeenId : 0, limit: 25);
                if (queried.Count == 0)
                {
                    _initialized = true;
                    return;
                }

                if (!_initialized)
                {
                    _initialized = true;
                    _lastSeenId = queried.Max(static x => x.Id);
                    var externalItems = _recent.Where(static x => x.Id < 0).ToList();
                    _recent.Clear();
                    _recent.AddRange(externalItems);
                    _recent.AddRange(queried.OrderByDescending(static x => x.Id).Take(25));
                    if (_recent.Count > 40)
                    {
                        _recent.RemoveRange(40, _recent.Count - 40);
                    }
                }
                else
                {
                    var arrivals = queried.Where(x => x.Id > _lastSeenId).OrderBy(static x => x.Id).ToList();
                    if (arrivals.Count > 0)
                    {
                        _lastSeenId = arrivals[^1].Id;
                        foreach (var item in arrivals)
                        {
                            _recent.Insert(0, item);
                        }
                        if (_recent.Count > 40)
                        {
                            _recent.RemoveRange(40, _recent.Count - 40);
                        }
                        newItems = arrivals;
                    }
                }
            }
            catch
            {
            }
        }

        if (newItems is { Count: > 0 })
        {
            HistoryChanged?.Invoke(this, EventArgs.Empty);
            foreach (var item in newItems)
            {
                NotificationReceived?.Invoke(this, item);
            }
        }
    }

    private long GetDatabaseChangeStamp()
    {
        long ticks = 0;
        foreach (var suffix in StampSuffixes)
        {
            var path = _wpnDbPath + suffix;
            if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                ticks ^= fi.LastWriteTimeUtc.Ticks ^ (fi.Length * 397);
            }
        }
        return ticks;
    }

    private string? CopyDatabaseSnapshot()
    {
        Directory.CreateDirectory(_snapshotDir);
        var destDb = Path.Combine(_snapshotDir, "wpn_snap.db");

        foreach (var suffix in SnapshotSuffixes)
        {
            var src = _wpnDbPath + suffix;
            var dst = destDb + suffix;
            if (File.Exists(src))
            {
                using var sourceStream = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var destStream = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.Read);
                sourceStream.CopyTo(destStream);
            }
            else if (File.Exists(dst))
            {
                try
                {
                    File.Delete(dst);
                }
                catch
                {
                }
            }
        }

        return File.Exists(destDb) ? destDb : null;
    }

    private static List<SystemNotificationItem> QueryNotifications(string dbPath, long minIdExclusive, int limit)
    {
        var results = new List<SystemNotificationItem>();
        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString();

        using var conn = new SqliteConnection(connStr);
        conn.Open();

        // Inspect columns gracefully across Windows 10/11 builds.
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var pragmaCmd = conn.CreateCommand())
        {
            pragmaCmd.CommandText = "PRAGMA table_info(Notification);";
            using var pr = pragmaCmd.ExecuteReader();
            while (pr.Read())
            {
                cols.Add(pr.GetString(1));
            }
        }

        if (!cols.Contains("Id") || !cols.Contains("Payload"))
        {
            return results;
        }

        var hasOrder = cols.Contains("Order");
        var hasHandler = cols.Contains("HandlerId");
        var hasType = cols.Contains("Type");
        var hasArrival = cols.Contains("ArrivalTime");

        var whereClause = new List<string>();
        if (hasType)
        {
            whereClause.Add("n.Type = 'toast'");
        }
        if (minIdExclusive > 0)
        {
            whereClause.Add("n.Id > $minId");
        }

        var whereSql = whereClause.Count > 0 ? "WHERE " + string.Join(" AND ", whereClause) : string.Empty;
        var orderSql = hasOrder ? "ORDER BY n.\"Order\" DESC, n.Id DESC" : "ORDER BY n.Id DESC";
        var joinSql = hasHandler ? "LEFT JOIN NotificationHandler nh ON n.HandlerId = nh.RecordId" : string.Empty;
        var appCol = hasHandler ? "COALESCE(nh.PrimaryId, '')" : "''";
        var arrivalCol = hasArrival ? "COALESCE(n.ArrivalTime, 0)" : "0";

        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT n.Id, {appCol} AS AppId, {arrivalCol} AS ArrivalTime, n.Payload
            FROM Notification n
            {joinSql}
            {whereSql}
            {orderSql}
            LIMIT $limit;
            """;
        if (minIdExclusive > 0)
        {
            cmd.Parameters.AddWithValue("$minId", minIdExclusive);
        }
        cmd.Parameters.AddWithValue("$limit", limit);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var id = reader.GetInt64(0);
            var appId = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            var arrival = reader.IsDBNull(2) ? 0L : reader.GetInt64(2);
            var rawPayload = ReadPayloadText(reader, 3);
            results.Add(ToastNotificationParser.ParseToast(id, appId, rawPayload, arrival));
        }

        return results;
    }

    private static string ReadPayloadText(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return string.Empty;
        }

        var raw = reader.GetValue(ordinal);
        return raw switch
        {
            string s => s,
            byte[] bytes => Encoding.UTF8.GetString(bytes).TrimEnd('\0'),
            _ => raw.ToString() ?? string.Empty
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        StopMonitoring();
        SqliteConnection.ClearAllPools();
    }
}
