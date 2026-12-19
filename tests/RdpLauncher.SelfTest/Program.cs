using System.Net;
using System.Net.Sockets;
using RdpLauncher.Core;
using RdpLauncher.Host;

var failures = 0;
var passed = 0;

void Check(string name, bool ok, string detail = "")
{
    if (ok) { passed++; Console.WriteLine($"  ok   {name}"); }
    else { failures++; Console.WriteLine($"  FAIL {name} {detail}"); }
}

async Task Test(string group, Func<Task> body)
{
    Console.WriteLine(group);
    try { await body(); }
    catch (Exception ex) { failures++; Console.WriteLine($"  FAIL threw {ex.GetType().Name}: {ex.Message}"); }
}

Dictionary<string, string> Parse(string rdp) =>
    rdp.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
       .Select(l => l.Split(':', 3))
       .ToDictionary(p => p[0], p => p[2]);

await Test("RdpFileBuilder: multi-monitor with main display first", () =>
{
    var p = new Profile { Host = "laptop", Username = "adam" };
    p.Display.Monitors = new() { new() { DeviceName = "A" }, new() { DeviceName = "B" } };
    var f = Parse(RdpFileBuilder.Build(p, new[] { 2, 0 }));
    Check("full address", f["full address"] == "laptop");
    Check("use multimon", f["use multimon"] == "1");
    Check("selectedmonitors keeps main first", f["selectedmonitors"] == "2,0");
    Check("fullscreen", f["screen mode id"] == "2");
    Check("username", f["username"] == "adam");
    return Task.CompletedTask;
});

await Test("RdpFileBuilder: audio, devices, keyboard, port", () =>
{
    var p = new Profile { Host = "10.0.0.5", Port = 3390 };
    p.Audio.Playback = AudioPlayback.RemoteComputer;
    p.Audio.Microphone = true;
    p.Devices.Drives = DriveSharing.Selected;
    p.Devices.DriveLetters = new() { "c", "D:", "d", "x\\" };
    p.Devices.Cameras = true;
    p.Keyboard = KeyboardCombos.RemoteComputer;
    p.Display.Mode = DisplayMode.Windowed;
    p.Display.WindowWidth = 1280; p.Display.WindowHeight = 720;
    p.Display.ScalePercent = 150;
    var f = Parse(RdpFileBuilder.Build(p, new[] { 0 }));
    Check("port in address", f["full address"] == "10.0.0.5:3390");
    Check("audio on remote", f["audiomode"] == "1");
    Check("mic", f["audiocapturemode"] == "1");
    Check("drives", f["drivestoredirect"] == "C:\\;D:\\;X:\\;", f["drivestoredirect"]);
    Check("camera", f["camerastoredirect"] == "*");
    Check("keyboard", f["keyboardhook"] == "1");
    Check("windowed", f["screen mode id"] == "1" && f["desktopwidth"] == "1280");
    Check("no multimon when windowed", f["use multimon"] == "0" && !f.ContainsKey("selectedmonitors"));
    Check("scale", f["desktopscalefactor"] == "150");
    return Task.CompletedTask;
});

await Test("RdpFileBuilder: RemoteApp, start program, gateway, performance", () =>
{
    var p = new Profile { Host = "pc" };
    p.Program.Mode = ProgramMode.RemoteApp;
    p.Program.Path = @"C:\Windows\System32\notepad.exe";
    p.Network.GatewayHost = "gw.example.com";
    p.Network.GatewayUsage = GatewayUsage.Always;
    p.Performance.Wallpaper = false;
    p.Performance.Quality = ConnectionQuality.Lan;
    var f = Parse(RdpFileBuilder.Build(p, new[] { 0, 1 }));
    Check("remoteapp", f["remoteapplicationmode"] == "1" && f["remoteapplicationname"] == "notepad");
    Check("remoteapp ignores multimon", f["use multimon"] == "0");
    Check("gateway", f["gatewayhostname"] == "gw.example.com" && f["gatewayusagemethod"] == "1");
    Check("wallpaper off", f["disable wallpaper"] == "1");
    Check("lan, no autodetect", f["connection type"] == "6" && f["networkautodetect"] == "0");

    p.Program.Mode = ProgramMode.StartProgram;
    p.Program.Path = @"C:\Program Files\App\app.exe";
    p.Program.Arguments = "--fast";
    f = Parse(RdpFileBuilder.Build(p));
    Check("alternate shell quoted", f["alternate shell"] == "\"C:\\Program Files\\App\\app.exe\" --fast", f["alternate shell"]);
    Check("no remoteapp", !f.ContainsKey("remoteapplicationmode"));
    return Task.CompletedTask;
});

