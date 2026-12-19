using System.Text.Json;
using RdpLauncher.Core;

namespace RdpLauncher.App.Services;

public static class AppPaths
{
    private static string? Override => Environment.GetEnvironmentVariable("RDPL_DATA_DIR");
    private static string Folder => OperatingSystem.IsWindows() ? "RdpLauncher" : "rdp-launcher";

    /// <summary>Profiles and settings: %APPDATA%\RdpLauncher or ~/.config/rdp-launcher.</summary>
    public static string Config => Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Folder);
    /// <summary>Session files and logs: %LOCALAPPDATA%\RdpLauncher or ~/.local/share/rdp-launcher.</summary>
    public static string Data => Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Folder);
    public static string Profiles => Path.Combine(Config, "profiles.json");
    public static string Settings => Path.Combine(Config, "settings.json");
    public static string Sessions => Path.Combine(Data, "sessions");
}

public sealed class AppSettings
{
    public bool StartWithSystem { get; set; }
    public bool StartInTray { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool HotkeyEnabled { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;
    public string? SkippedVersion { get; set; }
    public bool TrayHintShown { get; set; }

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(AppPaths.Settings)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.Settings), Json.Options) ?? new()
                : new();
        }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.Config);
        File.WriteAllText(AppPaths.Settings, JsonSerializer.Serialize(this, Json.Options));
    }
}
