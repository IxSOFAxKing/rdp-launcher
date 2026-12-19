using System.Runtime.Versioning;
using RdpLauncher.Core;
using RdpLauncher.Host;

// RDP Launcher host helper. Installed by scripts/install-host.ps1 as a scheduled task
// that starts at boot and runs as SYSTEM.
//
//   RdpLauncherHost.exe                 run the helper (normal mode)
//   RdpLauncherHost.exe --config PATH   use a different config file
//   RdpLauncherHost.exe --new-key       print a new random pairing key
//   RdpLauncherHost.exe --sessions      list sessions and exit (troubleshooting)
//   RdpLauncherHost.exe --version

var argList = args.ToList();
if (argList.Contains("--version")) { Console.WriteLine(HelperServer.Version); return 0; }
if (argList.Contains("--new-key")) { Console.WriteLine(HelperProtocol.GenerateKey()); return 0; }

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("The host helper only runs on Windows.");
    return 1;
}

return await RunWindows(argList);

[SupportedOSPlatform("windows")]
static async Task<int> RunWindows(List<string> argList)
{
    if (argList.Contains("--sessions"))
    {
        foreach (var s in WtsSessions.List())
            Console.WriteLine($"{s.Id,3}  {s.Domain}\\{s.User,-20} {s.Station,-14} {s.State}");
        return 0;
    }

    var configPath = HostConfig.DefaultPath;
    var i = argList.IndexOf("--config");
    if (i >= 0 && i + 1 < argList.Count) configPath = argList[i + 1];

    Directory.CreateDirectory(HostConfig.Folder);
    Log.FilePath = Path.Combine(HostConfig.Folder, "host.log");

    HostConfig config;
    try { config = HostConfig.Load(configPath); }
    catch (Exception ex) { Log.Write($"Cannot start: {ex.Message}"); return 2; }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

    // Retry start-up: at boot the network stack may not be ready yet.
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            var server = new HelperServer(config, WtsSessions.List, HelperServer.TsconToConsole);
            await server.RunAsync(cts.Token);
            return 0;
        }
        catch (Exception ex) when (!cts.IsCancellationRequested && attempt < 30)
        {
            Log.Write($"Start attempt {attempt} failed: {ex.Message}. Retrying in 10 s.");
            await Task.Delay(10_000, cts.Token).ContinueWith(_ => { });
        }
    }
}