await Test("RdpFileBuilder: rejects missing host, strips newlines", () =>
{
    var threw = false;
    try { RdpFileBuilder.Build(new Profile()); } catch (ArgumentException) { threw = true; }
    Check("missing host throws", threw);
    var f = Parse(RdpFileBuilder.Build(new Profile { Host = "pc\r\nusername:s:evil" }));
    Check("newline injection removed", f["full address"] == "pcusername:s:evil" && !f.ContainsKey("username"));
    return Task.CompletedTask;
});

await Test("Profiles: export strips secrets, import gives new IDs", () =>
{
    var p = new Profile { Name = "Laptop", Host = "laptop" };
    p.Helper.ProtectedKey = "secret";
    var json = ProfileStore.Export(p);
    Check("no key in export", !json.Contains("secret"));
    Check("enums as text", json.Contains("\"fullScreen\""));
    var back = ProfileStore.Import(json).Single();
    Check("round trip", back.Name == "Laptop" && back.Host == "laptop");
    Check("new id", back.Id != p.Id);

    var path = Path.Combine(Path.GetTempPath(), $"rdpl-{Guid.NewGuid():N}.json");
    var store = new ProfileStore(path) ;
    store.Profiles.Add(p);
    store.Save();
    var again = new ProfileStore(path); again.Load();
    Check("store save/load keeps key", again.Profiles.Single().Helper.ProtectedKey == "secret");
    Check("import of whole file", ProfileStore.Import(File.ReadAllText(path)).Count == 1);
    File.Delete(path);
    return Task.CompletedTask;
});

await Test("Wake-on-LAN packet", () =>
{
    var pkt = WakeOnLan.BuildMagicPacket("00-11-22-AA-bb-cc");
    Check("length 102", pkt.Length == 102);
    Check("header", pkt.Take(6).All(b => b == 0xFF));
    Check("mac repeated", pkt[6] == 0x00 && pkt[11] == 0xCC && pkt[101] == 0xCC);
    var threw = false;
    try { WakeOnLan.ParseMac("00:11:22"); } catch (FormatException) { threw = true; }
    Check("bad mac rejected", threw);
    return Task.CompletedTask;
});

await Test("Versions", () =>
{
    Check("v1.2.3", UpdateChecker.ParseVersion("v1.2.3") == new Version(1, 2, 3));
    Check("1.2", UpdateChecker.ParseVersion("1.2") == new Version(1, 2, 0));
    Check("pre-release suffix", UpdateChecker.ParseVersion("v0.3.0-beta.1") == new Version(0, 3, 0));
    Check("newer", UpdateChecker.IsNewer(new Version(0, 2, 0), new Version(0, 1, 9)));
    Check("same is not newer", !UpdateChecker.IsNewer(new Version(1, 0, 0), new Version(1, 0, 0, 0)));
    return Task.CompletedTask;
});

await Test("Signing", () =>
{
    var key = HelperProtocol.GenerateKey();
    var guard = new ReplayGuard();
    var now = DateTimeOffset.UtcNow;
    var t = now.ToUnixTimeSeconds();
    var nonce = HelperProtocol.NewNonce();
    var body = "{\"user\":\"adam\"}"u8.ToArray();
    var sig = HelperProtocol.Sign(key, "POST", "/v1/leave-unlocked", t, nonce, body);
    Check("valid", HelperProtocol.Verify(key, "POST", "/v1/leave-unlocked", t.ToString(), nonce, sig, body, now, guard, out _));
    Check("replay rejected", !HelperProtocol.Verify(key, "POST", "/v1/leave-unlocked", t.ToString(), nonce, sig, body, now, guard, out var e1) && e1.Contains("replay"));
    var n2 = HelperProtocol.NewNonce();
    var sig2 = HelperProtocol.Sign(key, "POST", "/v1/leave-unlocked", t, n2, body);
    Check("tampered body rejected", !HelperProtocol.Verify(key, "POST", "/v1/leave-unlocked", t.ToString(), n2, sig2, "{}"u8.ToArray(), now, guard, out _));
    Check("wrong key rejected", !HelperProtocol.Verify(HelperProtocol.GenerateKey(), "POST", "/v1/leave-unlocked", t.ToString(), n2, sig2, body, now, guard, out _));
    var old = now.AddMinutes(-10).ToUnixTimeSeconds(); var n3 = HelperProtocol.NewNonce();
    Check("old timestamp rejected", !HelperProtocol.Verify(key, "GET", "/v1/status", old.ToString(), n3,
        HelperProtocol.Sign(key, "GET", "/v1/status", old, n3, null), null, now, guard, out _));
    return Task.CompletedTask;
});

