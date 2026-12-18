using System.Diagnostics;
using System.Runtime.InteropServices;
using NotchIsland.App.Interop;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.App.Services;

/// <summary>
/// Periodically inspects local running AI coding agent processes and reports active vs idle state
/// into <see cref="StatusBoardService"/>.
/// </summary>
public sealed class AiAgentMonitorService : IDisposable
{
    private sealed record AgentDescriptor(string ProcessPrefix, string DisplayName);

    private static readonly AgentDescriptor[] KnownAgents =
    [
        new("claude", "Claude Code"),
        new("codex", "Codex CLI"),
        new("gemini", "Gemini CLI"),
        new("aider", "Aider"),
        new("goose", "Goose Agent"),
        new("opencode", "OpenCode"),
        new("copilot", "Copilot CLI"),
        new("language_server_windows", "Antigravity Agent"),
        new("cursor", "Cursor"),
        new("windsurf", "Windsurf")
    ];

    private readonly StatusBoardService _statusBoard;
    private readonly Dictionary<int, (TimeSpan Cpu, DateTimeOffset Timestamp)> _prevSamples = new();
    private Timer? _timer;
    private bool _enabled;
    private bool _disposed;

    public AiAgentMonitorService(StatusBoardService statusBoard)
    {
        _statusBoard = statusBoard;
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
            _timer = new Timer(_ => Poll(), null, 300, 2500);
        }
        else
        {
            _timer?.Dispose();
            _timer = null;
            _prevSamples.Clear();
            _statusBoard.SyncAgents(Array.Empty<BuildOrAgentStatusItem>());
        }
    }

    private void Poll()
    {
        if (_disposed || !_enabled)
        {
            return;
        }

        try
        {
            var now = DateTimeOffset.UtcNow;
            var currentPids = new HashSet<int>();
            var grouped = new Dictionary<string, (int Count, bool Active, string? SampleTitle)>(StringComparer.OrdinalIgnoreCase);

            var matchingAgents = CollectMatchingAgentProcesses();
            foreach (var (pid, desc) in matchingAgents)
            {
                Process? proc = null;
                try
                {
                    proc = Process.GetProcessById(pid);
                    currentPids.Add(pid);
                    TimeSpan totalCpu;
                    try
                    {
                        totalCpu = proc.TotalProcessorTime;
                    }
                    catch
                    {
                        totalCpu = TimeSpan.Zero;
                    }

                    var isActive = false;
                    if (_prevSamples.TryGetValue(pid, out var prev))
                    {
                        var cpuDeltaMs = (totalCpu - prev.Cpu).TotalMilliseconds;
                        var wallMs = Math.Max(200.0, (now - prev.Timestamp).TotalMilliseconds);
                        if (cpuDeltaMs / wallMs >= 0.015)
                        {
                            isActive = true;
                        }
                    }

                    _prevSamples[pid] = (totalCpu, now);

                    var windowTitle = string.IsNullOrWhiteSpace(proc.MainWindowTitle) ? null : proc.MainWindowTitle.Trim();
                    if (grouped.TryGetValue(desc.DisplayName, out var existing))
                    {
                        grouped[desc.DisplayName] = (
                            existing.Count + 1,
                            existing.Active || isActive,
                            existing.SampleTitle ?? windowTitle);
                    }
                    else
                    {
                        grouped[desc.DisplayName] = (1, isActive, windowTitle);
                    }
                }
                catch
                {
                }
                finally
                {
                    proc?.Dispose();
                }
            }

            foreach (var stalePid in _prevSamples.Keys.Where(pid => !currentPids.Contains(pid)).ToList())
            {
                _prevSamples.Remove(stalePid);
            }

            var items = new List<BuildOrAgentStatusItem>(grouped.Count);
            foreach (var (displayName, info) in grouped)
            {
                var state = info.Active ? AgentRunState.Running : AgentRunState.Idle;
                var detail = info.Active
                    ? (info.Count > 1 ? $"Working ({info.Count} processes)" : "Working / generating...")
                    : (info.SampleTitle is { Length: > 0 } ? $"Standby · {info.SampleTitle}" : "Standby / waiting");

                var slug = displayName.ToLowerInvariant().Replace(' ', '-');
                items.Add(new BuildOrAgentStatusItem
                {
                    Id = $"agent-proc-{slug}",
                    Title = displayName,
                    Detail = detail,
                    Source = "ai-agent",
                    State = state,
                    IsAgent = true,
                    UpdatedAt = now
                });
            }

            _statusBoard.SyncAgents(items);
        }
        catch
        {
        }
    }

    private static List<(int Pid, AgentDescriptor Descriptor)> CollectMatchingAgentProcesses()
    {
        var matches = new List<(int, AgentDescriptor)>();
        var snap = Win32Native.CreateToolhelp32Snapshot(Win32Native.TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == Win32Native.INVALID_HANDLE_VALUE)
        {
            return matches;
        }

        try
        {
            var entry = new Win32Native.PROCESSENTRY32W
            {
                dwSize = (uint)Marshal.SizeOf<Win32Native.PROCESSENTRY32W>()
            };

            if (!Win32Native.Process32FirstW(snap, ref entry))
            {
                return matches;
            }

            do
            {
                var exeName = entry.szExeFile;
                if (string.IsNullOrEmpty(exeName))
                {
                    continue;
                }

                var procName = exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? exeName[..^4]
                    : exeName;
                var desc = MatchDescriptor(procName);
                if (desc is not null)
                {
                    matches.Add(((int)entry.th32ProcessID, desc));
                }
            }
            while (Win32Native.Process32NextW(snap, ref entry));
        }
        finally
        {
            Win32Native.CloseHandle(snap);
        }

        return matches;
    }

    private static AgentDescriptor? MatchDescriptor(string processName)
    {
        foreach (var desc in KnownAgents)
        {
            if (processName.StartsWith(desc.ProcessPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return desc;
            }
        }
        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _timer?.Dispose();
        _timer = null;
        _prevSamples.Clear();
    }
}
