using System.Text;

namespace RdpLauncher.Core;

/// <summary>
/// Turns a <see cref="Profile"/> into the contents of a .rdp file for mstsc.exe.
/// Reference: https://learn.microsoft.com/windows-server/remote/remote-desktop-services/clients/rdp-files
/// </summary>
public static class RdpFileBuilder
{
    /// <param name="profile">The connection.</param>
    /// <param name="monitorIds">
    /// RDP monitor IDs to use, main display first (mstsc makes the first listed monitor
    /// the remote main display). Null or empty with UseAllMonitors=false = single monitor.
    /// </param>
    public static string Build(Profile profile, IReadOnlyList<int>? monitorIds = null)
    {
        var sb = new StringBuilder();
        void S(string key, string value) => sb.Append(key).Append(":s:").Append(Clean(value)).Append("\r\n");
        void I(string key, int value) => sb.Append(key).Append(":i:").Append(value).Append("\r\n");
        void B(string key, bool value) => I(key, value ? 1 : 0);

        if (string.IsNullOrWhiteSpace(profile.Host))
            throw new ArgumentException("The profile has no host.");

        var address = profile.Port is 3389 or <= 0 ? profile.Host.Trim() : $"{profile.Host.Trim()}:{profile.Port}";
        S("full address", address);
        if (!string.IsNullOrWhiteSpace(profile.Username)) S("username", profile.Username.Trim());
        B("administrative session", profile.AdminSession);
        I("prompt for credentials", 0);
        I("authentication level", 2);
        I("enablecredsspsupport", 1);

        // Display
        var d = profile.Display;
        var remoteApp = profile.Program.Mode == ProgramMode.RemoteApp;
        I("screen mode id", d.Mode == DisplayMode.FullScreen ? 2 : 1);
        if (d.Mode == DisplayMode.Windowed)
        {
            I("desktopwidth", Math.Clamp(d.WindowWidth, 200, 8192));
            I("desktopheight", Math.Clamp(d.WindowHeight, 200, 8192));
        }
        var ids = monitorIds?.Distinct().ToList() ?? new List<int>();
        var multi = !remoteApp && d.Mode == DisplayMode.FullScreen && (d.UseAllMonitors || ids.Count > 1);
        B("use multimon", multi);
        if (!remoteApp && d.Mode == DisplayMode.FullScreen && ids.Count > 0 && (!d.UseAllMonitors || d.MainMonitor != null))
            S("selectedmonitors", string.Join(",", ids));
        B("dynamic resolution", d.DynamicResolution);
        B("smart sizing", d.SmartSizing);
        if (d.ScalePercent is int scale)
        {
            I("desktopscalefactor", Math.Clamp(scale, 100, 500));
            I("devicescalefactor", 100);
        }
        I("session bpp", d.ColorDepth is 15 or 16 or 24 or 32 ? d.ColorDepth : 32);
        B("displayconnectionbar", d.ShowConnectionBar);
        B("pinconnectionbar", d.ShowConnectionBar && d.PinConnectionBar);

        // Audio
        I("audiomode", (int)profile.Audio.Playback);
        B("audiocapturemode", profile.Audio.Microphone);

        // Devices
        var dev = profile.Devices;
        B("redirectclipboard", dev.Clipboard);
        B("redirectprinters", dev.Printers);
        B("redirectsmartcards", dev.SmartCards);
        B("redirectcomports", dev.ComPorts);
        S("drivestoredirect", dev.Drives switch
        {
            DriveSharing.All => "*",
            DriveSharing.Selected => string.Concat(dev.DriveLetters
                .Select(l => l.Trim().TrimEnd(':', '\\').ToUpperInvariant())
                .Where(l => l.Length == 1 && char.IsLetter(l[0]))
                .Distinct()
                .Select(l => l + ":\\;")),
            _ => "",
        });
        S("camerastoredirect", dev.Cameras ? "*" : "");
        S("usbdevicestoredirect", dev.UsbDevices ? "*" : "");
        B("redirectlocation", dev.Location);

        // Keyboard
        I("keyboardhook", (int)profile.Keyboard);

        // Performance
        var p = profile.Performance;
        I("connection type", (int)p.Quality);
        B("networkautodetect", p.Quality == ConnectionQuality.AutoDetect);
        B("bandwidthautodetect", true);
        B("disable wallpaper", !p.Wallpaper);
        B("allow font smoothing", p.FontSmoothing);
        B("allow desktop composition", p.DesktopComposition);
        B("disable full window drag", !p.WindowContentsWhileDragging);
        B("disable menu anims", !p.MenuAnimations);
        B("disable themes", !p.VisualStyles);
        B("bitmapcachepersistenable", p.BitmapCaching);
        B("compression", p.Compression);

        // Reconnect
        var n = profile.Network;
        B("autoreconnection enabled", n.AutoReconnect);
        if (n.AutoReconnect) I("autoreconnect max retries", Math.Clamp(n.ReconnectRetries, 1, 100));

        // Gateway
        if (!string.IsNullOrWhiteSpace(n.GatewayHost) && n.GatewayUsage != GatewayUsage.DoNotUse)
        {
            S("gatewayhostname", n.GatewayHost.Trim());
            I("gatewayusagemethod", (int)n.GatewayUsage);
            I("gatewaycredentialssource", 4);
            I("gatewayprofileusagemethod", 1);
        }
        else
        {
            I("gatewayusagemethod", (int)GatewayUsage.DoNotUse);
        }

        // Programs
        var prog = profile.Program;
        if (prog.Mode == ProgramMode.RemoteApp && !string.IsNullOrWhiteSpace(prog.Path))
        {
            I("remoteapplicationmode", 1);
            S("remoteapplicationprogram", prog.Path.Trim());
            S("remoteapplicationname", System.IO.Path.GetFileNameWithoutExtension(prog.Path.Trim().Replace('\\', '/')));
            if (!string.IsNullOrWhiteSpace(prog.Arguments)) S("remoteapplicationcmdline", prog.Arguments.Trim());
            I("disableremoteappcapscheck", 1);
        }
        else if (prog.Mode == ProgramMode.StartProgram && !string.IsNullOrWhiteSpace(prog.Path))
        {
            var path = prog.Path.Trim();
            var shell = path.Contains(' ') ? $"\"{path}\"" : path;
            if (!string.IsNullOrWhiteSpace(prog.Arguments)) shell += " " + prog.Arguments.Trim();
            S("alternate shell", shell);
            if (!string.IsNullOrWhiteSpace(prog.WorkingDirectory)) S("shell working directory", prog.WorkingDirectory.Trim());
        }

        return sb.ToString();
    }

    private static string Clean(string value) => value.Replace("\r", "").Replace("\n", "");
}
