using Avalonia;
using RdpLauncher.App.Services;

namespace RdpLauncher.App;

/// <summary>
/// Command line (Windows and Linux):
///   RdpLauncher                         open the window
///   RdpLauncher --tray                  start in the tray
///   RdpLauncher --connect "Name"        connect a profile (name or ID)
///   RdpLauncher --leave-unlocked "Name" disconnect &amp; leave unlocked (no name = newest session)
///   RdpLauncher --version
/// A second launch passes its command to the copy that's already running.
/// </summary>
internal static class Program
{
    public static string[] Args { get; private set; } = Array.Empty<string>();
    public static bool SmokeTest => Args.Contains("--smoke-test");

    [STAThread]
    public static int Main(string[] args)
    {
        Args = args;
        if (args.Contains("--version")) { Console.WriteLine(Updater.CurrentVersion); return 0; }
        if (args.Contains("--install-desktop"))
        {
            if (OperatingSystem.IsWindows()) return 0;
            Platform.Linux.DesktopIntegration.Install();
            Console.WriteLine("Added RDP Launcher to the app menu.");
            return 0;
        }
        if (!OperatingSystem.IsWindows() && !SmokeTest) Platform.Linux.DesktopIntegration.TryInstall();

        // Single instance: hand the command to the running copy.
        if (!SmokeTest && CommandPipe.TrySend(args.Length == 0 ? new[] { "--show" } : args)) return 0;

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
        }
        catch (Exception ex) when (SmokeTest)
        {
            Console.Error.WriteLine("SMOKE TEST FAILED: " + ex);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