await Test("Session picker", () =>
{
    var sessions = new List<HelperSession>
    {
        new() { Id = 1, User = "Adam", Station = "Console", State = "Active" },
        new() { Id = 3, User = "adam", Station = "RDP-Tcp#4", State = "Active", IsRemote = true },
        new() { Id = 5, User = "guest", Station = "", State = "Disconnected" },
    };
    Check("active remote chosen", SessionPicker.Pick(sessions, null, out _)?.Id == 3);
    Check("user with domain", SessionPicker.Pick(sessions, @"LAPTOP\Adam", out _)?.Id == 3);
    Check("falls back to disconnected", SessionPicker.Pick(sessions, "guest", out _)?.Id == 5);
    Check("none for unknown user", SessionPicker.Pick(sessions, "bob", out _) is null);
    return Task.CompletedTask;
});

await Test("Helper API end to end (localhost)", async () =>
{
    int port;
    using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
    var key = HelperProtocol.GenerateKey();
    var moved = new TaskCompletionSource<int>();
    var sessions = new List<HelperSession> { new() { Id = 7, User = "adam", Station = "RDP-Tcp#1", State = "Active", IsRemote = true } };
    var server = new HelperServer(new HostConfig { Port = port, Key = key }, () => sessions, id => moved.TrySetResult(id), "localhost");
    using var cts = new CancellationTokenSource();
    var run = server.RunAsync(cts.Token);
    await Task.Delay(200);

    using var client = new HelperClient("localhost", port, key);
    var status = await client.GetStatusAsync();
    Check("status", status.Sessions.Single().Id == 7 && !string.IsNullOrEmpty(status.Machine));
    var res = await client.LeaveUnlockedAsync("adam");
    Check("leave unlocked accepted", res.Ok && res.SessionId == 7);
    var done = await Task.WhenAny(moved.Task, Task.Delay(5000));
    Check("tscon called for session 7", done == moved.Task && moved.Task.Result == 7);

    using var wrong = new HelperClient("localhost", port, HelperProtocol.GenerateKey());
    var rejected = false;
    try { await wrong.GetStatusAsync(); } catch (HelperException ex) { rejected = ex.Message.Contains("401"); }
    Check("wrong key gets 401", rejected);

    var conflict = false;
    try { await client.LeaveUnlockedAsync("bob"); } catch (HelperException ex) { conflict = ex.Message.Contains("409"); }
    Check("no session gets 409", conflict);

    cts.Cancel();
    await Task.WhenAny(run, Task.Delay(2000));
});

await Test("FreeRDP options: multi-monitor, audio, devices, keyboard", () =>
{
    var p = new Profile { Name = "Desk", Host = "desktop.lan", Port = 3390, Username = @"DESKTOP\adam" };
    p.Display.Monitors = new() { new() { DeviceName = "DP-1" }, new() { DeviceName = "DP-2" } };
    p.Display.MainMonitor = "DP-2";
    p.Audio.Playback = AudioPlayback.ThisDevice; p.Audio.Microphone = true;
    p.Devices.Drives = DriveSharing.Selected; p.Devices.DrivePaths = new() { "/home/adam", "/mnt/media/" };
    p.Devices.UsbDevices = true;
    p.Keyboard = KeyboardCombos.ThisDevice;
    var a = FreeRdpArgsBuilder.Build(p, new[] { 1, 0 }, "s3cret\npw");
    Check("host + port", a.Contains("/v:desktop.lan") && a.Contains("/port:3390"));
    Check("user", a.Contains(@"/u:DESKTOP\adam"));
    Check("password, newline stripped", a.Contains("/p:s3cretpw"));
    Check("fullscreen multimon main first", a.Contains("/f") && a.Contains("/multimon") && a.Contains("/monitors:1,0"));
    Check("sound + mic", a.Contains("/sound") && a.Contains("/microphone"));
    Check("drives", a.Contains("/drive:adam,/home/adam") && a.Contains("/drive:media,/mnt/media/"), string.Join(" ", a));
    Check("usb", a.Contains("/usb:auto"));
    Check("no keyboard grab", a.Contains("-grab-keyboard"));
    Check("bpp 32", a.Contains("/bpp:32"));
    Check("tofu cert", a.Contains("/cert:tofu"));
    Check("redacted", FreeRdpArgsBuilder.Redact(a).Contains("/p:********") && !FreeRdpArgsBuilder.Redact(a).Any(x => x.Contains("s3cret")));
    return Task.CompletedTask;
});

