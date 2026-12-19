using System.Text.Json;
using System.Text.RegularExpressions;

namespace RdpLauncher.Core;

/// <summary>
/// A screen attached to this device. <see cref="RdpId"/> is the number the RDP client uses for it
/// (mstsc /l on Windows, FreeRDP /list:monitor on Linux). <see cref="DeviceName"/> is the stable
/// name saved in profiles (\\.\DISPLAY1 on Windows, the KDE output name such as DP-2 on Linux).
/// </summary>
public sealed record LocalMonitor(int RdpId, string DeviceName, string Model, int X, int Y, int Width, int Height, bool IsPrimary)
{
    public string Resolution => $"{Width}×{Height}";
    public string Describe() => $"{RdpId + 1}: {Model} {Resolution}{(IsPrimary ? " (this device's main)" : "")}";
}

public static class MonitorResolver
{
    /// <summary>RDP monitor IDs for the profile, main display first. Null = single screen.</summary>
    public static List<int>? ResolveIds(Profile profile, IReadOnlyList<LocalMonitor> monitors)
    {
        var d = profile.Display;
        int IdFor(LocalMonitor m) =>
            d.Monitors.FirstOrDefault(s => s.DeviceName == m.DeviceName)?.RdpIdOverride ?? m.RdpId;

        var chosen = d.UseAllMonitors
            ? monitors.ToList()
            : monitors.Where(m => d.Monitors.Any(s => s.DeviceName == m.DeviceName)).ToList();
        if (chosen.Count == 0) return null;
        if (d.MainMonitor is string main)
            chosen = chosen.OrderByDescending(m => m.DeviceName == main).ToList();
        return chosen.Select(IdFor).Distinct().ToList();
    }

    /// <summary>The device that should be the remote main display (explicit, else this device's main, else first used).</summary>
    public static string? MainDevice(Profile profile, IReadOnlyList<LocalMonitor> monitors)
    {
        var d = profile.Display;
        bool Used(LocalMonitor m) => d.UseAllMonitors || d.Monitors.Any(s => s.DeviceName == m.DeviceName);
        if (d.MainMonitor != null && monitors.Any(m => m.DeviceName == d.MainMonitor && Used(m))) return d.MainMonitor;
        return monitors.FirstOrDefault(m => m.IsPrimary && Used(m))?.DeviceName ?? monitors.FirstOrDefault(Used)?.DeviceName;
    }
}

/// <summary>A screen as KDE's kscreen-doctor reports it.</summary>
public sealed record KScreenOutput(string Name, string Model, int X, int Y, int Width, int Height, bool IsPrimary);

public static class LinuxMonitorParsing
{
    private static readonly Regex FreeRdpLine = new(
        @"^\s*(?<primary>\*)?\s*\[(?<id>\d+)\]\s+(?<w>\d+)\s*x\s*(?<h>\d+)\s+\+?(?<x>-?\d+)\s*\+\s*(?<y>-?\d+)",
        RegexOptions.Compiled);

    /// <summary>Parses "xfreerdp3 /list:monitor" or "sdl-freerdp3 /list:monitor" output.</summary>
    public static List<(int Id, int X, int Y, int Width, int Height, bool Primary)> ParseFreeRdpList(string output)
    {
        var list = new List<(int, int, int, int, int, bool)>();
        foreach (var line in output.Split('\n'))
        {
            var m = FreeRdpLine.Match(line);
            if (!m.Success) continue;
            list.Add((int.Parse(m.Groups["id"].Value), int.Parse(m.Groups["x"].Value), int.Parse(m.Groups["y"].Value),
                int.Parse(m.Groups["w"].Value), int.Parse(m.Groups["h"].Value), m.Groups["primary"].Success));
        }
        return list;
    }

    /// <summary>Parses "kscreen-doctor -j" (Plasma 5 and 6). Only enabled, connected outputs.</summary>
    public static List<KScreenOutput> ParseKScreen(string json)
    {
        var result = new List<KScreenOutput>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("outputs", out var outputs)) return result;
        foreach (var o in outputs.EnumerateArray())
        {
            if (o.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False) continue;
            if (o.TryGetProperty("connected", out var co) && co.ValueKind == JsonValueKind.False) continue;
            var name = o.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            int x = 0, y = 0, w = 0, h = 0;
            if (o.TryGetProperty("pos", out var pos)) { x = pos.GetProperty("x").GetInt32(); y = pos.GetProperty("y").GetInt32(); }
            if (o.TryGetProperty("size", out var size)) { w = size.GetProperty("width").GetInt32(); h = size.GetProperty("height").GetInt32(); }
            // Rotations 2 (left) and 8 (right) are portrait: swap.
            if (o.TryGetProperty("rotation", out var rot) && rot.ValueKind == JsonValueKind.Number && rot.GetInt32() is 2 or 8)
                (w, h) = (h, w);
            var primary = (o.TryGetProperty("priority", out var pr) && pr.ValueKind == JsonValueKind.Number && pr.GetInt32() == 1)
                          || (o.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True);
            var model = "";
            if (o.TryGetProperty("model", out var mo)) model = mo.GetString() ?? "";
            if (o.TryGetProperty("vendor", out var ve) && !string.IsNullOrWhiteSpace(ve.GetString()))
                model = $"{ve.GetString()} {model}".Trim();
            result.Add(new KScreenOutput(name, string.IsNullOrWhiteSpace(model) ? name : model, x, y, w, h, primary));
        }
        return result;
    }

    /// <summary>
    /// Joins FreeRDP's monitor numbers with KDE's output names. Matches by position first,
    /// then by left-to-right order; falls back to "screen-N" names without KDE info.
    /// </summary>
    public static List<LocalMonitor> Combine(
        List<(int Id, int X, int Y, int Width, int Height, bool Primary)> freeRdp, List<KScreenOutput> kscreen)
    {
        var result = new List<LocalMonitor>();
        var unused = kscreen.ToList();
        var byOrder = kscreen.OrderBy(k => k.X).ThenBy(k => k.Y).ToList();
        var freeOrder = freeRdp.OrderBy(f => f.X).ThenBy(f => f.Y).ToList();

        foreach (var f in freeRdp)
        {
            var match = unused.FirstOrDefault(k => k.X == f.X && k.Y == f.Y);
            if (match is null && byOrder.Count == freeRdp.Count)
            {
                var candidate = byOrder[freeOrder.IndexOf(f)];
                if (unused.Contains(candidate)) match = candidate;
            }
            if (match != null) unused.Remove(match);
            result.Add(new LocalMonitor(f.Id,
                match?.Name ?? $"screen-{f.Id}",
                match?.Model ?? $"Screen {f.Id + 1}",
                f.X, f.Y, f.Width, f.Height,
                match?.IsPrimary ?? f.Primary));
        }
        return result.OrderBy(m => m.RdpId).ToList();
    }
}
