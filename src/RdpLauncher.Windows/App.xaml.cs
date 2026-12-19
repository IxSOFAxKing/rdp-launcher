using System.Windows;
using RdpLauncher.Core;
using RdpLauncher.Windows.Native;
using RdpLauncher.Windows.Services;
using Forms = System.Windows.Forms;

namespace RdpLauncher.Windows;

/// <summary>
/// Command line:
///   RdpLauncher.exe                      open the window
///   RdpLauncher.exe --tray               start in the tray
///   RdpLauncher.exe --connect "Name"     connect a profile (by name or ID)
///   RdpLauncher.exe --leave-unlocked "Name"
/// A second launch passes its command to the copy already running.
/// </summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private readonly CancellationTokenSource _shutdown = new();

    public ProfileStore Profiles { get; } = new(AppPaths.Profiles);
    public AppSettings Settings { get; private set; } = new();
    public SessionManager Sessions { get; } = new();
    public TrayIcon? Tray { get; private set; }
    private GlobalHotkey? _hotkey;
    private MainWindow? _main;

    public static App Instance => (App)Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _singleInstance = new Mutex(true, "RdpLauncher.SingleInstance." + Environment.UserName, out var first);
        if (!first)
        {
            CommandPipe.TrySend(e.Args.Length == 0 ? new[] { "--show" } : e.Args);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "RDP Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        Settings = AppSettings.Load();
        try { Profiles.Load(); }
        catch (Exception ex)
        {
            MessageBox.Show($"Couldn't read your profiles ({ex.Message}). Starting with an empty list; the old file was kept as profiles.json.bad.",
                "RDP Launcher", MessageBoxButton.OK, MessageBoxImage.Warning);
            try { File.Copy(AppPaths.Profiles, AppPaths.Profiles + ".bad", overwrite: true); } catch { }
        }

        Tray = new TrayIcon(this);
        Sessions.SessionEnded += OnSessionEnded;
        ApplyHotkey();
        CommandPipe.Listen(args => Dispatcher.InvokeAsync(() => HandleCommand(args)), _shutdown.Token);

        if (!HandleCommand(e.Args) && !e.Args.Contains("--tray")) ShowMain();
        if (!Settings.StartInTray && e.Args.Contains("--tray")) ShowMain();

        if (Settings.CheckForUpdates) _ = CheckForUpdatesAsync(manual: false);
    }

    /// <summary>Returns true if the args contained an action.</summary>
    public bool HandleCommand(string[] args)
    {
        string? Arg(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        Profile? Find(string key) => Profiles.Profiles.FirstOrDefault(p =>
            string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase) || p.Id == key);

        if (Arg("--connect") is string c)
        {
            if (Find(c) is Profile p) _ = ConnectAsync(p);
            else Tray?.Notify($"No profile named \"{c}\".");
            return true;
        }
        if (Arg("--leave-unlocked") is string l)
        {
            if (Find(l) is Profile p) _ = LeaveUnlockedAsync(p);
            else Tray?.Notify($"No profile named \"{l}\".");
            return true;
        }
        if (args.Contains("--show")) { ShowMain(); return true; }
        return false;
    }

    public void ShowMain()
    {
        _main ??= new MainWindow();
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    public void ApplyHotkey()
    {
        _hotkey?.Dispose();
        _hotkey = null;
        if (!Settings.HotkeyEnabled) return;
        _hotkey = new GlobalHotkey(() =>
        {
            var s = Sessions.Newest;
            if (s is null) Tray?.Notify("No session is open.");
            else _ = LeaveUnlockedAsync(s.Profile);
        });
        if (!_hotkey.Registered) Tray?.Notify($"{GlobalHotkey.Description} is already used by another app.");
    }

    public void SaveProfiles()
    {
        try { Profiles.Save(); }
        catch (Exception ex) { MessageBox.Show("Couldn't save profiles: " + ex.Message, "RDP Launcher"); }
    }

    public async Task ConnectAsync(Profile profile, IProgress<string>? progress = null)
    {
        try
        {
            await Sessions.ConnectAsync(profile, progress ?? new Progress<string>(m => _main?.SetStatus(m)));
            _main?.SetStatus($"Connected to {profile}.");
        }
        catch (Exception ex)
        {
            _main?.SetStatus(ex.Message);
            Tray?.Notify(ex.Message, Forms.ToolTipIcon.Warning);
        }
    }

    public async Task LeaveUnlockedAsync(Profile profile)
    {
        try
        {
            var msg = await Sessions.LeaveUnlockedAsync(profile);
            _main?.SetStatus(msg);
            Tray?.Notify(msg);
        }
        catch (Exception ex)
        {
            _main?.SetStatus("Leave unlocked failed: " + ex.Message);
            Tray?.Notify("Leave unlocked failed: " + ex.Message, Forms.ToolTipIcon.Warning);
        }
    }

    private void OnSessionEnded(RunningSession s)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (s.LeftUnlocked) { _main?.SetStatus($"{s.Profile} was left unlocked on its own screen."); return; }
            _main?.SetStatus($"Session to {s.Profile} closed.");
            if (s.Profile.Network.AskToReconnect && DateTime.Now - s.Started > TimeSpan.FromSeconds(10))
                Tray?.Notify($"Session to {s.Profile} closed. Click here to reconnect.", Forms.ToolTipIcon.Info,
                    () => _ = ConnectAsync(s.Profile));
        });
    }

    public async Task CheckForUpdatesAsync(bool manual)
    {
        try
        {
            if (!manual) await Task.Delay(TimeSpan.FromSeconds(8));
            var update = await Updater.FindUpdateAsync();
            if (update is null)
            {
                if (manual) MessageBox.Show($"You have the latest version ({Updater.CurrentVersion}).", "RDP Launcher");
                return;
            }
            if (!manual && Settings.SkippedVersion == update.Tag) return;

            var answer = MessageBox.Show(
                $"RDP Launcher {update.Tag} is available (you have {Updater.CurrentVersion}).\n\nUpdate now? The app restarts; open sessions stay open.\n\nNo = skip this version.",
                "Update available", MessageBoxButton.YesNoCancel, MessageBoxImage.Information);
            if (answer == MessageBoxResult.No) { Settings.SkippedVersion = update.Tag; Settings.Save(); return; }
            if (answer != MessageBoxResult.Yes) return;

            await Updater.InstallAsync(update, new Progress<string>(m => _main?.SetStatus(m)));
            ExitApp();
        }
        catch (Exception ex)
        {
            if (manual) MessageBox.Show("Update check failed: " + ex.Message, "RDP Launcher");
        }
    }

    public void ExitApp()
    {
        _shutdown.Cancel();
        _hotkey?.Dispose();
        Tray?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
