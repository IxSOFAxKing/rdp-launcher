using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Win32;
using RdpLauncher.App.Services;
using RdpLauncher.Core;

namespace RdpLauncher.App.Platform.Windows;

/// <summary>Windows: writes a .rdp file and runs mstsc.exe (Windows' own Remote Desktop).</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPlatform : IPlatform
{
    public bool IsWindows => true;

    public List<LocalMonitor> GetMonitors(Profile? profile) => Displays.GetMonitors();

    public bool SwitchMainDisplayByDefault => false;
    public bool TrySetPrimary(string deviceName, out string error) => PrimaryDisplay.TrySetPrimary(deviceName, out error);

    public void IdentifyScreens(IReadOnlyList<LocalMonitor> monitors)
    {
        var windows = new List<Window>();
        foreach (var m in monitors)
        {
            var w = new Window
            {
                SystemDecorations = SystemDecorations.None,
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = false,
                CanResize = false,
                Width = 260,
                Height = 190,
                Background = new SolidColorBrush(Color.FromArgb(235, 32, 110, 220)),
                Position = new PixelPoint(m.X + 40, m.Y + 40),
                Content = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = (m.RdpId + 1).ToString(), FontSize = 96, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = $"{m.Resolution} · RDP {m.RdpId}", FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
            };
            w.Show();
            windows.Add(w);
        }
        DispatcherTimer.RunOnce(() => windows.ForEach(w => w.Close()), TimeSpan.FromSeconds(3));
    }

    public bool CanShowRdpNumbers => true;
    public void ShowRdpNumbers() => Shell.StartDetached(Path.Combine(Environment.SystemDirectory, "mstsc.exe"), "/l");

    public bool HasPassword(Profile p) => !string.IsNullOrWhiteSpace(p.Host) && Credentials.Exists(p.Host);
    public void SavePassword(Profile p, string password) => Credentials.Save(p.Host, p.Username, password);
    public void DeletePassword(Profile p) => Credentials.Delete(p.Host);
    public bool PassesPasswordToClient => false;
    public string? GetPassword(Profile p) => null;
    public string PasswordStoreName => "Windows Credential Manager (the same place Remote Desktop uses)";

    public string ProtectHelperKey(Profile p, string key) => Dpapi.Protect(key);
    public string? UnprotectHelperKey(Profile p) => Dpapi.TryUnprotect(p.Helper.ProtectedKey);

    public Process StartSession(Profile p, IReadOnlyList<int>? monitorIds, string? password)
    {
        Directory.CreateDirectory(AppPaths.Sessions);
        var file = SessionFile(p);
        File.WriteAllText(file, RdpFileBuilder.Build(p, monitorIds), Encoding.Unicode);
        var mstsc = Path.Combine(Environment.SystemDirectory, "mstsc.exe");
        return Process.Start(new ProcessStartInfo(mstsc, $"\"{file}\"") { UseShellExecute = false })
               ?? throw new InvalidOperationException("Couldn't start mstsc.exe.");
    }

    public static string SessionFile(Profile p) => Path.Combine(AppPaths.Sessions, $"session-{p.Id[..8]}.rdp");

    public string? LastSessionOutput(Profile p) => null;

    public string DescribeCommand(Profile p, IReadOnlyList<int>? monitorIds) =>
        "mstsc.exe with these .rdp settings:\n\n" + RdpFileBuilder.Build(p, monitorIds);

    public string? CheckClientInstalled(Profile? p) =>
        File.Exists(Path.Combine(Environment.SystemDirectory, "mstsc.exe")) ? null : "mstsc.exe (Remote Desktop) wasn't found.";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public void SetStartWithSystem(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        if (enabled) key.SetValue("RdpLauncher", $"\"{Environment.ProcessPath}\" --tray");
        else key.DeleteValue("RdpLauncher", throwOnMissingValue: false);
    }

    public bool SupportsGlobalHotkey => true;
    public string HotkeyDescription => Hotkey.Description;

    public IDisposable? RegisterLeaveUnlockedHotkey(Action pressed)
    {
        var h = new Hotkey(() => Dispatcher.UIThread.Post(pressed));
        if (h.Registered) return h;
        h.Dispose();
        return null;
    }

    public void Notify(string text, Action? onClick = null) => Dispatcher.UIThread.Post(() => ToastWindow.Show(text, onClick));

    public string CreateShortcut(Profile p)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var name = string.Concat(p.ToString().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var lnk = Path.Combine(desktop, $"Connect {name}.lnk");
        var exe = Environment.ProcessPath ?? "";
        static string Q(string s) => s.Replace("'", "''");
        var ps = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{Q(lnk)}');" +
                 $"$s.TargetPath='{Q(exe)}';$s.Arguments='--connect \"{p.Id}\"';$s.IconLocation='{Q(exe)},0';" +
                 $"$s.Description='Connect to {Q(p.ToString())}';$s.Save()";
        var r = Shell.Run("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-Command", ps }, timeoutMs: 15000);
        if (!r.Ok) throw new InvalidOperationException("Couldn't create the shortcut: " + (r.Error.Trim().Length > 0 ? r.Error.Trim() : "PowerShell failed"));
        return $"your desktop (\"Connect {name}\")";
    }

    public void OpenFolder(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
}
