using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace RdpLauncher.Windows.Native;

/// <summary>A monitor attached to this PC. Bounds are in real pixels.</summary>
public sealed record LocalMonitor(int Index, string DeviceName, string Model, int X, int Y, int Width, int Height, bool IsPrimary)
{
    public string Resolution => $"{Width}×{Height}";
    public string Describe() => $"{Index + 1}: {Model} {Resolution}{(IsPrimary ? " (this PC's main)" : "")}";
}

public static class Displays
{
    /// <summary>
    /// Monitors in Windows enumeration order. The index is used as the RDP monitor ID
    /// (what "mstsc /l" shows); a profile can override it if a PC numbers them differently.
    /// </summary>
    public static List<LocalMonitor> GetMonitors() =>
        Forms.Screen.AllScreens.Select((s, i) => new LocalMonitor(
            i, s.DeviceName, ModelName(s.DeviceName),
            s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height, s.Primary)).ToList();

    private static string ModelName(string deviceName)
    {
        var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        if (EnumDisplayDevices(deviceName, 0, ref dd, 0) && !string.IsNullOrWhiteSpace(dd.DeviceString))
            return dd.DeviceString.Trim();
        return deviceName.Replace(@"\\.\", "");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern bool EnumDisplayDevices(string? device, int devNum, ref DISPLAY_DEVICE displayDevice, int flags);
}
