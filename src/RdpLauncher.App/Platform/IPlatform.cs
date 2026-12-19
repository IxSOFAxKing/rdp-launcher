using System.Diagnostics;
using RdpLauncher.Core;

namespace RdpLauncher.App.Platform;

/// <summary>Everything that differs between Windows (mstsc) and Linux (FreeRDP on KDE).</summary>
public interface IPlatform
{
    bool IsWindows { get; }

    /// <summary>Screens attached now, with the numbers the RDP client uses.</summary>
    List<LocalMonitor> GetMonitors(Profile? profile);

    /// <summary>Linux FreeRDP uses this device's main display as the remote main, so switch by default.</summary>
    bool SwitchMainDisplayByDefault { get; }
    bool TrySetPrimary(string deviceName, out string error);

    /// <summary>Opens something that shows which screen is which.</summary>
    void IdentifyScreens(IReadOnlyList<LocalMonitor> monitors);
    /// <summary>Windows only: show mstsc's own monitor numbers.</summary>
    bool CanShowRdpNumbers { get; }
    void ShowRdpNumbers();

    // Passwords (Windows Credential Manager / KDE Wallet via Secret Service)
    bool HasPassword(Profile p);
    void SavePassword(Profile p, string password);
    void DeletePassword(Profile p);
    /// <summary>Linux needs the password to pass to FreeRDP; Windows lets mstsc read it itself (returns null).</summary>
    bool PassesPasswordToClient { get; }
    string? GetPassword(Profile p);
    string PasswordStoreName { get; }

    // Helper pairing key
    string ProtectHelperKey(Profile p, string key);
    string? UnprotectHelperKey(Profile p);

    /// <summary>Starts the RDP client. The process ends when the session window closes.</summary>
    Process StartSession(Profile p, IReadOnlyList<int>? monitorIds, string? password);
    /// <summary>Last lines the RDP client printed (Linux), for error messages.</summary>
    string? LastSessionOutput(Profile p);
    /// <summary>The client command, with the password hidden, for the "show command" button.</summary>
    string DescribeCommand(Profile p, IReadOnlyList<int>? monitorIds);
    /// <summary>Null if the RDP client is installed, otherwise how to install it.</summary>
    string? CheckClientInstalled(Profile? p);

    void SetStartWithSystem(bool enabled);
    bool SupportsGlobalHotkey { get; }
    IDisposable? RegisterLeaveUnlockedHotkey(Action pressed);
    string HotkeyDescription { get; }

    void Notify(string text, Action? onClick = null);
    /// <summary>Creates a one-click "Connect" launcher; returns where it was put.</summary>
    string CreateShortcut(Profile p);
    void OpenFolder(string path);
}

public static class PlatformServices
{
    public static IPlatform Current { get; } = OperatingSystem.IsWindows()
        ? new Windows.WindowsPlatform()
        : new Linux.LinuxPlatform();
}
