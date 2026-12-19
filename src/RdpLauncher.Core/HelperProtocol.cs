using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace RdpLauncher.Core;

/// <summary>
/// Request signing shared by the clients and the host helper (see docs/helper-protocol.md).
/// Every request carries a timestamp, a random nonce and an HMAC-SHA256 signature made
/// with the pairing key, so the key never crosses the network and requests can't be replayed.
/// </summary>
public static class HelperProtocol
{
    public const int DefaultPort = 47800;
    public const string TimeHeader = "X-RdpLauncher-Time";
    public const string NonceHeader = "X-RdpLauncher-Nonce";
    public const string SignatureHeader = "X-RdpLauncher-Signature";
    public const int MaxClockSkewSeconds = 120;

    public static string GenerateKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string NewNonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>The exact text that is signed. Body is included as a SHA-256 hex hash.</summary>
    public static string CanonicalString(string method, string path, long unixTime, string nonce, byte[]? body)
    {
        var bodyHash = Convert.ToHexString(SHA256.HashData(body ?? Array.Empty<byte>())).ToLowerInvariant();
        return $"{method.ToUpperInvariant()}\n{path}\n{unixTime}\n{nonce}\n{bodyHash}";
    }

    public static string Sign(string base64Key, string method, string path, long unixTime, string nonce, byte[]? body)
    {
        var key = Convert.FromBase64String(base64Key);
        var data = Encoding.UTF8.GetBytes(CanonicalString(method, path, unixTime, nonce, body));
        return Convert.ToBase64String(HMACSHA256.HashData(key, data));
    }

    public static bool Verify(string base64Key, string method, string path, string? time, string? nonce,
        string? signature, byte[]? body, DateTimeOffset now, ReplayGuard guard, out string error)
    {
        error = "";
        if (string.IsNullOrEmpty(time) || string.IsNullOrEmpty(nonce) || string.IsNullOrEmpty(signature))
        { error = "missing signature headers"; return false; }
        if (!long.TryParse(time, out var t)) { error = "bad timestamp"; return false; }
        if (Math.Abs(now.ToUnixTimeSeconds() - t) > MaxClockSkewSeconds)
        { error = "timestamp too far from host clock"; return false; }
        if (nonce.Length is < 16 or > 64) { error = "bad nonce"; return false; }

        byte[] expected, given;
        try
        {
            expected = Convert.FromBase64String(Sign(base64Key, method, path, t, nonce, body));
            given = Convert.FromBase64String(signature);
        }
        catch (FormatException) { error = "bad signature"; return false; }

        if (!CryptographicOperations.FixedTimeEquals(expected, given)) { error = "bad signature"; return false; }
        if (!guard.TryUse(nonce, now)) { error = "replayed request"; return false; }
        return true;
    }
}

/// <summary>Remembers recently used nonces so a captured request can't be sent again.</summary>
public sealed class ReplayGuard
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seen = new();
    private readonly TimeSpan _window = TimeSpan.FromSeconds(HelperProtocol.MaxClockSkewSeconds * 2 + 30);

    public bool TryUse(string nonce, DateTimeOffset now)
    {
        if (_seen.Count > 1000)
            foreach (var kv in _seen)
                if (now - kv.Value > _window) _seen.TryRemove(kv.Key, out _);
        return _seen.TryAdd(nonce, now);
    }
}

public sealed class HelperSession
{
    public int Id { get; set; }
    public string User { get; set; } = "";
    public string Domain { get; set; } = "";
    public string Station { get; set; } = "";
    public string State { get; set; } = "";
    public bool IsRemote { get; set; }
}

public sealed class HelperStatus
{
    public string Version { get; set; } = "";
    public string Machine { get; set; } = "";
    public List<HelperSession> Sessions { get; set; } = new();
}

public sealed class LeaveUnlockedRequest
{
    /// <summary>Optional Windows user name; picks that user's session when several exist.</summary>
    public string? User { get; set; }
}

public sealed class LeaveUnlockedResponse
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public int? SessionId { get; set; }
}
