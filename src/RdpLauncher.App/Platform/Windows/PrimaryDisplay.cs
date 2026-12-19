using System.Runtime.InteropServices;

namespace RdpLauncher.App.Platform.Windows;

/// <summary>
/// Changes which local monitor is Windows' primary display. Used as the backup way to pick
/// the remote main display: RDP gives the remote computer this PC's primary as its main.
/// Moving the primary means shifting every monitor so the new primary sits at (0,0).
/// </summary>
public static class PrimaryDisplay
{
    private const int ENUM_CURRENT_SETTINGS = -1;
    private const int DM_POSITION = 0x20;
    private const uint CDS_UPDATEREGISTRY = 0x01;
    private const uint CDS_SET_PRIMARY = 0x10;
    private const uint CDS_NORESET = 0x10000000;
    private const int DISP_CHANGE_SUCCESSFUL = 0;

    public static string? CurrentPrimary() => Displays.GetMonitors().FirstOrDefault(m => m.IsPrimary)?.DeviceName;

    /// <summary>Makes <paramref name="deviceName"/> the primary display, keeping the layout.</summary>
    public static bool TrySetPrimary(string deviceName, out string error)
    {
        error = "";
        var monitors = Displays.GetMonitors();
        var target = monitors.FirstOrDefault(m => m.DeviceName == deviceName);
        if (target is null) { error = "That monitor isn't connected."; return false; }
        if (target.IsPrimary) return true;

        int dx = target.X, dy = target.Y;
        // Primary first, then the rest.
        foreach (var m in monitors.OrderByDescending(m => m.DeviceName == deviceName))
        {
            var dm = NewDevMode();
            if (!EnumDisplaySettings(m.DeviceName, ENUM_CURRENT_SETTINGS, ref dm))
            { error = $"Couldn't read settings for {m.DeviceName}."; return false; }
            dm.dmFields = DM_POSITION;
            dm.dmPositionX = m.X - dx;
            dm.dmPositionY = m.Y - dy;
            var flags = CDS_UPDATEREGISTRY | CDS_NORESET | (m.DeviceName == deviceName ? CDS_SET_PRIMARY : 0);
            var r = ChangeDisplaySettingsEx(m.DeviceName, ref dm, IntPtr.Zero, flags, IntPtr.Zero);
            if (r != DISP_CHANGE_SUCCESSFUL) { error = $"Windows refused the change for {m.DeviceName} (code {r})."; return false; }
        }
        var apply = ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        if (apply != DISP_CHANGE_SUCCESSFUL) { error = $"Windows couldn't apply the layout (code {apply})."; return false; }
        return true;
    }

    private static DEVMODE NewDevMode() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>() };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DEVMODE devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, IntPtr devMode, IntPtr hwnd, uint flags, IntPtr lParam);
}
