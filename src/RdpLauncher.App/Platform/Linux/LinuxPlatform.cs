using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using Avalonia.Threading;
using RdpLauncher.App.Services;
using RdpLauncher.Core;

namespace RdpLauncher.App.Platform.Linux;

/// <summary>
/// Linux (tested target: CachyOS + KDE Plasma 6). Runs FreeRDP 3 (sdl-freerdp3 or xfreerdp3),
/// keeps secrets in the desktop keyring (KDE Wallet / GNOME Keyring) through secret-tool,
/// and uses kscreen-doctor to read and switch the main display.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class LinuxPlatform : IPlatform
{
    private const string App = "rdp-launcher";
    private readonly Dictionary<string, StringBuilder> _sessionOutput = new();

    public bool IsWindows => false;

    // ---------- FreeRDP ----------

    private static readonly string[] SdlNames = { "sdl-freerdp3", "sdl-freerdp" };
    private static readonly string[] X11Names = { "xfreerdp3", "xfreerdp" };

    public static string? FindClient(FreeRdpClient choice)
    {
        IEnumerable<string> names = choice switch
        {
            FreeRdpClient.Sdl => SdlNames,
            FreeRdpClient.X11 => X11Names,
            _ => SdlNames.Concat(X11Names),
        };
        return names.Select(Shell.Which).FirstOrDefault(p => p != null);
    }

    public string? CheckClientInstalled(Profile? p)
    {
        var choice = p?.Linux.Client ?? FreeRdpClient.Auto;
        if (FindClient(choice) != null) return null;
        var which = choice switch { FreeRdpClient.Sdl => "sdl-freerdp3", FreeRdpClient.X11 => "xfreerdp3", _ => "FreeRDP 3" };
        return $"{which} isn't installed. Install it with:  sudo pacman -S freerdp";
    }

    public Process StartSession(Profile p, IReadOnlyList<int>? monitorIds, string? password)
    {
        var client = FindClient(p.Linux.Client) ?? throw new InvalidOperationException(CheckClientInstalled(p));
        var args = FreeRdpArgsBuilder.Build(p, monitorIds, password);

        var psi = new ProcessStartInfo(client)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // All options (including the password) go through stdin, never the command line.
        psi.ArgumentList.Add("/args-from:stdin");

        var output = new StringBuilder();
        lock (_sessionOutput) _sessionOutput[p.Id] = output;
        var log = Path.Combine(AppPaths.Data, "last-session.log");
        Directory.CreateDirectory(AppPaths.Data);
        File.WriteAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {client}\n{string.Join("\n", FreeRdpArgsBuilder.Redact(args))}\n---\n");

        var process = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start " + client);
        void Collect(string? line)
        {
            if (line is null) return;
            lock (output)
            {
                output.AppendLine(line);
                if (output.Length > 20000) output.Remove(0, output.Length - 20000);
            }
            try { File.AppendAllText(log, line + "\n"); } catch { }
        }
        process.OutputDataReceived += (_, e) => Collect(e.Data);
        process.ErrorDataReceived += (_, e) => Collect(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        process.StandardInput.NewLine = "\n";
        foreach (var a in args) process.StandardInput.WriteLine(a);
        process.StandardInput.Close();
        return process;
    }

    public string? LastSessionOutput(Profile p)
    {
        StringBuilder? sb;
        lock (_sessionOutput) _sessionOutput.TryGetValue(p.Id, out sb);
        if (sb is null) return null;
        string text;
        lock (sb) text = sb.ToString();
        // The most useful lines are FreeRDP's errors.
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var errors = lines.Where(l => l.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || l.Contains("failed", StringComparison.OrdinalIgnoreCase)).TakeLast(4).ToList();
        return string.Join("\n", (errors.Count > 0 ? errors : lines.TakeLast(4)).Select(l => l.Trim()));
    }

    public string DescribeCommand(Profile p, IReadOnlyList<int>? monitorIds)
    {
        var client = FindClient(p.Linux.Client) ?? "sdl-freerdp3";
        var args = FreeRdpArgsBuilder.Redact(FreeRdpArgsBuilder.Build(p, monitorIds, HasPassword(p) ? "x" : null));
        return $"{client} /args-from:stdin\n\nwith these options (one per line):\n\n{string.Join("\n", args)}";
    }

    // ---------- screens ----------

    public List<LocalMonitor> GetMonitors(Profile? profile)
    {
        var kscreen = ReadKScreen();
        var client = FindClient(profile?.Linux.Client ?? FreeRdpClient.Auto);
        if (client != null)
        {
            var r = Shell.Run(client, new[] { "/list:monitor" }, timeoutMs: 6000);
            var list = LinuxMonitorParsing.ParseFreeRdpList(r.Output + "\n" + r.Error);
            if (list.Count > 0) return LinuxMonitorParsing.Combine(list, kscreen);
        }
        // No FreeRDP yet: number KDE's screens left to right as a best guess.
        return kscreen.OrderBy(k => k.X).ThenBy(k => k.Y)
            .Select((k, i) => new LocalMonitor(i, k.Name, k.Model, k.X, k.Y, k.Width, k.Height, k.IsPrimary)).ToList();
    }

    private static List<KScreenOutput> ReadKScreen()
    {
        if (Shell.Which("kscreen-doctor") is null) return new();
        var r = Shell.Run("kscreen-doctor", new[] { "-j" }, timeoutMs: 5000);
        var text = r.Output;
        var start = text.IndexOf('{');
        if (!r.Ok || start < 0) return new();
        try { return LinuxMonitorParsing.ParseKScreen(text[start..]); } catch { return new(); }
    }

    public bool SwitchMainDisplayByDefault => true;

    public bool TrySetPrimary(string deviceName, out string error)
    {
        error = "";
        if (Shell.Which("kscreen-doctor") is null) { error = "kscreen-doctor wasn't found (it comes with KDE Plasma)."; return false; }
        if (deviceName.StartsWith("screen-")) { error = "KDE didn't report this screen's name."; return false; }
        var r = Shell.Run("kscreen-doctor", new[] { $"output.{deviceName}.priority.1" }, timeoutMs: 8000);
        if (r.Ok) return true;
        var r5 = Shell.Run("kscreen-doctor", new[] { $"output.{deviceName}.primary" }, timeoutMs: 8000); // Plasma 5
        if (r5.Ok) return true;
        error = (r.Error + r.Output).Trim();
        return false;
    }

    public void IdentifyScreens(IReadOnlyList<LocalMonitor> monitors)
    {
        // Wayland doesn't let apps place windows on a given screen; KDE's display settings can.
        if (Shell.Which("kcmshell6") != null) Shell.StartDetached("kcmshell6", "kcm_kscreen");
        else if (Shell.Which("systemsettings") != null) Shell.StartDetached("systemsettings", "kcm_kscreen");
        else Notify("Open your desktop's display settings to identify screens.");
    }

    public bool CanShowRdpNumbers => false;
    public void ShowRdpNumbers() { }

    // ---------- secrets (Secret Service: KDE Wallet / GNOME Keyring) ----------

    private static string[] PasswordAttrs(Profile p) =>
        new[] { "application", App, "kind", "password", "host", p.Host.Trim().ToLowerInvariant(), "user", p.Username.Trim() };

    private static string[] KeyAttrs(Profile p) => new[] { "application", App, "kind", "helper-key", "profile", p.Id };

    private static void RequireSecretTool()
    {
        if (Shell.Which("secret-tool") is null)
            throw new InvalidOperationException("secret-tool wasn't found. Install it with:  sudo pacman -S libsecret");
    }

    private static void Store(string label, string[] attrs, string secret)
    {
        RequireSecretTool();
        var r = Shell.Run("secret-tool", new[] { "store", "--label", label }.Concat(attrs), stdin: secret, timeoutMs: 30000);
        if (!r.Ok) throw new InvalidOperationException("Couldn't save to the keyring: " + (r.Error.Trim().Length > 0 ? r.Error.Trim() : "is KDE Wallet enabled?"));
    }

    private static string? Lookup(string[] attrs)
    {
        if (Shell.Which("secret-tool") is null) return null;
        var r = Shell.Run("secret-tool", new[] { "lookup" }.Concat(attrs), timeoutMs: 30000);
        return r.Ok && r.Output.Length > 0 ? r.Output.TrimEnd('\n') : null;
    }

    private static void Clear(string[] attrs)
    {
        if (Shell.Which("secret-tool") is null) return;
        Shell.Run("secret-tool", new[] { "clear" }.Concat(attrs), timeoutMs: 15000);
    }

    public bool HasPassword(Profile p) => !string.IsNullOrWhiteSpace(p.Host) && Lookup(PasswordAttrs(p)) != null;
    public void SavePassword(Profile p, string password) => Store($"RDP Launcher: {p.Username}@{p.Host}", PasswordAttrs(p), password);
    public void DeletePassword(Profile p) => Clear(PasswordAttrs(p));
    public bool PassesPasswordToClient => true;
    public string? GetPassword(Profile p) => Lookup(PasswordAttrs(p));
    public string PasswordStoreName => "your KDE Wallet (through the Secret Service)";

    public string ProtectHelperKey(Profile p, string key)
    {
        Store($"RDP Launcher pairing key: {p}", KeyAttrs(p), key);
        return "keyring";
    }

    public string? UnprotectHelperKey(Profile p) =>
        string.IsNullOrEmpty(p.Helper.ProtectedKey) ? null : Lookup(KeyAttrs(p));

    // ---------- desktop integration ----------

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Exe => Environment.ProcessPath ?? "rdp-launcher";
    private static string DesktopEscape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public void SetStartWithSystem(bool enabled)
    {
        var file = Path.Combine(Home, ".config", "autostart", "rdp-launcher.desktop");
        if (!enabled) { File.Delete(file); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file,
            "[Desktop Entry]\nType=Application\nName=RDP Launcher\n" +
            $"Exec=\"{DesktopEscape(Exe)}\" --tray\nIcon=rdp-launcher\nX-GNOME-Autostart-enabled=true\n");
    }

    public bool SupportsGlobalHotkey => false;
    public string HotkeyDescription => "a KDE shortcut";
    public IDisposable? RegisterLeaveUnlockedHotkey(Action pressed) => null;

    public void Notify(string text, Action? onClick = null)
    {
        if (Shell.Which("notify-send") is null) { Console.WriteLine(text); return; }
        Task.Run(() =>
        {
            var args = new List<string> { "-a", "RDP Launcher", "-i", "rdp-launcher", "RDP Launcher", text };
            if (onClick != null) { args.Add("--action=go=Reconnect"); args.Add("--wait"); }
            var r = Shell.Run("notify-send", args, timeoutMs: onClick != null ? 120_000 : 5000);
            if (onClick != null && r.Output.Trim() == "go") Dispatcher.UIThread.Post(onClick);
        });
    }

    public string CreateShortcut(Profile p)
    {
        var dir = Path.Combine(Home, ".local", "share", "applications");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"rdp-launcher-{p.Id[..8]}.desktop");
        File.WriteAllText(file,
            "[Desktop Entry]\nType=Application\n" +
            $"Name=Connect {p}\nComment=Remote Desktop to {p.Host}\n" +
            $"Exec=\"{DesktopEscape(Exe)}\" --connect {p.Id}\nIcon=rdp-launcher\nCategories=Network;RemoteAccess;\n");
        File.SetUnixFileMode(file, (UnixFileMode)0b111_101_101);
        return $"your app menu (\"Connect {p}\"). Right-click it there to pin it to the taskbar or desktop.";
    }

    public void OpenFolder(string path) => Shell.StartDetached("xdg-open", path);
}
