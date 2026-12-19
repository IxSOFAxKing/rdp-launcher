using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using RdpLauncher.App.Platform;
using RdpLauncher.App.Services;
using RdpLauncher.Core;

namespace RdpLauncher.App;

public partial class App : Application
{
    private readonly CancellationTokenSource _shutdown = new();
    private IDisposable? _hotkey;
    private TrayIcon? _tray;
    private MainWindow? _main;

    public static App Instance => (App)Current!;
    public IPlatform Platform { get; } = PlatformServices.Current;
    public ProfileStore Profiles { get; } = new(AppPaths.Profiles);
    public AppSettings Settings { get; private set; } = new();
    public SessionManager Sessions { get; private set; } = null!;
    public MainWindow? Main => _main;
    private IClassicDesktopStyleApplicationLifetime? Desktop => ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        Sessions = new SessionManager(Platform);
        Settings = AppSettings.Load();

        if (Program.SmokeTest) { Dispatcher.UIThread.Post(RunSmokeTest); return; }

        string? loadError = null;
        try { Profiles.Load(); }
        catch (Exception ex)
        {
            loadError = $"Couldn't read your connections ({ex.Message}). The file was kept as profiles.json.bad.";
            try { File.Copy(AppPaths.Profiles, AppPaths.Profiles + ".bad", overwrite: true); } catch { }
        }

        BuildTray();
        Profiles.Profiles.CollectionChanged += (_, _) => RebuildTrayMenu();
        Sessions.SessionsChanged += () => Dispatcher.UIThread.Post(RebuildTrayMenu);
        Sessions.SessionEnded += (s, problem) => Dispatcher.UIThread.Post(() => OnSessionEnded(s, problem));
        ApplyHotkey();
        CommandPipe.Listen(args => Dispatcher.UIThread.Post(() => HandleCommand(args)), _shutdown.Token);

