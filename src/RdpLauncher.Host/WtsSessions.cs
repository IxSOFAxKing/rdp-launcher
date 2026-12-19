using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using RdpLauncher.Core;

namespace RdpLauncher.Host;

/// <summary>Lists Windows logon sessions with the Remote Desktop Services (WTS) API.</summary>
[SupportedOSPlatform("windows")]
internal static class WtsSessions
{
    private enum WtsConnectState { Active, Connected, ConnectQuery, Shadow, Disconnected, Idle, Listen, Reset, Down, Init }
    private enum WtsInfoClass { UserName = 5, DomainName = 7 }

    [StructLayout(LayoutKind.Sequential)]
    private struct WTS_SESSION_INFO
    {
        public int SessionId;
        public IntPtr pWinStationName;
        public WtsConnectState State;
    }

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, WtsInfoClass infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    public static List<HelperSession> List()
    {
        var result = new List<HelperSession>();
        if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out var buffer, out var count))
            throw new InvalidOperationException($"WTSEnumerateSessions failed ({Marshal.GetLastWin32Error()}).");
        try
        {
            var size = Marshal.SizeOf<WTS_SESSION_INFO>();
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WTS_SESSION_INFO>(buffer + i * size);
                var station = Marshal.PtrToStringUni(info.pWinStationName) ?? "";
                var user = Query(info.SessionId, WtsInfoClass.UserName);
                if (string.IsNullOrEmpty(user)) continue; // services session, listeners, empty console
                result.Add(new HelperSession
                {
                    Id = info.SessionId,
                    User = user,
                    Domain = Query(info.SessionId, WtsInfoClass.DomainName),
                    Station = station,
                    State = info.State.ToString(),
                    IsRemote = station.StartsWith("RDP-Tcp", StringComparison.OrdinalIgnoreCase),
                });
            }
        }
        finally { WTSFreeMemory(buffer); }
        return result;
    }

    private static string Query(int sessionId, WtsInfoClass cls)
    {
        if (!WTSQuerySessionInformationW(IntPtr.Zero, sessionId, cls, out var buf, out _)) return "";
        try { return Marshal.PtrToStringUni(buf) ?? ""; }
        finally { WTSFreeMemory(buf); }
    }
}
