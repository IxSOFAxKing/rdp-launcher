using System.Diagnostics;
using RdpLauncher.App.Platform;
using RdpLauncher.Core;

namespace RdpLauncher.App.Services;

public sealed class RunningSession
{
    public required Profile Profile { get; init; }
    public required Process Process { get; init; }
    public DateTime Started { get; } = DateTime.Now;
    public string? PrimaryToRestore { get; set; }
    public bool LeftUnlocked { get; set; }
}

/// <summary>Starts sessions (mstsc or FreeRDP), tracks them, and handles "leave unlocked".</summary>
public sealed class SessionManager
{
    private readonly IPlatform _platform;
    private readonly List<RunningSession> _running = new();
    private readonly object _gate = new();

    /// <summary>Raised on a background thread when a session window closes.</summary>
    public event Action<RunningSession, string?>? SessionEnded;
    public event Action? SessionsChanged;

    public SessionManager(IPlatform platform) => _platform = platform;

    public IReadOnlyList<RunningSession> Running { get { lock (_gate) return _running.ToList(); } }
    public RunningSession? Newest => Running.OrderByDescending(s => s.Started).FirstOrDefault();

    /// <param name="askPassword">Called on Linux when no password is saved. Return null to cancel.</param>
    public async Task<RunningSession?> ConnectAsync(Profile profile, Func<Profile, Task<string?>> askPassword,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(profile.Host)) throw new InvalidOperationException("Enter the computer's name or IP address first.");
        if (_platform.CheckClientInstalled(profile) is string missing) throw new InvalidOperationException(missing);

        // Password first, so nothing else changes if the user cancels.
        string? password = null;
        if (_platform.PassesPasswordToClient)
        {
            password = _platform.GetPassword(profile) ?? await askPassword(profile);
            if (password is null) return null;
        }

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
                await Task.Delay(1500, ct);
            }
        }

        // 2. Main display: switch this device's main display while connected, if needed.
        var monitors = await Task.Run(() => _platform.GetMonitors(profile), ct);
        var d = profile.Display;
        string? restorePrimary = null;
        var fullScreenDesktop = d.Mode == DisplayMode.FullScreen && profile.Program.Mode != ProgramMode.RemoteApp;
        if (fullScreenDesktop && (d.SwapLocalPrimary || _platform.SwitchMainDisplayByDefault)
            && MonitorResolver.MainDevice(profile, monitors) is string main)
        {
            var current = monitors.FirstOrDefault(m => m.IsPrimary)?.DeviceName;
            if (current != null && current != main)
            {
                progress?.Report("Switching this device's main display…");
                if (_platform.TrySetPrimary(main, out var err))
                {
                    restorePrimary = current;
                    await Task.Delay(1000, ct); // let the desktop settle before the client reads the layout
                    monitors = await Task.Run(() => _platform.GetMonitors(profile), ct);
                }
                else progress?.Report("Couldn't switch the main display: " + err);
            }
        }

        // 3. Start the client
        Process process;
        try
        {
            var ids = MonitorResolver.ResolveIds(profile, monitors);
            progress?.Report($"Connecting to {profile.Host}…");
            process = _platform.StartSession(profile, ids, password);
        }
        catch
        {
            if (restorePrimary != null) _platform.TrySetPrimary(restorePrimary, out _);
            throw;
        }

        var session = new RunningSession { Profile = profile, Process = process, PrimaryToRestore = restorePrimary };
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => OnExited(session);
        lock (_gate) _running.Add(session);
        SessionsChanged?.Invoke();
        if (process.HasExited) OnExited(session);
        return session;
    }

    private void OnExited(RunningSession session)
    {
        lock (_gate) { if (!_running.Remove(session)) return; }
        if (session.PrimaryToRestore is string original) _platform.TrySetPrimary(original, out _);

        string? problem = null;
        try
        {
            var quick = DateTime.Now - session.Started < TimeSpan.FromSeconds(20);
            if (quick && !session.LeftUnlocked && session.Process.ExitCode != 0)
                problem = _platform.LastSessionOutput(session.Profile);
        }
        catch { }

        SessionsChanged?.Invoke();
        SessionEnded?.Invoke(session, problem);
    }

    /// <summary>Asks the host helper to move the session to the host's own screen, unlocked.</summary>
    public async Task<string> LeaveUnlockedAsync(Profile profile, CancellationToken ct = default)
    {
        var h = profile.Helper;
        if (!h.Enabled) throw new InvalidOperationException($"The host helper isn't turned on for \"{profile}\". Set it up in the Host helper tab.");
        var key = _platform.UnprotectHelperKey(profile) ?? throw new InvalidOperationException("No pairing key saved for this connection.");
        var address = string.IsNullOrWhiteSpace(h.Address) ? profile.Host : h.Address;

        var mine = Running.Where(s => s.Profile.Id == profile.Id).ToList();
        foreach (var s in mine) s.LeftUnlocked = true;
        try
        {
            using var client = new HelperClient(address, h.Port, key);
            var res = await client.LeaveUnlockedAsync(string.IsNullOrWhiteSpace(profile.Username) ? null : profile.Username, ct);
            return res.Message;
        }
        catch
        {
            foreach (var s in mine) s.LeftUnlocked = false;
            throw;
        }
    }

    public async Task<HelperStatus> TestHelperAsync(Profile profile, string? plainKey = null, CancellationToken ct = default)
    {
        var h = profile.Helper;
        var key = plainKey ?? _platform.UnprotectHelperKey(profile) ?? throw new InvalidOperationException("Enter the pairing key first.");
        var address = string.IsNullOrWhiteSpace(h.Address) ? profile.Host : h.Address;
        if (string.IsNullOrWhiteSpace(address)) throw new InvalidOperationException("Enter the computer's address first.");
        using var client = new HelperClient(address, h.Port, key);
        return await client.GetStatusAsync(ct);
    }
}
