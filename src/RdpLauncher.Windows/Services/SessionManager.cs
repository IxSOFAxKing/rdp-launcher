using System.Diagnostics;
using System.Text;
using RdpLauncher.Core;
using RdpLauncher.Windows.Native;

namespace RdpLauncher.Windows.Services;

public sealed class RunningSession
{
    public required Profile Profile { get; init; }
    public required Process Process { get; init; }
    public DateTime Started { get; } = DateTime.Now;
    public string? PrimaryToRestore { get; set; }
    public bool LeftUnlocked { get; set; }
    public string RdpFile { get; init; } = "";
}

/// <summary>Starts mstsc for a profile, tracks running sessions and handles "leave unlocked".</summary>
public sealed class SessionManager
{
    private readonly List<RunningSession> _running = new();
    private readonly object _gate = new();

    /// <summary>Raised on a background thread when an mstsc window closes.</summary>
    public event Action<RunningSession>? SessionEnded;
    public event Action? SessionsChanged;

    public IReadOnlyList<RunningSession> Running { get { lock (_gate) return _running.ToList(); } }

    public RunningSession? Newest => Running.OrderByDescending(s => s.Started).FirstOrDefault();

    /// <summary>
    /// RDP monitor IDs for the profile, main display first. Returns null for "single monitor".
    /// </summary>
    public static List<int>? ResolveMonitorIds(Profile profile, List<LocalMonitor> monitors)
    {
        var d = profile.Display;
        int? IdFor(string device)
        {
            var sel = d.Monitors.FirstOrDefault(m => m.DeviceName == device);
            if (sel?.RdpIdOverride is int o) return o;
            return monitors.FirstOrDefault(m => m.DeviceName == device)?.Index;
        }

        List<(string device, int id)> chosen;
        if (d.UseAllMonitors)
            chosen = monitors.Select(m => (m.DeviceName, IdFor(m.DeviceName) ?? m.Index)).ToList();
        else
            chosen = d.Monitors
                .Where(s => monitors.Any(m => m.DeviceName == s.DeviceName))   // only what's plugged in now
                .Select(s => (s.DeviceName, IdFor(s.DeviceName)!.Value)).ToList();

        if (chosen.Count == 0) return null;
        if (d.MainMonitor is string main)
            chosen = chosen.OrderByDescending(c => c.device == main).ToList();
        return chosen.Select(c => c.id).Distinct().ToList();
    }

    public async Task<RunningSession> ConnectAsync(Profile profile, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(profile.Host)) throw new InvalidOperationException("Enter the computer's name or IP address first.");

        // 1. Wake-on-LAN
        var n = profile.Network;
        if (n.WakeOnLan && !string.IsNullOrWhiteSpace(n.MacAddress))
        {
            progress?.Report($"Checking if {profile.Host} is awake…");
            if (!await WakeOnLan.IsReachableAsync(profile.Host, profile.Port, TimeSpan.FromSeconds(2), ct))
            {
                progress?.Report($"Waking {profile.Host}…");
                await WakeOnLan.SendAsync(n.MacAddress, n.BroadcastAddress, n.WakePort);
                var up = await WakeOnLan.WaitForHostAsync(profile.Host, profile.Port, TimeSpan.FromSeconds(Math.Max(5, n.WaitForHostSeconds)),
                    new Progress<int>(s => progress?.Report($"Waiting for {profile.Host} to wake up… {s}s")), ct);
                if (!up) throw new InvalidOperationException($"{profile.Host} didn't wake up in {n.WaitForHostSeconds} seconds.");
                progress?.Report($"{profile.Host} is awake.");
                await Task.Delay(1500, ct); // give Remote Desktop a moment after the port opens
            }
        }

