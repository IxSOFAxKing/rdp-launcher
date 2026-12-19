using System.Text.Json;
using Microsoft.Win32;
using RdpLauncher.Core;

namespace RdpLauncher.Windows.Services;

public static class AppPaths
{
    public static string Roaming => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RdpLauncher");
    public static string Local => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RdpLauncher");
    public static string Profiles => Path.Combine(Roaming, "profiles.json");
    public static string Settings => Path.Combine(Roaming, "settings.json");
    public static string Sessions => Path.Combine(Local, "sessions");
}

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; }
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
        Directory.CreateDirectory(AppPaths.Roaming);
        File.WriteAllText(AppPaths.Settings, JsonSerializer.Serialize(this, Json.Options));
        ApplyStartup();
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public void ApplyStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        if (StartWithWindows) key.SetValue("RdpLauncher", $"\"{Environment.ProcessPath}\" --tray");
        else key.DeleteValue("RdpLauncher", throwOnMissingValue: false);
    }
}
