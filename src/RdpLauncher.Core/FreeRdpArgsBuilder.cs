namespace RdpLauncher.Core;

/// <summary>
/// Turns a <see cref="Profile"/> into FreeRDP 3 options for the Linux client. The options are fed
/// to FreeRDP with "/args-from:stdin" (one per line), so the password never shows in the process list.
/// Reference: man xfreerdp3 / sdl-freerdp3.
/// </summary>
public static class FreeRdpArgsBuilder
{
    /// <param name="profile">The connection.</param>
    /// <param name="monitorIds">FreeRDP monitor IDs to use (main first), or null for a single screen.</param>
    /// <param name="password">Password from the keyring, or null.</param>
    public static List<string> Build(Profile profile, IReadOnlyList<int>? monitorIds, string? password)
    {
        if (string.IsNullOrWhiteSpace(profile.Host)) throw new ArgumentException("The profile has no host.");
        var a = new List<string>();
        void Add(string arg) => a.Add(arg.Replace("\r", "").Replace("\n", ""));
        void Flag(string name, bool on) => Add((on ? "+" : "-") + name);

        Add("/v:" + profile.Host.Trim());
        if (profile.Port is > 0 and not 3389) Add("/port:" + profile.Port);
        if (!string.IsNullOrWhiteSpace(profile.Username)) Add("/u:" + profile.Username.Trim());
        if (!string.IsNullOrEmpty(password)) Add("/p:" + password);
        if (profile.AdminSession) Add("/admin");
        Add("/title:" + profile);
        Add("/wm-class:rdp-launcher");
        Add(profile.Linux.Certificate == CertificateMode.Ignore ? "/cert:ignore" : "/cert:tofu");

        // Display
        var d = profile.Display;
        var remoteApp = profile.Program.Mode == ProgramMode.RemoteApp && !string.IsNullOrWhiteSpace(profile.Program.Path);
        var fullScreen = d.Mode == DisplayMode.FullScreen && !remoteApp;
        var ids = monitorIds?.Distinct().ToList() ?? new List<int>();
        if (fullScreen)
        {
            Add("/f");
            if (d.UseAllMonitors || ids.Count > 1) Add("/multimon");
            if (ids.Count > 0 && (!d.UseAllMonitors || d.MainMonitor != null)) Add("/monitors:" + string.Join(",", ids));
        }
        else if (!remoteApp)
        {
            Add($"/size:{Math.Clamp(d.WindowWidth, 200, 8192)}x{Math.Clamp(d.WindowHeight, 200, 8192)}");
        }
        if (d.DynamicResolution && !remoteApp) Add("+dynamic-resolution");
        if (d.SmartSizing && !remoteApp && !d.DynamicResolution) Add("/smart-sizing");
        if (d.ScalePercent is int scale) Add("/scale-desktop:" + Math.Clamp(scale, 100, 500));
        Add("/bpp:" + (d.ColorDepth is 15 or 16 or 24 or 32 ? d.ColorDepth : 32));
        if (d.ShowConnectionBar && fullScreen)
            Add($"/floatbar:sticky:{(d.PinConnectionBar ? "on" : "off")},default:visible,show:fullscreen");

        // Audio
        switch (profile.Audio.Playback)
        {
            case AudioPlayback.ThisDevice: Add("/sound"); break;
            case AudioPlayback.RemoteComputer: Add("/audio-mode:server"); break;
            case AudioPlayback.DoNotPlay: Add("/audio-mode:none"); break;
        }
        if (profile.Audio.Microphone) Add("/microphone");

        // Devices
        var dev = profile.Devices;
        Flag("clipboard", dev.Clipboard);
        if (dev.Printers) Add("/printer");
        if (dev.SmartCards) Add("/smartcard");
        if (dev.ComPorts) Add("/serial");
        if (dev.UsbDevices) Add("/usb:auto");
        if (dev.Cameras) Add("/dvc:rdpecam");
        switch (dev.Drives)
        {
            case DriveSharing.All:
                Add("+drives");
                break;
            case DriveSharing.Selected:
                foreach (var path in dev.DrivePaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct())
                {
                    var trimmed = path.Trim();
                    var name = Path.GetFileName(trimmed.TrimEnd('/'));
                    if (string.IsNullOrEmpty(name)) name = "root";
                    Add($"/drive:{name.Replace(",", "_")},{trimmed}");
                }
                break;
        }

        // Keyboard: FreeRDP grabs the keyboard by default while its window has focus.
        var grab = profile.Keyboard switch
        {
            KeyboardCombos.ThisDevice => false,
            KeyboardCombos.FullScreenOnly => fullScreen,
            _ => true,
        };
        if (!grab) Add("-grab-keyboard");

        // Performance
        var p = profile.Performance;
        Add("/network:" + p.Quality switch
        {
            ConnectionQuality.Lan => "lan",
            ConnectionQuality.Wan => "wan",
            ConnectionQuality.HighSpeedBroadband => "broadband-high",
            ConnectionQuality.LowSpeedBroadband => "broadband-low",
            ConnectionQuality.Modem => "modem",
            _ => "auto",
        });
        if (p.Quality != ConnectionQuality.AutoDetect)
        {
            Flag("wallpaper", p.Wallpaper);
            Flag("fonts", p.FontSmoothing);
            Flag("aero", p.DesktopComposition);
            Flag("window-drag", p.WindowContentsWhileDragging);
            Flag("menu-anims", p.MenuAnimations);
            Flag("themes", p.VisualStyles);
        }
        Add("/cache:bitmap:" + (p.BitmapCaching ? "on" : "off"));
        if (!p.Compression) Add("-compression");

        // Reconnect
        var n = profile.Network;
        if (n.AutoReconnect)
        {
            Add("+auto-reconnect");
            Add("/auto-reconnect-max-retries:" + Math.Clamp(n.ReconnectRetries, 1, 1000));
        }

        // Gateway
        if (!string.IsNullOrWhiteSpace(n.GatewayHost) && n.GatewayUsage != GatewayUsage.DoNotUse)
            Add($"/gateway:g:{n.GatewayHost.Trim()}" + (n.GatewayUsage == GatewayUsage.IfDirectFails ? ",usage-method:detect" : ""));

        // Programs
        var prog = profile.Program;
        if (remoteApp)
        {
            var app = $"/app:program:{prog.Path.Trim()},name:{Path.GetFileNameWithoutExtension(prog.Path.Trim().Replace('\\', '/'))}";
            if (!string.IsNullOrWhiteSpace(prog.Arguments)) app += ",cmd:" + prog.Arguments.Trim();
            Add(app);
        }
        else if (prog.Mode == ProgramMode.StartProgram && !string.IsNullOrWhiteSpace(prog.Path))
        {
            var path = prog.Path.Trim();
            var shell = path.Contains(' ') ? $"\"{path}\"" : path;
            if (!string.IsNullOrWhiteSpace(prog.Arguments)) shell += " " + prog.Arguments.Trim();
            Add("/shell:" + shell);
            if (!string.IsNullOrWhiteSpace(prog.WorkingDirectory)) Add("/shell-dir:" + prog.WorkingDirectory.Trim());
        }

        // Anything else the user wants, one option per line.
        foreach (var extra in profile.Linux.ExtraArguments.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
            Add(extra);

        return a;
    }

    /// <summary>Same options with the password hidden, for logs and the "show command" button.</summary>
    public static List<string> Redact(IEnumerable<string> args) =>
        args.Select(x => x.StartsWith("/p:", StringComparison.Ordinal) ? "/p:********" : x).ToList();
}
