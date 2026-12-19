using System.Runtime.InteropServices;
using RdpLauncher.Core;

namespace RdpLauncher.App.Platform.Windows;

/// <summary>Lists monitors with EnumDisplayMonitors. Bounds are real pixels (the app is per-monitor DPI aware).</summary>
public static class Displays
{
    /// <summary>
    /// Monitors in Windows enumeration order. The position in that order is used as the RDP
    /// monitor ID (what "mstsc /l" shows); profiles can override it if a PC numbers them differently.
    /// </summary>
    public static List<LocalMonitor> GetMonitors()
    {
        var handles = new List<IntPtr>();
        MonitorEnumProc callback = (IntPtr h, IntPtr hdc, ref RECT rc, IntPtr data) => { handles.Add(h); return true; };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        var result = new List<LocalMonitor>();
        foreach (var h in handles)
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(h, ref info)) continue;
            var r = info.rcMonitor;
            result.Add(new LocalMonitor(result.Count, info.szDevice, ModelName(info.szDevice),
                r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, (info.dwFlags & 1) != 0));
        }
        return result;
    }

    private static string ModelName(string deviceName)
    {
        var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        if (EnumDisplayDevices(deviceName, 0, ref dd, 0) && !string.IsNullOrWhiteSpace(dd.DeviceString))
            return dd.DeviceString.Trim();
        return deviceName.Replace(@"\\.\", "");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")]
    private static extern bool EnumDisplayDevices(string? device, int devNum, ref DISPLAY_DEVICE displayDevice, int flags);
}