        var args = Program.Args;
        var handled = HandleCommand(args);
        if (!handled && !(args.Contains("--tray") && Settings.StartInTray)) ShowMain();
        if (loadError != null) _ = Dialogs.InfoAsync(_main, loadError);
        if (Settings.CheckForUpdates) _ = CheckForUpdatesAsync(manual: false);
    }

    // ---------- commands ----------

    public bool HandleCommand(string[] args)
    {
        string? Arg(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : null;
        }
        Profile? Find(string key) => Profiles.Profiles.FirstOrDefault(p =>
            string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase) || p.Id == key);

        if (args.Contains("--connect"))
        {
            var key = Arg("--connect") ?? "";
            if (Find(key) is Profile p) _ = ConnectAsync(p);
            else Platform.Notify($"No connection named \"{key}\".");
            return true;
        }
        if (args.Contains("--leave-unlocked"))
        {
            var key = Arg("--leave-unlocked");
            var p = key is null ? Sessions.Newest?.Profile : Find(key);
            if (p != null) _ = LeaveUnlockedAsync(p);
            else Platform.Notify(key is null ? "No session is open." : $"No connection named \"{key}\".");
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
        if (!Settings.HotkeyEnabled || !Platform.SupportsGlobalHotkey) return;
        _hotkey = Platform.RegisterLeaveUnlockedHotkey(() =>
        {
            var s = Sessions.Newest;
            if (s is null) Platform.Notify("No session is open.");
            else _ = LeaveUnlockedAsync(s.Profile);
        });
        if (_hotkey is null) Platform.Notify($"{Platform.HotkeyDescription} is already used by another app.");
    }

    public void SaveProfiles()
    {
        try { Profiles.Save(); }
        catch (Exception ex) { _ = Dialogs.InfoAsync(_main, "Couldn't save your connections: " + ex.Message); }
    }

    private void SetStatus(string text) => _main?.SetStatus(text);

    public async Task ConnectAsync(Profile profile)
    {
        try
        {
            var session = await Sessions.ConnectAsync(profile, AskPasswordAsync, new Progress<string>(SetStatus));
            if (session != null) SetStatus($"Connected to {profile}.");
            else SetStatus("Cancelled.");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
            if (_main is { IsVisible: true }) await Dialogs.InfoAsync(_main, ex.Message);
            else Platform.Notify(ex.Message);
        }
    }

    private async Task<string?> AskPasswordAsync(Profile p)
    {
        var answer = await Dialogs.AskPasswordAsync(_main, p, Platform.PasswordStoreName);
        if (answer is null) return null;
        if (answer.Value.Remember)
        {
            try { Platform.SavePassword(p, answer.Value.Password); }
            catch (Exception ex) { Platform.Notify(ex.Message); }
        }
        return answer.Value.Password;
    }

    public async Task LeaveUnlockedAsync(Profile profile)
    {
        try
        {
            var msg = await Sessions.LeaveUnlockedAsync(profile);
            SetStatus(msg);
            Platform.Notify(msg);
        }
        catch (Exception ex)
        {
            SetStatus("Leave unlocked failed: " + ex.Message);
            Platform.Notify("Leave unlocked failed: " + ex.Message);
        }
    }

    private void OnSessionEnded(RunningSession s, string? problem)
    {
        if (s.LeftUnlocked) { SetStatus($"{s.Profile} was left unlocked on its own screen."); return; }
        if (problem != null)
        {
            var msg = $"The connection to {s.Profile} failed:\n{problem}";
            SetStatus(msg.Replace('\n', ' '));
            Platform.Notify(msg);
            return;
        }
        SetStatus($"Session to {s.Profile} closed.");
        if (s.Profile.Network.AskToReconnect && DateTime.Now - s.Started > TimeSpan.FromSeconds(10))
            Platform.Notify($"Session to {s.Profile} closed. Click to reconnect.", () => _ = ConnectAsync(s.Profile));
    }

    // ---------- tray ----------

    private void BuildTray()
    {
        try
        {
            _tray = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://RdpLauncher/Assets/app.png"))),
                ToolTipText = "RDP Launcher",
                IsVisible = true,
            };
            _tray.Clicked += (_, _) => ShowMain();
            TrayIcon.SetIcons(this, new TrayIcons { _tray });
            RebuildTrayMenu();
        }
        catch { _tray = null; } // no tray available (e.g. no status notifier host)
    }

    private void RebuildTrayMenu()
    {
        if (_tray is null) return;
        var menu = new NativeMenu();
        NativeMenuItem Item(string header, Action click, bool enabled = true)
        {
            var item = new NativeMenuItem(header) { IsEnabled = enabled };
            item.Click += (_, _) => click();
            return item;
        }

        if (Profiles.Profiles.Count == 0) menu.Items.Add(Item("No connections yet", () => { }, false));
        foreach (var p in Profiles.Profiles.ToList())
        {
            var profile = p;
            menu.Items.Add(Item("Connect: " + profile, () => _ = ConnectAsync(profile)));
        }
        var running = Sessions.Running;
        if (running.Count > 0)
        {
            menu.Items.Add(new NativeMenuItemSeparator());
            foreach (var s in running)
            {
                var profile = s.Profile;
                menu.Items.Add(Item($"Disconnect & leave unlocked: {profile}", () => _ = LeaveUnlockedAsync(profile), profile.Helper.Enabled));
            }
        }
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(Item("Open RDP Launcher", ShowMain));
        menu.Items.Add(Item("Check for updates", () => _ = CheckForUpdatesAsync(manual: true)));
        menu.Items.Add(Item("Exit", ExitApp));
        _tray.Menu = menu;
    }

    public bool HasTray => _tray != null;

    // ---------- updates ----------

    public async Task CheckForUpdatesAsync(bool manual)
    {
        try
        {
            if (!manual) await Task.Delay(TimeSpan.FromSeconds(8));
            var update = await Updater.FindUpdateAsync();
            if (update is null)
            {
                if (manual) await Dialogs.InfoAsync(_main, $"You have the latest version ({Updater.CurrentVersion}).");
                return;
            }
            if (!manual && Settings.SkippedVersion == update.Tag) return;

            var answer = await Dialogs.AskAsync(_main, "Update available",
                $"RDP Launcher {update.Tag} is available (you have {Updater.CurrentVersion}).\n\nUpdating restarts the app. Open sessions stay open.",
                "Update now", "Skip this version", "Later");
            if (answer == "Skip this version") { Settings.SkippedVersion = update.Tag; Settings.Save(); return; }
            if (answer != "Update now") return;

            await Updater.InstallAsync(update, new Progress<string>(SetStatus));
            ExitApp();
        }
        catch (Exception ex)
        {
            if (manual) await Dialogs.InfoAsync(_main, "Update check failed: " + ex.Message);
        }
    }

    public void ExitApp()
    {
        _shutdown.Cancel();
        _hotkey?.Dispose();
        if (_tray != null) _tray.IsVisible = false;
        Desktop?.Shutdown();
    }

    // ---------- CI smoke test: build every screen without a real profile store ----------

    private async void RunSmokeTest()
    {
        var code = 0;
        try
        {
            var p = new Profile { Name = "Smoke test", Host = "example.invalid", Username = "adam" };
            p.Display.UseAllMonitors = true;
            Profiles.Profiles.Add(p);
            var w = new MainWindow();
            w.Show();
            await w.SmokeTestAsync();
            var s = new SettingsWindow();
            s.Show();
            await Task.Delay(300);
            s.Close();
            w.Close();
            Console.WriteLine("SMOKE TEST OK");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("SMOKE TEST FAILED: " + ex);
            code = 1;
        }
        Desktop?.Shutdown(code);
    }
}
