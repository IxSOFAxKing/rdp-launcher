using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace RdpLauncher.Core;

public static class WakeOnLan
{
    public static byte[] ParseMac(string mac)
    {
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12) throw new FormatException("A MAC address has 12 hex digits, like 00-11-22-33-44-55.");
        return Enumerable.Range(0, 6).Select(i => byte.Parse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber)).ToArray();
    }

    /// <summary>6 × 0xFF followed by the MAC repeated 16 times (102 bytes).</summary>
    public static byte[] BuildMagicPacket(string mac)
    {
        var macBytes = ParseMac(mac);
        var packet = new byte[102];
        for (int i = 0; i < 6; i++) packet[i] = 0xFF;
        for (int i = 0; i < 16; i++) Buffer.BlockCopy(macBytes, 0, packet, 6 + i * 6, 6);
        return packet;
    }

    public static async Task SendAsync(string mac, string broadcast = "255.255.255.255", int port = 9)
    {
        var packet = BuildMagicPacket(mac);
        using var udp = new UdpClient { EnableBroadcast = true };
        var target = IPAddress.TryParse(broadcast, out var ip) ? ip : IPAddress.Broadcast;
        // Send a few times; magic packets are fire-and-forget UDP.
        for (int i = 0; i < 3; i++)
        {
            await udp.SendAsync(packet, packet.Length, new IPEndPoint(target, port)).ConfigureAwait(false);
            if (port != 7) await udp.SendAsync(packet, packet.Length, new IPEndPoint(target, 7)).ConfigureAwait(false);
            await Task.Delay(150).ConfigureAwait(false);
        }
    }

    /// <summary>True if something accepts TCP connections on host:port within the timeout.</summary>
    public static async Task<bool> IsReachableAsync(string host, int port, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Polls until the host answers on its RDP port or the wait runs out.</summary>
    public static async Task<bool> WaitForHostAsync(string host, int port, TimeSpan maxWait, IProgress<int>? secondsLeft = null, CancellationToken ct = default)
    {
        var end = DateTime.UtcNow + maxWait;
        while (DateTime.UtcNow < end)
        {
            ct.ThrowIfCancellationRequested();
            if (await IsReachableAsync(host, port, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false)) return true;
            secondsLeft?.Report((int)Math.Max(0, (end - DateTime.UtcNow).TotalSeconds));
            await Task.Delay(1000, ct).ConfigureAwait(false);
        }
        return false;
    }
}
