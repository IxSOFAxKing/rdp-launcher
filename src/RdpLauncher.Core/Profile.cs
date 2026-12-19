namespace RdpLauncher.Core;

/// <summary>Where the remote computer's sound plays (RDP "audiomode").</summary>
public enum AudioPlayback { ThisDevice = 0, RemoteComputer = 1, DoNotPlay = 2 }

/// <summary>Where Windows key combinations such as Alt+Tab go (RDP "keyboardhook").</summary>
public enum KeyboardCombos { ThisDevice = 0, RemoteComputer = 1, FullScreenOnly = 2 }

public enum DisplayMode { FullScreen, Windowed }

/// <summary>RDP "connection type" values.</summary>
public enum ConnectionQuality { AutoDetect = 7, Lan = 6, Wan = 5, HighSpeedBroadband = 4, LowSpeedBroadband = 2, Modem = 1 }

public enum DriveSharing { None, All, Selected }

public enum ProgramMode { FullDesktop, RemoteApp, StartProgram }

/// <summary>RDP "gatewayusagemethod" values.</summary>
public enum GatewayUsage { DoNotUse = 4, Always = 1, IfDirectFails = 2 }

/// <summary>Which FreeRDP program the Linux client runs.</summary>
public enum FreeRdpClient { Auto, Sdl, X11 }

/// <summary>How FreeRDP treats the remote computer's certificate (Linux).</summary>
public enum CertificateMode { TrustFirstUse, Ignore }

/// <summary>
/// One saved connection. This is also the shared profile format used by the
/// Windows and Android clients (see docs/profile-format.md). Secrets are never
/// part of an exported profile.
/// </summary>
public sealed class Profile
{
    public int FormatVersion { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New connection";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 3389;
    public string Username { get; set; } = "";
    public bool AdminSession { get; set; }

    public DisplaySettings Display { get; set; } = new();
    public AudioSettings Audio { get; set; } = new();
    public DeviceSettings Devices { get; set; } = new();
    public KeyboardCombos Keyboard { get; set; } = KeyboardCombos.FullScreenOnly;
    public PerformanceSettings Performance { get; set; } = new();
    public ProgramSettings Program { get; set; } = new();
    public NetworkSettings Network { get; set; } = new();
    public HelperSettings Helper { get; set; } = new();
    public LinuxSettings Linux { get; set; } = new();

    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? Host : Name;
}

public sealed class MonitorSelection
{
    /// <summary>Windows device name of the local monitor, e.g. \\.\DISPLAY1.</summary>
    public string DeviceName { get; set; } = "";
    /// <summary>Human label saved for display only, e.g. "3440×1440".</summary>
    public string Label { get; set; } = "";
    /// <summary>Optional manual RDP monitor ID (from "mstsc /l") if the automatic one is wrong.</summary>
    public int? RdpIdOverride { get; set; }
}

public sealed class DisplaySettings
{
    /// <summary>Use every local monitor. When false, only <see cref="Monitors"/> are used.</summary>
    public bool UseAllMonitors { get; set; }
    public List<MonitorSelection> Monitors { get; set; } = new();
    /// <summary>Device name of the monitor that should be the remote computer's main display.</summary>
    public string? MainMonitor { get; set; }
    /// <summary>Backup method: temporarily make the main monitor this PC's primary while connected.</summary>
    public bool SwapLocalPrimary { get; set; }
    public DisplayMode Mode { get; set; } = DisplayMode.FullScreen;
    public int WindowWidth { get; set; } = 1600;
    public int WindowHeight { get; set; } = 900;
    public bool DynamicResolution { get; set; } = true;
    public bool SmartSizing { get; set; }
    /// <summary>Remote scaling percent (100–500). Null = match this device.</summary>
    public int? ScalePercent { get; set; }
    public int ColorDepth { get; set; } = 32;
    public bool ShowConnectionBar { get; set; } = true;
    public bool PinConnectionBar { get; set; }
}

public sealed class AudioSettings
{
    public AudioPlayback Playback { get; set; } = AudioPlayback.ThisDevice;
    public bool Microphone { get; set; }
}

public sealed class DeviceSettings
{
    public bool Clipboard { get; set; } = true;
    public bool Printers { get; set; }
    public bool SmartCards { get; set; }
    public bool ComPorts { get; set; }
    public DriveSharing Drives { get; set; } = DriveSharing.None;
    /// <summary>Drive letters to share when <see cref="Drives"/> is Selected, e.g. ["C", "D"] (Windows client).</summary>
    public List<string> DriveLetters { get; set; } = new();
    /// <summary>Folders to share when <see cref="Drives"/> is Selected, e.g. ["/home/adam"] (Linux client).</summary>
    public List<string> DrivePaths { get; set; } = new();
    public bool Cameras { get; set; }
    public bool UsbDevices { get; set; }
    public bool Location { get; set; }
}

public sealed class PerformanceSettings
{
    public ConnectionQuality Quality { get; set; } = ConnectionQuality.AutoDetect;
    public bool Wallpaper { get; set; } = true;
    public bool FontSmoothing { get; set; } = true;
    public bool DesktopComposition { get; set; } = true;
    public bool WindowContentsWhileDragging { get; set; } = true;
    public bool MenuAnimations { get; set; } = true;
    public bool VisualStyles { get; set; } = true;
    public bool BitmapCaching { get; set; } = true;
    public bool Compression { get; set; } = true;
}

public sealed class ProgramSettings
{
    public ProgramMode Mode { get; set; } = ProgramMode.FullDesktop;
    /// <summary>Full path of the program on the remote computer.</summary>
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
}

public sealed class NetworkSettings
{
    public bool WakeOnLan { get; set; }
    public string MacAddress { get; set; } = "";
    public string BroadcastAddress { get; set; } = "255.255.255.255";
    public int WakePort { get; set; } = 9;
    public int WaitForHostSeconds { get; set; } = 90;
    public bool AutoReconnect { get; set; } = true;
    public int ReconnectRetries { get; set; } = 20;
    public bool AskToReconnect { get; set; } = true;
    public string GatewayHost { get; set; } = "";
    public GatewayUsage GatewayUsage { get; set; } = GatewayUsage.DoNotUse;
}

public sealed class HelperSettings
{
    public bool Enabled { get; set; }
    /// <summary>Helper address. Empty = same as the profile's host.</summary>
    public string Address { get; set; } = "";
    public int Port { get; set; } = HelperProtocol.DefaultPort;
    /// <summary>Pairing key, protected by the platform (DPAPI on Windows). Never exported.</summary>
    public string? ProtectedKey { get; set; }
}

/// <summary>Settings only the Linux (FreeRDP) client uses.</summary>
public sealed class LinuxSettings
{
    public FreeRdpClient Client { get; set; } = FreeRdpClient.Auto;
    public CertificateMode Certificate { get; set; } = CertificateMode.TrustFirstUse;
    /// <summary>Extra FreeRDP options, one per line, added at the end.</summary>
    public string ExtraArguments { get; set; } = "";
}