        // 2. Main display: optional local primary swap
        string? restorePrimary = null;
        var d = profile.Display;
        if (d.SwapLocalPrimary && d.MainMonitor is string main && d.Mode == DisplayMode.FullScreen
            && profile.Program.Mode != ProgramMode.RemoteApp)
        {
            var current = PrimaryDisplay.CurrentPrimary();
            if (current != null && current != main)
            {
                progress?.Report("Switching this PC's main display…");
                if (PrimaryDisplay.TrySetPrimary(main, out var err)) restorePrimary = current;
                else progress?.Report("Couldn't switch main display: " + err);
                await Task.Delay(800, ct); // let Windows settle before mstsc reads the layout
            }
        }

        // 3. .rdp file (monitor IDs are read after any primary swap; enumeration can change)
        string file;
        Process process;
        try
        {
            var ids = ResolveMonitorIds(profile, Displays.GetMonitors());
            Directory.CreateDirectory(AppPaths.Sessions);
            file = Path.Combine(AppPaths.Sessions, SafeName(profile) + ".rdp");
            await File.WriteAllTextAsync(file, RdpFileBuilder.Build(profile, ids), Encoding.Unicode, ct);

            progress?.Report($"Connecting to {profile.Host}…");
            var mstsc = Path.Combine(Environment.SystemDirectory, "mstsc.exe");
            process = Process.Start(new ProcessStartInfo(mstsc, $"\"{file}\"") { UseShellExecute = false })
                      ?? throw new InvalidOperationException("Couldn't start mstsc.exe.");
        }
        catch
        {
            if (restorePrimary != null) PrimaryDisplay.TrySetPrimary(restorePrimary, out _);
            throw;
        }

        var session = new RunningSession { Profile = profile, Process = process, PrimaryToRestore = restorePrimary, RdpFile = file };
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => OnExited(session);
        lock (_gate) _running.Add(session);
        SessionsChanged?.Invoke();
        return session;
    }

    private void OnExited(RunningSession session)
    {
        lock (_gate) _running.Remove(session);
        if (session.PrimaryToRestore is string original)
            PrimaryDisplay.TrySetPrimary(original, out _);
        try { File.Delete(session.RdpFile); } catch { }
        SessionsChanged?.Invoke();
        SessionEnded?.Invoke(session);
    }

    /// <summary>Asks the host helper to move the session to the laptop's own screen, unlocked.</summary>
    public async Task<string> LeaveUnlockedAsync(Profile profile, CancellationToken ct = default)
    {
        var h = profile.Helper;
        if (!h.Enabled) throw new InvalidOperationException($"The host helper isn't turned on for \"{profile}\". Set it up in the Host helper tab.");
        var key = Dpapi.TryUnprotect(h.ProtectedKey) ?? throw new InvalidOperationException("No pairing key saved for this profile.");
        var address = string.IsNullOrWhiteSpace(h.Address) ? profile.Host : h.Address;

        foreach (var s in Running.Where(s => s.Profile.Id == profile.Id)) s.LeftUnlocked = true;
        using var client = new HelperClient(address, h.Port, key);
        var res = await client.LeaveUnlockedAsync(string.IsNullOrWhiteSpace(profile.Username) ? null : profile.Username, ct);
        return res.Message;
    }

    public static async Task<HelperStatus> TestHelperAsync(Profile profile, string? plainKey = null, CancellationToken ct = default)
    {
        var h = profile.Helper;
        var key = plainKey ?? Dpapi.TryUnprotect(h.ProtectedKey) ?? throw new InvalidOperationException("Enter the pairing key first.");
        var address = string.IsNullOrWhiteSpace(h.Address) ? profile.Host : h.Address;
        if (string.IsNullOrWhiteSpace(address)) throw new InvalidOperationException("Enter the computer's address first.");
        using var client = new HelperClient(address, h.Port, key);
        return await client.GetStatusAsync(ct);
    }

    private static string SafeName(Profile p)
    {
        var name = new string(p.ToString().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return (name.Length > 0 ? name : "session") + "-" + p.Id[..8];
    }
}
