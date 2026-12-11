using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Thread-safe store for active AI coding agent statuses and localhost build/script notifications.
/// </summary>
public sealed class StatusBoardService
{
    private readonly object _gate = new();
    private readonly Dictionary<string, BuildOrAgentStatusItem> _items = new(StringComparer.OrdinalIgnoreCase);

    public event EventHandler? Changed;
    public event EventHandler<BuildOrAgentStatusItem>? ItemUpserted;

    public IReadOnlyList<BuildOrAgentStatusItem> GetAll(DateTimeOffset? now = null)
    {
        var utcNow = now ?? DateTimeOffset.UtcNow;
        var removedExpired = false;
        List<BuildOrAgentStatusItem> snapshot;

        lock (_gate)
        {
            removedExpired = PruneExpiredLocked(utcNow);
            snapshot = _items.Values
                .OrderByDescending(static i => i.State == AgentRunState.Running)
                .ThenByDescending(static i => i.UpdatedAt)
                .ToList();
        }

        if (removedExpired)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return snapshot;
    }

    public BuildOrAgentStatusItem Upsert(LocalStatusPayload payload, DateTimeOffset? now = null)
    {
        var utcNow = now ?? DateTimeOffset.UtcNow;
        var state = ParseState(payload.State);
        var id = string.IsNullOrWhiteSpace(payload.Id)
            ? $"cli-{(payload.Source ?? payload.Title ?? Guid.NewGuid().ToString("N")).Trim().ToLowerInvariant()}"
            : payload.Id.Trim();
        var title = string.IsNullOrWhiteSpace(payload.Title) ? "Script Status" : payload.Title.Trim();
        var detail = (payload.Detail ?? string.Empty).Trim();
        var source = string.IsNullOrWhiteSpace(payload.Source) ? "localhost" : payload.Source.Trim();
        int? progress = payload.Progress.HasValue ? Math.Clamp(payload.Progress.Value, 0, 100) : null;

        DateTimeOffset? expiresAt = null;
        if (payload.TtlSeconds is > 0)
        {
            expiresAt = utcNow.AddSeconds(Math.Clamp(payload.TtlSeconds.Value, 2, 86400));
        }
        else if (state is AgentRunState.Success or AgentRunState.Error or AgentRunState.Warning or AgentRunState.Info)
        {
            // Keep completed CLI notifications visible cleanly for 2 minutes unless overridden.
            expiresAt = utcNow.AddSeconds(120);
        }

        var item = new BuildOrAgentStatusItem
        {
            Id = id,
            Title = title,
            Detail = detail,
            Source = source,
            State = state,
            ProgressPercent = progress,
            IsAgent = payload.IsAgent ?? false,
            UpdatedAt = utcNow,
            ExpiresAt = expiresAt
        };

        return UpsertDirect(item, notifyPopup: true, now: utcNow);
    }

    public BuildOrAgentStatusItem UpsertDirect(BuildOrAgentStatusItem item, bool notifyPopup = false, DateTimeOffset? now = null)
    {
        lock (_gate)
        {
            _items[item.Id] = item;
            PruneExpiredLocked(now ?? DateTimeOffset.UtcNow);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        if (notifyPopup)
        {
            ItemUpserted?.Invoke(this, item);
        }
        return item;
    }

    public void SyncAgents(IReadOnlyList<BuildOrAgentStatusItem> detectedAgents)
    {
        var changed = false;
        lock (_gate)
        {
            var incomingIds = new HashSet<string>(detectedAgents.Select(static a => a.Id), StringComparer.OrdinalIgnoreCase);

            var staleAgentKeys = _items.Values
                .Where(i => i.IsAgent && i.Id.StartsWith("agent-", StringComparison.OrdinalIgnoreCase) && !incomingIds.Contains(i.Id))
                .Select(i => i.Id)
                .ToList();

            foreach (var key in staleAgentKeys)
            {
                _items.Remove(key);
                changed = true;
            }

            foreach (var agent in detectedAgents)
            {
                if (!_items.TryGetValue(agent.Id, out var existing) ||
                    existing.State != agent.State ||
                    !string.Equals(existing.Detail, agent.Detail, StringComparison.Ordinal) ||
                    !string.Equals(existing.Title, agent.Title, StringComparison.Ordinal))
                {
                    _items[agent.Id] = agent;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool Remove(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        bool removed;
        lock (_gate)
        {
            removed = _items.Remove(id.Trim());
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        return removed;
    }

    public void ClearManualStatuses()
    {
        var removedAny = false;
        lock (_gate)
        {
            var keys = _items.Values
                .Where(static i => !i.IsAgent)
                .Select(static i => i.Id)
                .ToList();

            foreach (var key in keys)
            {
                _items.Remove(key);
                removedAny = true;
            }
        }

        if (removedAny)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public int PruneExpired(DateTimeOffset? now = null)
    {
        var utcNow = now ?? DateTimeOffset.UtcNow;
        bool pruned;
        lock (_gate)
        {
            pruned = PruneExpiredLocked(utcNow);
        }

        if (pruned)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        return pruned ? 1 : 0;
    }

    private bool PruneExpiredLocked(DateTimeOffset utcNow)
    {
        var expired = _items.Values
            .Where(i => i.ExpiresAt.HasValue && utcNow >= i.ExpiresAt.Value)
            .Select(static i => i.Id)
            .ToList();

        foreach (var id in expired)
        {
            _items.Remove(id);
        }

        return expired.Count > 0;
    }

    public static AgentRunState ParseState(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return AgentRunState.Info;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "running" or "working" or "thinking" or "building" or "active" => AgentRunState.Running,
            "success" or "done" or "passed" or "ok" or "completed" => AgentRunState.Success,
            "error" or "failed" or "fail" => AgentRunState.Error,
            "warning" or "warn" => AgentRunState.Warning,
            "idle" or "waiting" => AgentRunState.Idle,
            _ => AgentRunState.Info
        };
    }
}