await Test("FreeRDP options: windowed, remote audio, RemoteApp, gateway, extras", () =>
{
    var p = new Profile { Host = "pc" };
    p.Display.Mode = DisplayMode.Windowed; p.Display.WindowWidth = 1280; p.Display.WindowHeight = 800;
    p.Audio.Playback = AudioPlayback.RemoteComputer;
    p.Performance.Quality = ConnectionQuality.Lan; p.Performance.Wallpaper = false;
    p.Network.GatewayHost = "gw"; p.Network.GatewayUsage = GatewayUsage.IfDirectFails;
    p.Linux.ExtraArguments = "/log-level:DEBUG\n\n +gfx ";
    var a = FreeRdpArgsBuilder.Build(p, null, null);
    Check("windowed size", a.Contains("/size:1280x800") && !a.Contains("/f"));
    Check("audio on server", a.Contains("/audio-mode:server"));
    Check("lan + wallpaper off", a.Contains("/network:lan") && a.Contains("-wallpaper"));
    Check("gateway detect", a.Contains("/gateway:g:gw,usage-method:detect"));
    Check("extras appended", a[^2] == "/log-level:DEBUG" && a[^1] == "+gfx");
    Check("no password arg", !a.Any(x => x.StartsWith("/p:")));
    Check("keyboard grabbed by default only in full screen", a.Contains("-grab-keyboard"));

    p.Program.Mode = ProgramMode.RemoteApp; p.Program.Path = @"C:\Windows\notepad.exe";
    a = FreeRdpArgsBuilder.Build(p, new[] { 0, 1 }, null);
    Check("remoteapp", a.Contains(@"/app:program:C:\Windows\notepad.exe,name:notepad") && !a.Contains("/multimon"));
    return Task.CompletedTask;
});

await Test("Monitor resolver", () =>
{
    var mons = new List<LocalMonitor>
    {
        new(0, "eDP-1", "Laptop", 0, 0, 1920, 1200, true),
        new(1, "DP-1", "Ultrawide", 1920, 0, 3440, 1440, false),
        new(2, "DP-2", "Portrait", 5360, 0, 1440, 2560, false),
    };
    var p = new Profile();
    p.Display.Monitors = new() { new() { DeviceName = "DP-2" }, new() { DeviceName = "DP-1" }, new() { DeviceName = "HDMI-9" } };
    p.Display.MainMonitor = "DP-1";
    Check("selected, main first, missing ignored", string.Join(",", MonitorResolver.ResolveIds(p, mons)!) == "1,2");
    p.Display.Monitors[0].RdpIdOverride = 7;
    Check("override used", string.Join(",", MonitorResolver.ResolveIds(p, mons)!) == "1,7");
    p.Display.UseAllMonitors = true; p.Display.MainMonitor = null;
    Check("all screens", string.Join(",", MonitorResolver.ResolveIds(p, mons)!) == "0,1,7");
    Check("default main is this device's main", MonitorResolver.MainDevice(p, mons) == "eDP-1");
    p.Display.UseAllMonitors = false; p.Display.Monitors.Clear();
    Check("nothing selected = single screen", MonitorResolver.ResolveIds(p, mons) is null);
    return Task.CompletedTask;
});

