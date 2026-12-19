using System.Text.Json;
using RdpLauncher.Core;

namespace RdpLauncher.Host;

public sealed class HostConfig
{
    public int Port { get; set; } = HelperProtocol.DefaultPort;
    public string Key { get; set; } = "";

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RdpLauncherHost");

    public static string DefaultPath => Path.Combine(Folder, "config.json");

    public static HostConfig Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"Config not found at {path}. Run install-host.ps1 first.");
        var cfg = JsonSerializer.Deserialize<HostConfig>(File.ReadAllText(path), Json.Options)
                  ?? throw new InvalidDataException("Config file is empty.");
        if (Convert.TryFromBase64String(cfg.Key, new byte[64], out var n) is false || n < 16)
            throw new InvalidDataException("Config key is missing or too short.");
        return cfg;
    }
}
