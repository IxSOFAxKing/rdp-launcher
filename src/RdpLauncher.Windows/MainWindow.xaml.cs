using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RdpLauncher.Core;
using RdpLauncher.Windows.Native;
using RdpLauncher.Windows.Services;

namespace RdpLauncher.Windows;

public partial class MainWindow : Window
{
    private sealed record Choice(object Value, string Label) { public override string ToString() => Label; }

    private readonly App _app = App.Instance;
    private readonly List<Action> _comboLoaders = new();
    private List<LocalMonitor> _monitors = new();
    private bool _loading;

    private Profile? Current => ProfileList.SelectedItem as Profile;

    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {Updater.CurrentVersion}";
        HotkeyText.Text = GlobalHotkey.Description;

        SetupCombo(DisplayModeCombo, p => p.Display.Mode, (p, v) => { p.Display.Mode = v; DrawMonitors(); },
            (DisplayMode.FullScreen, "Full screen"), (DisplayMode.Windowed, "Window"));
        SetupCombo(ScaleCombo, p => p.Display.ScalePercent, (p, v) => p.Display.ScalePercent = v,
            ((int?)null, "Match this PC"), ((int?)100, "100%"), ((int?)125, "125%"), ((int?)150, "150%"),
            ((int?)175, "175%"), ((int?)200, "200%"), ((int?)250, "250%"), ((int?)300, "300%"));
        SetupCombo(ColorCombo, p => p.Display.ColorDepth, (p, v) => p.Display.ColorDepth = v,
            (32, "Highest quality (32-bit)"), (24, "True color (24-bit)"), (16, "High color (16-bit)"), (15, "High color (15-bit)"));
        SetupCombo(AudioCombo, p => p.Audio.Playback, (p, v) => p.Audio.Playback = v,
            (AudioPlayback.ThisDevice, "On this PC"), (AudioPlayback.RemoteComputer, "On the remote computer"), (AudioPlayback.DoNotPlay, "Don't play"));
        SetupCombo(DrivesCombo, p => p.Devices.Drives, (p, v) => p.Devices.Drives = v,
            (DriveSharing.None, "Don't share drives"), (DriveSharing.All, "All drives (including ones plugged in later)"), (DriveSharing.Selected, "Selected drives"));
        SetupCombo(KeyboardCombo, p => p.Keyboard, (p, v) => p.Keyboard = v,
            (KeyboardCombos.FullScreenOnly, "Remote computer, in full screen only"), (KeyboardCombos.RemoteComputer, "Always the remote computer"), (KeyboardCombos.ThisDevice, "Always this PC"));
        SetupCombo(QualityCombo, p => p.Performance.Quality, (p, v) => p.Performance.Quality = v,
            (ConnectionQuality.AutoDetect, "Auto-detect (recommended)"), (ConnectionQuality.Lan, "LAN (10 Mbps or faster)"),
            (ConnectionQuality.Wan, "WAN"), (ConnectionQuality.HighSpeedBroadband, "Fast broadband"),
            (ConnectionQuality.LowSpeedBroadband, "Slow broadband"), (ConnectionQuality.Modem, "Very slow"));
        SetupCombo(ProgramModeCombo, p => p.Program.Mode, (p, v) => { p.Program.Mode = v; },
            (ProgramMode.FullDesktop, "Full desktop"), (ProgramMode.RemoteApp, "Single program only (RemoteApp)"), (ProgramMode.StartProgram, "Full desktop + start a program"));
        SetupCombo(GatewayCombo, p => p.Network.GatewayUsage, (p, v) => p.Network.GatewayUsage = v,
            (GatewayUsage.DoNotUse, "Never"), (GatewayUsage.IfDirectFails, "Only if a direct connection fails"), (GatewayUsage.Always, "Always"));

