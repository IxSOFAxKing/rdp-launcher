using System.Diagnostics;
using System.Windows;
using RdpLauncher.Windows.Native;
using RdpLauncher.Windows.Services;

namespace RdpLauncher.Windows;

public partial class SettingsWindow : Window
{
    private readonly App _app = App.Instance;

    public SettingsWindow()
    {
        InitializeComponent();
        var s = _app.Settings;
        StartWithWindows.IsChecked = s.StartWithWindows;
        StartInTray.IsChecked = s.StartInTray;
        CloseToTray.IsChecked = s.CloseToTray;
        HotkeyEnabled.IsChecked = s.HotkeyEnabled;
        HotkeyEnabled.Content = $"{GlobalHotkey.Description} = disconnect & leave unlocked (newest session)";
        CheckForUpdates.IsChecked = s.CheckForUpdates;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = _app.Settings;
        var hotkeyChanged = s.HotkeyEnabled != (HotkeyEnabled.IsChecked == true);
        s.StartWithWindows = StartWithWindows.IsChecked == true;
        s.StartInTray = StartInTray.IsChecked == true;
        s.CloseToTray = CloseToTray.IsChecked == true;
        s.HotkeyEnabled = HotkeyEnabled.IsChecked == true;
        s.CheckForUpdates = CheckForUpdates.IsChecked == true;
        try { s.Save(); }
        catch (Exception ex) { MessageBox.Show("Couldn't save settings: " + ex.Message, "Settings"); return; }
        if (hotkeyChanged) _app.ApplyHotkey();
        DialogResult = true;
    }

    private void CheckUpdates_Click(object sender, RoutedEventArgs e) => _ = _app.CheckForUpdatesAsync(manual: true);

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.Roaming);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Roaming}\"") { UseShellExecute = true });
    }
}
