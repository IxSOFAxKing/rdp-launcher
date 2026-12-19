using System.Reflection;
using System.Runtime.Versioning;

namespace RdpLauncher.App.Platform.Linux;

/// <summary>Adds RDP Launcher to the app menu (desktop entry + icon) for the current user.</summary>
[UnsupportedOSPlatform("windows")]
public static class DesktopIntegration
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Entry => Path.Combine(Home, ".local", "share", "applications", "rdp-launcher.desktop");
    private static string Icon => Path.Combine(Home, ".local", "share", "icons", "hicolor", "256x256", "apps", "rdp-launcher.png");

    public static void TryInstall()
    {
        try { Install(); } catch { /* not important enough to stop the app */ }
    }

    public static void Install()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown program path.");
        var desired =
            "[Desktop Entry]\nType=Application\nName=RDP Launcher\nGenericName=Remote Desktop\n" +
            "Comment=Connect to Windows computers with Remote Desktop\n" +
            $"Exec=\"{exe.Replace("\"", "\\\"")}\" %U\nIcon=rdp-launcher\nTerminal=false\n" +
            "Categories=Network;RemoteAccess;\nKeywords=rdp;remote;desktop;freerdp;\nStartupWMClass=RdpLauncher\n";

        if (!File.Exists(Entry) || File.ReadAllText(Entry) != desired)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Entry)!);
            File.WriteAllText(Entry, desired);
        }
        if (!File.Exists(Icon))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Icon)!);
            using var src = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.png");
            if (src != null)
            {
                using var dst = File.Create(Icon);
                src.CopyTo(dst);
            }
        }
    }
}
