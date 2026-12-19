using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace RdpLauncher.Core;

/// <summary>Talks to the host helper running on the remote computer.</summary>
public sealed class HelperClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _key;

    public HelperClient(string address, int port, string base64Key, TimeSpan? timeout = null)
    {
        _key = base64Key;
        var host = address.Contains(':') && !address.StartsWith('[') ? $"[{address}]" : address; // bare IPv6
        _http = new HttpClient { BaseAddress = new Uri($"http://{host}:{port}/"), Timeout = timeout ?? TimeSpan.FromSeconds(6) };
    }

    public Task<HelperStatus> GetStatusAsync(CancellationToken ct = default) =>
        SendAsync<HelperStatus>(HttpMethod.Get, "/v1/status", null, ct);

    public Task<LeaveUnlockedResponse> LeaveUnlockedAsync(string? user, CancellationToken ct = default) =>
        SendAsync<LeaveUnlockedResponse>(HttpMethod.Post, "/v1/leave-unlocked", new LeaveUnlockedRequest { User = user }, ct);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        byte[]? bytes = body is null ? null : JsonSerializer.SerializeToUtf8Bytes(body, Json.Options);
        var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var nonce = HelperProtocol.NewNonce();

        using var req = new HttpRequestMessage(method, path.TrimStart('/'));
        req.Headers.Add(HelperProtocol.TimeHeader, time.ToString());
        req.Headers.Add(HelperProtocol.NonceHeader, nonce);
        req.Headers.Add(HelperProtocol.SignatureHeader, HelperProtocol.Sign(_key, method.Method, path, time, nonce, bytes));
        if (bytes is not null)
        {
            req.Content = new ByteArrayContent(bytes);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            string message = text;
            try { message = JsonSerializer.Deserialize<LeaveUnlockedResponse>(text, Json.Options)?.Message ?? text; } catch { }
            throw new HelperException($"Helper said {(int)res.StatusCode}: {message}");
        }
        return JsonSerializer.Deserialize<T>(text, Json.Options) ?? throw new HelperException("Empty reply from helper.");
    }

    public void Dispose() => _http.Dispose();
}

public sealed class HelperException(string message) : Exception(message);
