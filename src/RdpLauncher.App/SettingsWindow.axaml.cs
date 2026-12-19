using Avalonia.Controls;
using Avalonia.Interactivity;
using RdpLauncher.App.Services;

namespace RdpLauncher.App;

public partial class SettingsWindow : Window
{
    private readonly App _app = App.Instance;

    public SettingsWindow()
    {
        InitializeComponent();
        var s = _app.Settings;
        var platform = _app.Platform;
        StartWithSystem.IsChecked = s.StartWithSystem;
        StartInTray.IsChecked = s.StartInTray;
        CloseToTray.IsChecked = s.CloseToTray;
        CheckForUpdates.IsChecked = s.CheckForUpdates;

        HotkeyEnabled.IsVisible = platform.SupportsGlobalHotkey;
        HotkeyEnabled.IsChecked = s.HotkeyEnabled;
        HotkeyEnabled.Content = $"{platform.HotkeyDescription} = disconnect & leave unlocked (newest session)";
        HotkeyHelp.IsVisible = !platform.SupportsGlobalHotkey;
        HotkeyHelp.Text = "Keyboard shortcut: in KDE System Settings → Keyboard → Shortcuts → Add New → Command, enter  rdp-launcher --leave-unlocked  and pick a key combination.";

        var exe = platform.IsWindows ? "RdpLauncher.exe" : "rdp-launcher";
        CommandHelp.Text =
            $"{exe} --connect \"Laptop\"\n" +
            $"{exe} --leave-unlocked \"Laptop\"\n" +
            $"{exe} --leave-unlocked          (newest session)\n" +
            $"{exe} --tray";
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var s = _app.Settings;
        var hotkeyChanged = s.HotkeyEnabled != (HotkeyEnabled.IsChecked == true);
        s.StartWithSystem = StartWithSystem.IsChecked == true;
        s.StartInTray = StartInTray.IsChecked == true;
        s.CloseToTray = CloseToTray.IsChecked == true;
        s.HotkeyEnabled = HotkeyEnabled.IsChecked == true;
        s.CheckForUpdates = CheckForUpdates.IsChecked == true;
        try
        {
            s.Save();
            _app.Platform.SetStartWithSystem(s.StartWithSystem);
        }
        catch (Exception ex)
        {
            await Dialogs.InfoAsync(this, "Couldn't save settings: " + ex.Message);
            return;
        }
        if (hotkeyChanged) _app.ApplyHotkey();
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void CheckUpdates_Click(object? sender, RoutedEventArgs e) => _ = _app.CheckForUpdatesAsync(manual: true);

    private void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.Config);
        _app.Platform.OpenFolder(AppPaths.Config);
    }
}
