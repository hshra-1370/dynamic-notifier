using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using NotchIsland.App.Interop;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.App.Services;

/// <summary>
/// Handles CLI invocations (notch status / clear / health / wrap -- &lt;cmd&gt;) directly
/// against the running NotchIsland localhost HTTP endpoint without spawning a GUI window.
/// </summary>
internal static class NotchCliRunner
{
    public static bool IsCliInvocation(string[] args)
    {
        if (args.Length == 0)
        {
            return false;
        }

        var first = args[0].Trim();
        return first.Equals("status", StringComparison.OrdinalIgnoreCase) ||
               first.Equals("clear", StringComparison.OrdinalIgnoreCase) ||
               first.Equals("health", StringComparison.OrdinalIgnoreCase) ||
               first.Equals("wrap", StringComparison.OrdinalIgnoreCase) ||
               first.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
               first.Equals("-h", StringComparison.OrdinalIgnoreCase);
    }

    public static int Run(string[] args)
    {
        Win32Native.AttachConsole(Win32Native.ATTACH_PARENT_PROCESS);
        return RunAsync(args).GetAwaiter().GetResult();
    }

    private static async Task<int> RunAsync(string[] args)
    {
        var cmd = args[0].Trim().ToLowerInvariant();
        if (cmd is "--help" or "-h")
        {
            PrintUsage();
            return 0;
        }

        var settings = new SettingsService().Current;
        var port = settings.LocalServerPort;
        ParsePortOverride(args, ref port);
        var baseUrl = $"http://127.0.0.1:{port}";

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

        if (cmd == "health")
        {
            try
            {
                var resp = await http.GetStringAsync($"{baseUrl}/health");
                Console.WriteLine(resp);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"DynamicNotifier server unreachable on {baseUrl}: {ex.Message}");
                return 1;
            }
        }

        if (cmd == "clear")
        {
            var id = GetFlagValue(args, "--id");
            var url = string.IsNullOrWhiteSpace(id)
                ? $"{baseUrl}/api/status"
                : $"{baseUrl}/api/status/{Uri.EscapeDataString(id)}";
            try
            {
                var resp = await http.DeleteAsync(url);
                Console.WriteLine(await resp.Content.ReadAsStringAsync());
                return resp.IsSuccessStatusCode ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to clear status: {ex.Message}");
                return 1;
            }
        }

        if (cmd == "status")
        {
            var payload = new LocalStatusPayload
            {
                Id = GetFlagValue(args, "--id"),
                Title = GetFlagValue(args, "--title") ?? "Script Status",
                Detail = GetFlagValue(args, "--detail"),
                Source = GetFlagValue(args, "--source") ?? "cli",
                State = GetFlagValue(args, "--state") ?? "info",
                Progress = int.TryParse(GetFlagValue(args, "--progress"), out var p) ? p : null,
                TtlSeconds = int.TryParse(GetFlagValue(args, "--ttl"), out var ttl) ? ttl : null,
                IsAgent = HasFlag(args, "--agent") ? true : null
            };

            return await PostStatusAsync(http, baseUrl, payload) ? 0 : 1;
        }

        if (cmd == "wrap")
        {
            var sepIndex = Array.IndexOf(args, "--");
            if (sepIndex < 0 || sepIndex >= args.Length - 1)
            {
                Console.Error.WriteLine("Usage: notch wrap [--title \"Build\"] -- <command> [args...]");
                return 2;
            }

            var cmdName = args[sepIndex + 1];
            var cmdArgs = args.Skip(sepIndex + 2).ToArray();
            var displayCmd = string.Join(' ', args.Skip(sepIndex + 1));
            var title = GetFlagValue(args[..sepIndex], "--title") ?? displayCmd;
            var id = GetFlagValue(args[..sepIndex], "--id") ?? $"wrap-{Guid.NewGuid():N}";

            await PostStatusAsync(http, baseUrl, new LocalStatusPayload
            {
                Id = id,
                Title = title,
                Detail = "Running...",
                Source = "cli-wrap",
                State = "running"
            });

            var sw = Stopwatch.StartNew();
            var exitCode = 1;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = cmdName,
                    UseShellExecute = false
                };
                foreach (var a in cmdArgs)
                {
                    psi.ArgumentList.Add(a);
                }

                using var proc = Process.Start(psi);
                if (proc is not null)
                {
                    await proc.WaitForExitAsync();
                    exitCode = proc.ExitCode;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
            }
            sw.Stop();

            await PostStatusAsync(http, baseUrl, new LocalStatusPayload
            {
                Id = id,
                Title = title,
                Detail = exitCode == 0
                    ? $"Completed in {sw.Elapsed.TotalSeconds:0.0}s"
                    : $"Failed (exit {exitCode}) in {sw.Elapsed.TotalSeconds:0.0}s",
                Source = "cli-wrap",
                State = exitCode == 0 ? "success" : "error",
                Progress = exitCode == 0 ? 100 : null,
                TtlSeconds = 60
            });

            return exitCode;
        }

        PrintUsage();
        return 1;
    }

    private static async Task<bool> PostStatusAsync(HttpClient http, string baseUrl, LocalStatusPayload payload)
    {
        try
        {
            var json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var resp = await http.PostAsync($"{baseUrl}/api/status", content);
            var body = await resp.Content.ReadAsStringAsync();
            Console.WriteLine(body);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"DynamicNotifier server unreachable on {baseUrl}: {ex.Message}");
            return false;
        }
    }

    private static void ParsePortOverride(string[] args, ref int port)
    {
        var raw = GetFlagValue(args, "--port");
        if (int.TryParse(raw, out var parsed) && parsed is >= 1024 and <= 65535)
        {
            port = parsed;
        }
    }

    private static string? GetFlagValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

    private static void PrintUsage()
    {
        Console.WriteLine("""
            DynamicNotifier CLI (localhost status bridge)
              notch health [--port 17420]
              notch status --title "Title" [--detail "Info"] [--state running|success|error|warning|info] [--progress 0..100] [--id key] [--ttl 60] [--agent]
              notch clear [--id key]
              notch wrap [--title "Build"] -- <command> [args...]
            """);
    }
}