        _monitors = Displays.GetMonitors();
        ProfileList.ItemsSource = _app.Profiles.Profiles;
        if (_app.Profiles.Profiles.Count > 0) ProfileList.SelectedIndex = 0;
        UpdateEmptyState();
        _app.Sessions.SessionsChanged += () => Dispatcher.InvokeAsync(UpdateButtons);
    }

    // ---------- combo boxes ----------

    private void SetupCombo<T>(ComboBox combo, Func<Profile, T> get, Action<Profile, T> set, params (T value, string label)[] items)
    {
        var choices = items.Select(i => new Choice(i.value!, i.label)).ToList();
        // Null values (e.g. "Match this PC") are stored as a sentinel so the record can hold them.
        for (int i = 0; i < items.Length; i++) if (items[i].value is null) choices[i] = new Choice(NullValue.Instance, items[i].label);
        combo.ItemsSource = choices;
        combo.SelectionChanged += (_, _) =>
        {
            if (_loading || Current is null || combo.SelectedItem is not Choice c) return;
            set(Current, c.Value is NullValue ? default! : (T)c.Value);
        };
        _comboLoaders.Add(() =>
        {
            if (Current is null) return;
            object? value = get(Current);
            combo.SelectedItem = choices.FirstOrDefault(c => value is null ? c.Value is NullValue : Equals(c.Value, value)) ?? choices[0];
        });
    }

    private sealed class NullValue { public static readonly NullValue Instance = new(); }

    // ---------- profile list ----------

    private void ProfileList_SelectionChanged(object sender, SelectionChangedEventArgs e) => LoadCurrent();

    private void LoadCurrent()
    {
        _loading = true;
        try
        {
            Editor.DataContext = Current;
            Editor.IsEnabled = Current != null;
            foreach (var load in _comboLoaders) load();
            PasswordBox.Clear();
            HelperKeyBox.Clear();
            DriveLettersBox.Text = Current is null ? "" : string.Join(" ", Current.Devices.DriveLetters);
            PasswordStatus.Text = Current is null || string.IsNullOrWhiteSpace(Current.Host) ? ""
                : Credentials.Exists(Current.Host) ? $"A password is saved for {Current.Host}." : "No password saved; Remote Desktop will ask.";
            HelperStatusText.Text = Current?.Helper.ProtectedKey != null ? "A pairing key is saved." : "No pairing key saved yet.";
            BuildMonitorRows();
            DrawMonitors();
            UpdateButtons();
        }
        finally { _loading = false; }
    }

    private void UpdateEmptyState() =>
        EmptyState.Visibility = _app.Profiles.Profiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateButtons() =>
        LeaveUnlockedButton.IsEnabled = Current is { Helper.Enabled: true };

    private void RefreshList(Profile? select = null)
    {
        ProfileList.Items.Refresh();
        if (select != null) ProfileList.SelectedItem = select;
        UpdateEmptyState();
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e) => ProfileList.Items.Refresh();

    private void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = new Profile { Name = "New connection" };
        // Sensible start: every screen, this PC's main display stays main.
        p.Display.UseAllMonitors = true;
        _app.Profiles.Profiles.Add(p);
        RefreshList(p);
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        var copy = Json.Clone(Current);
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = Current.Name + " (copy)";
        _app.Profiles.Profiles.Add(copy);
        RefreshList(copy);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        if (MessageBox.Show($"Delete \"{Current}\"? A saved password stays in Windows Credential Manager.", "Delete connection",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _app.Profiles.Profiles.Remove(Current);
        _app.SaveProfiles();
        RefreshList();
        if (_app.Profiles.Profiles.Count > 0) ProfileList.SelectedIndex = 0;
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "RDP Launcher profile (*.json)|*.json|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var imported = ProfileStore.Import(File.ReadAllText(dlg.FileName));
            _app.Profiles.Profiles.AddRange(imported);
            _app.SaveProfiles();
            RefreshList(imported.LastOrDefault());
            SetStatus($"Imported {imported.Count} connection(s). Enter the password and pairing key again; they aren't exported.");
        }
        catch (Exception ex) { MessageBox.Show("Couldn't import: " + ex.Message, "Import"); }
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        var dlg = new SaveFileDialog { Filter = "RDP Launcher profile (*.json)|*.json", FileName = SafeFile(Current.ToString()) + ".json" };
        if (dlg.ShowDialog(this) != true) return;
        File.WriteAllText(dlg.FileName, ProfileStore.Export(Current));
        SetStatus("Exported (without password or pairing key). Import it in RDP Launcher on another device.");
    }

    private void Shortcut_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var path = Path.Combine(desktop, $"Connect {SafeFile(Current.ToString())}.url");
        var exe = Environment.ProcessPath ?? "";
        // A .url file can't take arguments, so use a .lnk through the WScript shell.
        try
        {
            var lnk = Path.ChangeExtension(path, ".lnk");
            var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell isn't available.");
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic link = shell.CreateShortcut(lnk);
            link.TargetPath = exe;
            link.Arguments = $"--connect \"{Current.Id}\"";
            link.IconLocation = exe + ",0";
            link.Description = $"Connect to {Current}";
            link.Save();
            SetStatus($"Shortcut created on the desktop. It runs: RdpLauncher.exe --connect \"{Current.Id}\"");
        }
        catch (Exception ex) { MessageBox.Show("Couldn't create the shortcut: " + ex.Message, "Shortcut"); }
    }

    private static string SafeFile(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private void ProfileList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Connect_Click(sender, e);

    private void Settings_Click(object sender, RoutedEventArgs e) => new SettingsWindow { Owner = this }.ShowDialog();

    // ---------- monitors ----------

    private void RefreshMonitors_Click(object sender, RoutedEventArgs e)
    {
        _monitors = Displays.GetMonitors();
        BuildMonitorRows();
        DrawMonitors();
    }

    private void MonitorCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => DrawMonitors();

    private bool IsUsed(LocalMonitor m) =>
        Current != null && (Current.Display.UseAllMonitors || Current.Display.Monitors.Any(s => s.DeviceName == m.DeviceName));

    private string? MainDevice()
    {
        if (Current is null) return null;
        var d = Current.Display;
        if (d.MainMonitor != null && _monitors.Any(m => m.DeviceName == d.MainMonitor && IsUsed(m))) return d.MainMonitor;
        // Default: this PC's main display if it's used, otherwise the first used screen.
        return _monitors.FirstOrDefault(m => m.IsPrimary && IsUsed(m))?.DeviceName ?? _monitors.FirstOrDefault(IsUsed)?.DeviceName;
    }

    private void SetUsed(LocalMonitor m, bool used)
    {
        if (Current is null) return;
        var d = Current.Display;
        if (d.UseAllMonitors)
        {
            // Switching off one screen turns "all" into an explicit list.
            d.UseAllMonitors = false;
            d.Monitors = _monitors.Select(x => FindOrNew(d, x)).ToList();
            UseAllMonitors.IsChecked = false;
        }
        var existing = d.Monitors.FirstOrDefault(s => s.DeviceName == m.DeviceName);
        if (used && existing is null) d.Monitors.Add(new MonitorSelection { DeviceName = m.DeviceName, Label = m.Resolution });
        if (!used && existing != null) d.Monitors.Remove(existing);
        if (!used && d.MainMonitor == m.DeviceName) d.MainMonitor = null;
        BuildMonitorRows();
        DrawMonitors();
    }

    private static MonitorSelection FindOrNew(DisplaySettings d, LocalMonitor m) =>
        d.Monitors.FirstOrDefault(s => s.DeviceName == m.DeviceName) ?? new MonitorSelection { DeviceName = m.DeviceName, Label = m.Resolution };

    private void SetMain(LocalMonitor m)
    {
        if (Current is null) return;
        if (!IsUsed(m)) SetUsed(m, true);
        Current.Display.MainMonitor = m.DeviceName;
        BuildMonitorRows();
        DrawMonitors();
    }

    private void UseAllMonitors_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        if (Current.Display.UseAllMonitors)
            Current.Display.Monitors = _monitors.Select(x => FindOrNew(Current.Display, x)).ToList();
        BuildMonitorRows();
        DrawMonitors();
    }

    private void BuildMonitorRows()
    {
        MonitorRows.Children.Clear();
        if (Current is null) return;
        var main = MainDevice();
        var header = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        AddColumns(header);
        AddCell(header, 0, new TextBlock { Text = "Use", FontWeight = FontWeights.SemiBold });
        AddCell(header, 1, new TextBlock { Text = "Main", FontWeight = FontWeights.SemiBold });
        AddCell(header, 2, new TextBlock { Text = "Screen", FontWeight = FontWeights.SemiBold });
        AddCell(header, 3, new TextBlock { Text = "RDP #", FontWeight = FontWeights.SemiBold });
        MonitorRows.Children.Add(header);

        foreach (var m in _monitors)
        {
            var mon = m;
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            AddColumns(row);
            var use = new CheckBox { IsChecked = IsUsed(mon), VerticalAlignment = VerticalAlignment.Center };
            use.Click += (_, _) => SetUsed(mon, use.IsChecked == true);
            var isMain = new RadioButton { GroupName = "main", IsChecked = mon.DeviceName == main, VerticalAlignment = VerticalAlignment.Center };
            isMain.Checked += (_, _) => { if (!_loading) SetMain(mon); };
            var sel = Current.Display.Monitors.FirstOrDefault(s => s.DeviceName == mon.DeviceName);
            var idBox = new TextBox
            {
                Width = 50, Margin = new Thickness(0),
                Text = sel?.RdpIdOverride?.ToString() ?? "",
                ToolTip = $"Automatic: {mon.Index}",
            };
            if (sel?.RdpIdOverride is null) idBox.Text = "";
            idBox.LostFocus += (_, _) =>
            {
                if (Current is null) return;
                var s = Current.Display.Monitors.FirstOrDefault(x => x.DeviceName == mon.DeviceName);
                if (s is null) { s = new MonitorSelection { DeviceName = mon.DeviceName, Label = mon.Resolution }; if (!Current.Display.UseAllMonitors) return; Current.Display.Monitors.Add(s); }
                s.RdpIdOverride = int.TryParse(idBox.Text.Trim(), out var v) && v >= 0 ? v : null;
                idBox.Text = s.RdpIdOverride?.ToString() ?? "";
            };
            AddCell(row, 0, use);
            AddCell(row, 1, isMain);
            AddCell(row, 2, new TextBlock { Text = mon.Describe(), VerticalAlignment = VerticalAlignment.Center });
            var idPanel = new StackPanel { Orientation = Orientation.Horizontal };
            idPanel.Children.Add(idBox);
            idPanel.Children.Add(new TextBlock { Text = $"  auto {mon.Index}", Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center });
            AddCell(row, 3, idPanel);
            MonitorRows.Children.Add(row);
        }

        var missing = Current.Display.Monitors.Where(s => _monitors.All(m => m.DeviceName != s.DeviceName)).ToList();
        if (missing.Count > 0)
            MonitorRows.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Hint"),
                Text = $"Not plugged in right now (kept in the profile): {string.Join(", ", missing.Select(s => $"{s.DeviceName.Replace(@"\\.\", "")} {s.Label}"))}",
            });
    }

    private static void AddColumns(Grid g)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
    }

    private static void AddCell(Grid g, int col, UIElement e) { Grid.SetColumn(e, col); g.Children.Add(e); }

    private void DrawMonitors()
    {
        MonitorCanvas.Children.Clear();
        if (_monitors.Count == 0 || MonitorCanvas.ActualWidth < 10) return;
        int minX = _monitors.Min(m => m.X), minY = _monitors.Min(m => m.Y);
        int maxX = _monitors.Max(m => m.X + m.Width), maxY = _monitors.Max(m => m.Y + m.Height);
        const double pad = 14;
        var scale = Math.Min((MonitorCanvas.ActualWidth - pad * 2) / (maxX - minX), (MonitorCanvas.ActualHeight - pad * 2) / (maxY - minY));
        var offsetX = (MonitorCanvas.ActualWidth - (maxX - minX) * scale) / 2;
        var offsetY = (MonitorCanvas.ActualHeight - (maxY - minY) * scale) / 2;
        var main = MainDevice();
        var accent = (Brush)FindResource("Accent");

        foreach (var m in _monitors)
        {
            var mon = m;
            var used = IsUsed(mon);
            var isMain = used && mon.DeviceName == main;
            var text = new TextBlock
            {
                Text = $"{(isMain ? "★ " : "")}{mon.Index + 1}\n{mon.Resolution}",
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = used ? Brushes.White : Brushes.DimGray,
                FontWeight = isMain ? FontWeights.Bold : FontWeights.Normal,
            };
            var box = new Border
            {
                Width = Math.Max(10, mon.Width * scale - 4),
                Height = Math.Max(10, mon.Height * scale - 4),
                Background = used ? accent : Brushes.Gainsboro,
                BorderBrush = isMain ? Brushes.Orange : (used ? accent : Brushes.Silver),
                BorderThickness = new Thickness(isMain ? 3 : 1),
                CornerRadius = new CornerRadius(3),
                Child = new Viewbox { Child = text, Margin = new Thickness(6), StretchDirection = StretchDirection.DownOnly },
                Cursor = Cursors.Hand,
                ToolTip = $"{mon.Describe()}\nClick: use / don't use. Right-click: make main.",
            };
            if (!used) box.Opacity = 0.75;
            box.MouseLeftButtonUp += (_, _) => SetUsed(mon, !IsUsed(mon));
            box.MouseRightButtonUp += (_, _) => SetMain(mon);
            Canvas.SetLeft(box, offsetX + (mon.X - minX) * scale + 2);
            Canvas.SetTop(box, offsetY + (mon.Y - minY) * scale + 2);
            MonitorCanvas.Children.Add(box);
        }
    }

    private void Identify_Click(object sender, RoutedEventArgs e) => IdentifyOverlay.Show(_monitors);

    private void MstscList_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mstsc.exe"), "/l") { UseShellExecute = false });

    // ---------- secrets ----------

    private void SavePassword_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        if (string.IsNullOrWhiteSpace(Current.Host) || string.IsNullOrWhiteSpace(Current.Username))
        { PasswordStatus.Text = "Enter the computer address and user name first."; return; }
        if (PasswordBox.Password.Length == 0) { PasswordStatus.Text = "Type the password first."; return; }
        try
        {
            Credentials.Save(Current.Host, Current.Username, PasswordBox.Password);
            PasswordBox.Clear();
            PasswordStatus.Text = $"Password saved for {Current.Host}.";
        }
        catch (Exception ex) { PasswordStatus.Text = ex.Message; }
    }

    private void RemovePassword_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null || string.IsNullOrWhiteSpace(Current.Host)) return;
        Credentials.Delete(Current.Host);
        PasswordStatus.Text = $"No password saved for {Current.Host}.";
    }

    private void SaveHelperKey_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        var key = HelperKeyBox.Password.Trim();
        if (!IsValidKey(key)) { HelperStatusText.Text = "That doesn't look like a pairing key. Copy the whole key from install-host.ps1."; return; }
        Current.Helper.ProtectedKey = Dpapi.Protect(key);
        Current.Helper.Enabled = true;
        HelperKeyBox.Clear();
        Editor.DataContext = null; Editor.DataContext = Current; // refresh the Enabled checkbox
        _app.SaveProfiles();
        HelperStatusText.Text = "Pairing key saved.";
        UpdateButtons();
    }

    private static bool IsValidKey(string key)
    {
        try { return Convert.FromBase64String(key).Length >= 16; } catch { return false; }
    }

    private async void TestHelper_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        HelperStatusText.Text = "Testing…";
        try
        {
            var typed = HelperKeyBox.Password.Trim();
            var status = await SessionManager.TestHelperAsync(Current, typed.Length > 0 ? typed : null);
            var sessions = status.Sessions.Count == 0 ? "nobody signed in"
                : string.Join(", ", status.Sessions.Select(s => $"{s.User} ({(s.IsRemote ? "remote, " : "")}{s.State.ToLowerInvariant()})"));
            HelperStatusText.Text = $"Connected to {status.Machine}, helper {status.Version}. Sessions: {sessions}.";
            var latest = await TryLatestAsync();
            if (latest != null && UpdateChecker.ParseVersion(status.Version) is Version hv && UpdateChecker.IsNewer(latest.Version, hv))
                HelperStatusText.Text += $" Helper {latest.Tag} is available: run install-host.ps1 again on {status.Machine} to update.";
        }
        catch (Exception ex) { HelperStatusText.Text = "Couldn't reach the helper: " + ex.Message; }
    }

    private static async Task<ReleaseInfo?> TryLatestAsync()
    {
        try { return await UpdateChecker.GetLatestAsync("RdpLauncher"); } catch { return null; }
    }

    // ---------- other fields ----------

    private void DriveLettersBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        Current.Devices.DriveLetters = DriveLettersBox.Text
            .Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().TrimEnd(':', '\\').ToUpperInvariant())
            .Where(s => s.Length == 1 && char.IsLetter(s[0])).Distinct().ToList();
        DriveLettersBox.Text = string.Join(" ", Current.Devices.DriveLetters);
    }

    private async void WakeNow_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        try
        {
            await WakeOnLan.SendAsync(Current.Network.MacAddress, Current.Network.BroadcastAddress, Current.Network.WakePort);
            SetStatus($"Wake-up packet sent to {Current.Network.MacAddress}.");
        }
        catch (Exception ex) { SetStatus("Couldn't send wake-up: " + ex.Message); }
    }

    // ---------- bottom bar ----------

    public void SetStatus(string text) => Dispatcher.InvokeAsync(() => StatusText.Text = text);

    private void CommitFocusedField()
    {
        // Make sure the field being typed in is written to the profile.
        if (Keyboard.FocusedElement is TextBox tb)
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        if (Keyboard.FocusedElement == DriveLettersBox) DriveLettersBox_LostFocus(this, new RoutedEventArgs());
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        CommitFocusedField();
        _app.SaveProfiles();
        ProfileList.Items.Refresh();
        SetStatus("Saved.");
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        CommitFocusedField();
        _app.SaveProfiles();
        if (Current.Display.MainMonitor is null && MainDevice() is string main && !Current.Display.UseAllMonitors)
            Current.Display.MainMonitor = main;
        await _app.ConnectAsync(Current);
    }

    private async void LeaveUnlocked_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        await _app.LeaveUnlockedAsync(Current);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        CommitFocusedField();
        _app.SaveProfiles();
        if (_app.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            if (!_app.Settings.TrayHintShown)
            {
                _app.Tray?.Notify("RDP Launcher is still running in the tray. Right-click the icon to connect or exit.");
                _app.Settings.TrayHintShown = true;
                _app.Settings.Save();
            }
            return;
        }
        _app.ExitApp();
        base.OnClosing(e);
    }
}