await Test("Linux monitor parsing", () =>
{
    var free = LinuxMonitorParsing.ParseFreeRdpList(
        "     [0] 1920x1200\t+0+0\n  *  [1] 3440x1440\t+1920+0\n     [2] 1440x2560 +5360+-200\nnoise\n");
    Check("three monitors", free.Count == 3);
    Check("primary star", free[1].Primary && !free[0].Primary);
    Check("negative y", free[2].Y == -200);
    var kjson = """
    {"outputs":[
      {"name":"eDP-1","enabled":true,"connected":true,"priority":2,"pos":{"x":0,"y":0},"size":{"width":1920,"height":1200},"rotation":1,"model":"Panel"},
      {"name":"DP-1","enabled":true,"connected":true,"priority":1,"pos":{"x":1920,"y":0},"size":{"width":3440,"height":1440},"rotation":1,"vendor":"Dell","model":"U3419W"},
      {"name":"DP-2","enabled":true,"connected":true,"priority":3,"pos":{"x":5360,"y":-200},"size":{"width":2560,"height":1440},"rotation":2},
      {"name":"HDMI-1","enabled":false,"connected":true,"pos":{"x":0,"y":0},"size":{"width":1,"height":1}}
    ]}
    """;
    var k = LinuxMonitorParsing.ParseKScreen(kjson);
    Check("kscreen enabled only", k.Count == 3);
    Check("portrait swapped", k[2].Width == 1440 && k[2].Height == 2560);
    Check("priority 1 is primary", k[1].IsPrimary && !k[0].IsPrimary);
    var combined = LinuxMonitorParsing.Combine(free, k);
    Check("names matched by position", combined[0].DeviceName == "eDP-1" && combined[1].DeviceName == "DP-1" && combined[2].DeviceName == "DP-2");
    Check("model", combined[1].Model == "Dell U3419W");
    var noKde = LinuxMonitorParsing.Combine(free, new());
    Check("fallback names", noKde[0].DeviceName == "screen-0" && noKde[1].IsPrimary);
    // Positions differ (e.g. scaling) but counts match: fall back to left-to-right order.
    var shifted = LinuxMonitorParsing.Combine(free.Select(f => (f.Id, f.X * 2, f.Y, f.Width, f.Height, f.Primary)).ToList(), k);
    Check("order fallback", shifted[2].DeviceName == "DP-2");
    return Task.CompletedTask;
});

await Test("Local secret store", () =>
{
    var dir = Path.Combine(Path.GetTempPath(), $"rdpl-secrets-{Guid.NewGuid():N}");
    var secretsPath = Path.Combine(dir, "cfg", "secrets.json");
    var keyPath = Path.Combine(dir, "data", "secrets.key");
    var store = new LocalSecretStore(secretsPath, keyPath);
    var name = LocalSecretStore.PasswordName(" Desktop.LAN ", "adam");
    Check("empty", !store.Has(name) && store.Get(name) is null);
    store.Set(name, "p@ss wörd");
    store.Set(LocalSecretStore.HelperKeyName("abc"), "KEY");
    var again = new LocalSecretStore(secretsPath, keyPath);
    Check("round trip after reload", again.Get(LocalSecretStore.PasswordName("desktop.lan", "adam")) == "p@ss wörd");
    Check("second entry", again.Get(LocalSecretStore.HelperKeyName("abc")) == "KEY");
    Check("not stored in plain text", !File.ReadAllText(secretsPath).Contains("p@ss"));
    if (!OperatingSystem.IsWindows())
    {
        var mode = File.GetUnixFileMode(secretsPath);
        var keyMode = File.GetUnixFileMode(keyPath);
        var privateOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        Check("files are 600", mode == privateOnly && keyMode == privateOnly, $"{mode} {keyMode}");
    }
    again.Remove(name);
    Check("removed", !new LocalSecretStore(secretsPath, keyPath).Has(name));
    File.WriteAllText(keyPath, Convert.ToBase64String(new byte[32]));
    Check("wrong key returns null, no crash", new LocalSecretStore(secretsPath, keyPath).Get(LocalSecretStore.HelperKeyName("abc")) is null);
    Directory.Delete(dir, true);
    return Task.CompletedTask;
});

Console.WriteLine();
Console.WriteLine(failures == 0 ? $"All {passed} checks passed." : $"{failures} failed, {passed} passed.");
return failures == 0 ? 0 : 1;
