using RdpLauncher.Core;

namespace RdpLauncher.Host;

/// <summary>Chooses which session "leave unlocked" should move to the laptop's own screen.</summary>
public static class SessionPicker
{
    /// <summary>
    /// Prefers an active Remote Desktop session; falls back to a disconnected one, so the
    /// command also works after the RDP window was already closed.
    /// </summary>
    public static HelperSession? Pick(IEnumerable<HelperSession> sessions, string? user, out string reason)
    {
        var list = sessions.ToList();
        if (!string.IsNullOrWhiteSpace(user))
        {
            var name = user.Contains('\\') ? user[(user.LastIndexOf('\\') + 1)..] : user;
            name = name.Contains('@') ? name[..name.IndexOf('@')] : name;
            list = list.Where(s => string.Equals(s.User, name, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var active = list.Where(s => s.IsRemote && s.State == "Active").ToList();
        if (active.Count == 1) { reason = "active remote session"; return active[0]; }
        if (active.Count > 1) { reason = "more than one active remote session; set the user name in the profile"; return null; }

        var disconnected = list.Where(s => s.State == "Disconnected").ToList();
        if (disconnected.Count == 1) { reason = "disconnected session"; return disconnected[0]; }
        if (disconnected.Count > 1) { reason = "more than one disconnected session; set the user name in the profile"; return null; }

        reason = "no remote or disconnected session found";
        return null;
    }
}
