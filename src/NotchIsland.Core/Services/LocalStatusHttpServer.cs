using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Lightweight non-privileged loopback HTTP/1.1 JSON server allowing local scripts, builds,
/// and external tools/agents to push live status updates to http://127.0.0.1:&lt;port&gt;/api/status.
/// </summary>
public sealed class LocalStatusHttpServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly StatusBoardService _statusBoard;
    private readonly object _gate = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private int _port;
    private bool _disposed;

    public LocalStatusHttpServer(StatusBoardService statusBoard)
    {
        _statusBoard = statusBoard;
    }

    public bool IsRunning { get; private set; }
    public int Port => _port;
    public string? LastError { get; private set; }

    public void Configure(bool enabled, int port)
    {
        if (_disposed)
        {
            return;
        }

        var normalizedPort = Math.Clamp(port, 1024, 65535);
        lock (_gate)
        {
            if (enabled && IsRunning && _port == normalizedPort)
            {
                return;
            }

            StopLocked();

            if (!enabled)
            {
                _port = normalizedPort;
                LastError = null;
                return;
            }

            try
            {
                var listener = new TcpListener(IPAddress.Loopback, normalizedPort);
                listener.Start();
                _listener = listener;
                _port = normalizedPort;
                _cts = new CancellationTokenSource();
                IsRunning = true;
                LastError = null;
                _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
            }
            catch (Exception ex)
            {
                IsRunning = false;
                LastError = ex.Message;
            }
        }
    }

    private void StopLocked()
    {
        IsRunning = false;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _acceptLoop = null;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.ReceiveTimeout = 3000;
            client.SendTimeout = 3000;
            await using var stream = client.GetStream();

            var (method, target, body) = await ReadHttpRequestAsync(stream, ct);
            if (string.IsNullOrEmpty(method))
            {
                return;
            }

            var path = target.Split('?', 2)[0];

            try
            {
                if (method.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
                    path.Equals("/health", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteJsonAsync(stream, 200, "OK", new
                    {
                        ok = true,
                        port = _port,
                        count = _statusBoard.GetAll().Count
                    }, ct);
                    return;
                }

                if (method.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
                    path.Equals("/api/status", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteJsonAsync(stream, 200, "OK", new
                    {
                        items = _statusBoard.GetAll()
                    }, ct);
                    return;
                }

                if ((method.Equals("POST", StringComparison.OrdinalIgnoreCase) ||
                     method.Equals("PUT", StringComparison.OrdinalIgnoreCase)) &&
                    (path.Equals("/api/status", StringComparison.OrdinalIgnoreCase) ||
                     path.Equals("/api/agent", StringComparison.OrdinalIgnoreCase)))
                {
                    var payload = string.IsNullOrWhiteSpace(body)
                        ? new LocalStatusPayload()
                        : JsonSerializer.Deserialize<LocalStatusPayload>(body, JsonOptions) ?? new LocalStatusPayload();

                    if (path.Equals("/api/agent", StringComparison.OrdinalIgnoreCase) && !payload.IsAgent.HasValue)
                    {
                        payload.IsAgent = true;
                    }

                    var item = _statusBoard.Upsert(payload);
                    await WriteJsonAsync(stream, 200, "OK", new { ok = true, item }, ct);
                    return;
                }

                if (method.Equals("DELETE", StringComparison.OrdinalIgnoreCase) &&
                    path.StartsWith("/api/status", StringComparison.OrdinalIgnoreCase))
                {
                    if (path.Equals("/api/status", StringComparison.OrdinalIgnoreCase))
                    {
                        _statusBoard.ClearManualStatuses();
                        await WriteJsonAsync(stream, 200, "OK", new { ok = true, cleared = true }, ct);
                    }
                    else
                    {
                        var id = Uri.UnescapeDataString(path["/api/status/".Length..]);
                        var removed = _statusBoard.Remove(id);
                        await WriteJsonAsync(stream, removed ? 200 : 404, removed ? "OK" : "Not Found", new { ok = removed, id }, ct);
                    }
                    return;
                }

                await WriteJsonAsync(stream, 404, "Not Found", new { ok = false, error = "Unknown endpoint" }, ct);
            }
            catch (JsonException ex)
            {
                await WriteJsonAsync(stream, 400, "Bad Request", new { ok = false, error = ex.Message }, ct);
            }
            catch
            {
                await WriteJsonAsync(stream, 500, "Internal Server Error", new { ok = false, error = "Unhandled error" }, ct);
            }
        }
    }

    private static async Task<(string Method, string Target, string Body)> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var mem = new MemoryStream();
        var headerEnd = -1;

        while (mem.Length < 65536)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read <= 0)
            {
                break;
            }
            mem.Write(buffer, 0, read);

            var arr = mem.GetBuffer();
            headerEnd = FindHeaderTerminator(arr, (int)mem.Length);
            if (headerEnd >= 0)
            {
                break;
            }
        }

        if (headerEnd < 0)
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        var fullArr = mem.ToArray();
        var headerText = Encoding.ASCII.GetString(fullArr, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        var requestParts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestParts.Length < 2)
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        var contentLength = 0;
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon > 0 &&
                lines[i][..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(lines[i][(colon + 1)..].Trim(), out var len))
            {
                contentLength = Math.Clamp(len, 0, 1024 * 256);
                break;
            }
        }

        var bodyStart = headerEnd + 4;
        var alreadyHave = fullArr.Length - bodyStart;
        using var bodyStream = new MemoryStream();
        if (alreadyHave > 0)
        {
            bodyStream.Write(fullArr, bodyStart, Math.Min(alreadyHave, contentLength > 0 ? contentLength : alreadyHave));
        }

        while (bodyStream.Length < contentLength)
        {
            var toRead = Math.Min(buffer.Length, contentLength - (int)bodyStream.Length);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), ct);
            if (read <= 0)
            {
                break;
            }
            bodyStream.Write(buffer, 0, read);
        }

        var bodyText = Encoding.UTF8.GetString(bodyStream.ToArray());
        return (requestParts[0], requestParts[1], bodyText);
    }

    private static int FindHeaderTerminator(byte[] buf, int length)
    {
        for (var i = 0; i <= length - 4; i++)
        {
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
            {
                return i;
            }
        }
        return -1;
    }

    private static async Task WriteJsonAsync(NetworkStream stream, int code, string reason, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var bodyBytes = Encoding.UTF8.GetBytes(json);
        var headers =
            $"HTTP/1.1 {code} {reason}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Connection: close\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(headers);

        await stream.WriteAsync(headerBytes, ct);
        await stream.WriteAsync(bodyBytes, ct);
        await stream.FlushAsync(ct);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        lock (_gate)
        {
            StopLocked();
        }
    }
}
