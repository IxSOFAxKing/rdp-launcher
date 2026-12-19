using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RdpLauncher.App.Platform;
using RdpLauncher.App.Services;
using RdpLauncher.Core;

namespace RdpLauncher.App;

public partial class MainWindow : Window
{
    private sealed record Choice(object? Value, string Label) { public override string ToString() => Label; }

    private readonly App _app = App.Instance;
    private IPlatform Platform => _app.Platform;
    private readonly List<Action> _comboLoaders = new();
    private List<LocalMonitor> _monitors = new();
    private bool _loading;

    private Profile? Current => ProfileList.SelectedItem as Profile;

    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {Updater.CurrentVersion}";

        SetupCombo(DisplayModeCombo, p => p.Display.Mode, (p, v) => { p.Display.Mode = v; DrawMonitors(); },
            (DisplayMode.FullScreen, "Full screen"), (DisplayMode.Windowed, "Window"));
        SetupCombo(ScaleCombo, p => p.Display.ScalePercent, (p, v) => p.Display.ScalePercent = v,
            ((int?)null, "Match this device"), ((int?)100, "100%"), ((int?)125, "125%"), ((int?)150, "150%"),
            ((int?)175, "175%"), ((int?)200, "200%"), ((int?)250, "250%"), ((int?)300, "300%"));
        SetupCombo(ColorCombo, p => p.Display.ColorDepth, (p, v) => p.Display.ColorDepth = v,
            (32, "Highest quality (32-bit)"), (24, "True color (24-bit)"), (16, "High color (16-bit)"), (15, "High color (15-bit)"));
        SetupCombo(AudioCombo, p => p.Audio.Playback, (p, v) => p.Audio.Playback = v,
            (AudioPlayback.ThisDevice, "On this device"), (AudioPlayback.RemoteComputer, "On the remote computer"), (AudioPlayback.DoNotPlay, "Don't play"));
        SetupCombo(DrivesCombo, p => p.Devices.Drives, (p, v) => { p.Devices.Drives = v; UpdateDriveBox(); },
            (DriveSharing.None, "Don't share drives"),
            (DriveSharing.All, Platform.IsWindows ? "All drives (including ones plugged in later)" : "All mounted drives"),
            (DriveSharing.Selected, Platform.IsWindows ? "Selected drives" : "Selected folders"));
        SetupCombo(KeyboardCombo, p => p.Keyboard, (p, v) => p.Keyboard = v,
            (KeyboardCombos.FullScreenOnly, "Remote computer, in full screen only"), (KeyboardCombos.RemoteComputer, "Always the remote computer"), (KeyboardCombos.ThisDevice, "Always this device"));
        SetupCombo(QualityCombo, p => p.Performance.Quality, (p, v) => p.Performance.Quality = v,
            (ConnectionQuality.AutoDetect, "Auto-detect (recommended)"), (ConnectionQuality.Lan, "LAN (10 Mbps or faster)"),
            (ConnectionQuality.Wan, "WAN"), (ConnectionQuality.HighSpeedBroadband, "Fast broadband"),
            (ConnectionQuality.LowSpeedBroadband, "Slow broadband"), (ConnectionQuality.Modem, "Very slow"));
        SetupCombo(ProgramModeCombo, p => p.Program.Mode, (p, v) => p.Program.Mode = v,
            (ProgramMode.FullDesktop, "Full desktop"), (ProgramMode.RemoteApp, "Single program only (RemoteApp)"), (ProgramMode.StartProgram, "Full desktop + start a program"));
        SetupCombo(GatewayCombo, p => p.Network.GatewayUsage, (p, v) => p.Network.GatewayUsage = v,
            (GatewayUsage.DoNotUse, "Never"), (GatewayUsage.IfDirectFails, "Only if a direct connection fails"), (GatewayUsage.Always, "Always"));
        SetupCombo(FreeRdpClientCombo, p => p.Linux.Client, (p, v) => p.Linux.Client = v,
            (FreeRdpClient.Auto, "Automatic (SDL client if installed)"), (FreeRdpClient.Sdl, "sdl-freerdp3 (native Wayland)"), (FreeRdpClient.X11, "xfreerdp3 (X11 / XWayland)"));
        SetupCombo(CertificateCombo, p => p.Linux.Certificate, (p, v) => p.Linux.Certificate = v,
            (CertificateMode.TrustFirstUse, "Trust it the first time, warn if it changes"), (CertificateMode.Ignore, "Don't check it (not recommended)"));

        // Platform-specific bits
        LinuxTab.IsVisible = !Platform.IsWindows;
        RdpNumbersButton.IsVisible = Platform.CanShowRdpNumbers;
        LocationCheck.IsVisible = Platform.IsWindows;
        SwapPrimaryCheck.IsVisible = !Platform.SwitchMainDisplayByDefault;
        PasswordHint.Text = $"Saved in {Platform.PasswordStoreName}. RDP Launcher never stores it in its own files."
            + (Platform.PassesPasswordToClient ? " If none is saved, you'll be asked when you connect." : "");
        MonitorHint.Text = Platform.IsWindows
            ? "“RDP #” is filled in automatically. If Remote Desktop numbers your screens differently (compare with mstsc /l), type its number."
            : "Numbers come from FreeRDP. While connected, your chosen main screen becomes this computer's main display (KDE switches it back afterwards).";
        HotkeyHint.Text = Platform.SupportsGlobalHotkey
            ? $"While connected, leave unlocked from the tray menu, the button below, or {Platform.HotkeyDescription}. Only leave a computer unlocked where you trust everyone near it."
            : "While connected, leave unlocked from the tray menu or the button below. For a keyboard shortcut, add a KDE shortcut (System Settings → Keyboard → Shortcuts → Add New → Command) that runs:  rdp-launcher --leave-unlocked. Only leave a computer unlocked where you trust everyone near it.";

        MonitorCanvas.SizeChanged += (_, _) => DrawMonitors();
        ProfileList.ItemsSource = _app.Profiles.Profiles;
        _app.Profiles.Profiles.CollectionChanged += (_, _) => UpdateEmptyState();
        _app.Sessions.SessionsChanged += () => Dispatcher.UIThread.Post(UpdateButtons);
        Opened += async (_, _) =>
        {
            await RefreshMonitorsAsync();
            if (_app.Profiles.Profiles.Count > 0 && ProfileList.SelectedItem is null) ProfileList.SelectedIndex = 0;
            UpdateEmptyState();
            if (Platform.CheckClientInstalled(null) is string missing) SetStatus(missing);
        };
    }

    // ---------- combo boxes ----------

    private void SetupCombo<T>(ComboBox combo, Func<Profile, T> get, Action<Profile, T> set, params (T value, string label)[] items)
    {
        var choices = items.Select(i => new Choice(i.value, i.label)).ToList();
        combo.ItemsSource = choices;
        combo.SelectionChanged += (_, _) =>
        {
            if (_loading || Current is null || combo.SelectedItem is not Choice c) return;
            set(Current, c.Value is null ? default! : (T)c.Value);
        };
        _comboLoaders.Add(() =>
        {
            if (Current is null) return;
            object? value = get(Current);
            combo.SelectedItem = choices.FirstOrDefault(c => Equals(c.Value, value)) ?? choices[0];
        });
    }

    // ---------- connection list ----------

    private void ProfileList_SelectionChanged(object? sender, SelectionChangedEventArgs e) => LoadCurrent();

    private void LoadCurrent()
    {
        _loading = true;
        try
        {
            Editor.DataContext = Current;
            Editor.IsEnabled = Current != null;
            foreach (var load in _comboLoaders) load();
            PasswordBox.Text = "";
            HelperKeyBox.Text = "";
            UpdateDriveBox();
            PasswordStatus.Text = "";
            HelperStatusText.Text = Current?.Helper.ProtectedKey != null ? "A pairing key is saved." : "No pairing key saved yet.";
            BuildMonitorRows();
            DrawMonitors();
            UpdateButtons();
        }
        finally { _loading = false; }
        _ = CheckPasswordAsync();
    }

    private async Task CheckPasswordAsync()
    {
        var p = Current;
        if (p is null || string.IsNullOrWhiteSpace(p.Host)) return;
        var has = await Task.Run(() => { try { return Platform.HasPassword(p); } catch { return false; } });
        if (Current == p) PasswordStatus.Text = has ? $"A password is saved for {p.Host}." : "No password saved yet.";
    }

    private void UpdateEmptyState() => EmptyState.IsVisible = _app.Profiles.Profiles.Count == 0;

    private void UpdateButtons() => LeaveUnlockedButton.IsEnabled = Current is { Helper.Enabled: true };

    private void RefreshItem(Profile p)
    {
        // Profile isn't observable: replace it in the list so the new name shows.
        var list = _app.Profiles.Profiles;
        var i = list.IndexOf(p);
        if (i < 0) return;
        _loading = true;
        try { list[i] = p; ProfileList.SelectedItem = p; }
        finally { _loading = false; }
    }

    private void NameBox_LostFocus(object? sender, RoutedEventArgs e) { if (Current is Profile p) RefreshItem(p); }

    private void AddProfile_Click(object? sender, RoutedEventArgs e)
    {
        var p = new Profile { Name = "New connection" };
        p.Display.UseAllMonitors = true;
        _app.Profiles.Profiles.Add(p);
        ProfileList.SelectedItem = p;
        Tabs.SelectedIndex = 0;
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void DuplicateProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        var copy = Json.Clone(Current);
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = Current.Name + " (copy)";
        copy.Helper.ProtectedKey = null;
        _app.Profiles.Profiles.Add(copy);
        ProfileList.SelectedItem = copy;
        SetStatus("Duplicated. Save the pairing key again for the copy if you use the host helper.");
    }

    private async void DeleteProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        var answer = await Dialogs.AskAsync(this, "Delete connection",
            $"Delete \"{p}\"? Its saved password stays in {Platform.PasswordStoreName}.", "Delete", "Cancel");
        if (answer != "Delete") return;
        _app.Profiles.Profiles.Remove(p);
        _app.SaveProfiles();
        if (_app.Profiles.Profiles.Count > 0) ProfileList.SelectedIndex = 0;
    }

    private async void ImportProfile_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import connection",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("RDP Launcher connection") { Patterns = new[] { "*.json" } }, FilePickerFileTypes.All },
        });
        if (files.Count == 0) return;
        try
        {
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream);
            var imported = ProfileStore.Import(await reader.ReadToEndAsync());
            foreach (var p in imported) _app.Profiles.Profiles.Add(p);
            _app.SaveProfiles();
            ProfileList.SelectedItem = imported.LastOrDefault();
            SetStatus($"Imported {imported.Count} connection(s). Save the password and pairing key again on this device; they aren't exported.");
        }
        catch (Exception ex) { await Dialogs.InfoAsync(this, "Couldn't import: " + ex.Message); }
    }

    private async void ExportProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export connection",
            SuggestedFileName = SafeFile(p.ToString()) + ".json",
            DefaultExtension = "json",
        });
        if (file is null) return;
        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(ProfileStore.Export(p));
        SetStatus("Exported (without password or pairing key). Import it in RDP Launcher on your other device.");
    }

    private static string SafeFile(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '/' ? '_' : c));

    private async void Shortcut_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        CommitAndSave();
        try { SetStatus("Shortcut added to " + Platform.CreateShortcut(p)); }
        catch (Exception ex) { await Dialogs.InfoAsync(this, ex.Message); }
    }

    private void ProfileList_DoubleTapped(object? sender, TappedEventArgs e) => Connect_Click(sender, e);

    private async void Settings_Click(object? sender, RoutedEventArgs e) => await new SettingsWindow().ShowDialog(this);

    // ---------- screens ----------

    private async Task RefreshMonitorsAsync()
    {
        var profile = Current;
        _monitors = await Task.Run(() => { try { return Platform.GetMonitors(profile); } catch { return new List<LocalMonitor>(); } });
        BuildMonitorRows();
        DrawMonitors();
    }

    private async void RefreshMonitors_Click(object? sender, RoutedEventArgs e) => await RefreshMonitorsAsync();

    private bool IsUsed(LocalMonitor m) =>
        Current != null && (Current.Display.UseAllMonitors || Current.Display.Monitors.Any(s => s.DeviceName == m.DeviceName));

    private string? MainDevice() => Current is null ? null : MonitorResolver.MainDevice(Current, _monitors);

    private static MonitorSelection FindOrNew(DisplaySettings d, LocalMonitor m) =>
        d.Monitors.FirstOrDefault(s => s.DeviceName == m.DeviceName) ?? new MonitorSelection { DeviceName = m.DeviceName, Label = m.Resolution };

    private void SetUsed(LocalMonitor m, bool used)
    {
        if (Current is null) return;
        var d = Current.Display;
        if (d.UseAllMonitors)
        {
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

    private void SetMain(LocalMonitor m)
    {
        if (Current is null) return;
        if (!IsUsed(m)) SetUsed(m, true);
        Current.Display.MainMonitor = m.DeviceName;
        BuildMonitorRows();
        DrawMonitors();
    }

    private void UseAllMonitors_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        Current.Display.UseAllMonitors = UseAllMonitors.IsChecked == true;
        if (Current.Display.UseAllMonitors)
            Current.Display.Monitors = _monitors.Select(x => FindOrNew(Current.Display, x)).ToList();
        BuildMonitorRows();
        DrawMonitors();
    }

    private void BuildMonitorRows()
    {
        MonitorRows.Children.Clear();
        if (Current is null) return;
        if (_monitors.Count == 0)
        {
            MonitorRows.Children.Add(new TextBlock { Classes = { "hint" }, Text = Platform.CheckClientInstalled(Current) ?? "No screens found. Click Refresh." });
            return;
        }
        var main = MainDevice();
        MonitorRows.Children.Add(Row(
            new TextBlock { Text = "Use", FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = "Main", FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = "Screen", FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = "RDP #", FontWeight = FontWeight.SemiBold }));

        foreach (var m in _monitors)
        {
            var mon = m;
            var use = new CheckBox { IsChecked = IsUsed(mon) };
            use.Click += (_, _) => SetUsed(mon, use.IsChecked == true);
            var isMain = new RadioButton { GroupName = "main", IsChecked = mon.DeviceName == main };
            isMain.IsCheckedChanged += (_, _) => { if (!_loading && isMain.IsChecked == true) SetMain(mon); };
            var sel = Current.Display.Monitors.FirstOrDefault(s => s.DeviceName == mon.DeviceName);
            var idBox = new TextBox { Width = 56, Text = sel?.RdpIdOverride?.ToString() ?? "", Watermark = mon.RdpId.ToString() };
            ToolTip.SetTip(idBox, $"Automatic: {mon.RdpId}. Type a number only if Remote Desktop uses a different one.");
            idBox.LostFocus += (_, _) =>
            {
                if (Current is null) return;
                var s = Current.Display.Monitors.FirstOrDefault(x => x.DeviceName == mon.DeviceName);
                if (s is null) return;
                s.RdpIdOverride = int.TryParse(idBox.Text?.Trim(), out var v) && v >= 0 ? v : null;
                idBox.Text = s.RdpIdOverride?.ToString() ?? "";
            };
            idBox.IsEnabled = sel != null;
            MonitorRows.Children.Add(Row(use, isMain,
                new TextBlock { Text = mon.Describe() + (mon.DeviceName.StartsWith(@"\\.\") ? "" : $"  [{mon.DeviceName}]"), VerticalAlignment = VerticalAlignment.Center },
                idBox));
        }

        var missing = Current.Display.Monitors.Where(s => _monitors.All(m => m.DeviceName != s.DeviceName)).ToList();
        if (missing.Count > 0 && !Current.Display.UseAllMonitors)
            MonitorRows.Children.Add(new TextBlock
            {
                Classes = { "hint" },
                Text = "Not connected right now (kept in the connection): " + string.Join(", ", missing.Select(s => $"{s.DeviceName.Replace(@"\\.\", "")} {s.Label}")),
            });
    }

    private static Grid Row(Control use, Control main, Control screen, Control id)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("56,56,*,90"), Margin = new Thickness(0, 1) };
        Grid.SetColumn(use, 0); Grid.SetColumn(main, 1); Grid.SetColumn(screen, 2); Grid.SetColumn(id, 3);
        use.VerticalAlignment = VerticalAlignment.Center; main.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(use); g.Children.Add(main); g.Children.Add(screen); g.Children.Add(id);
        return g;
    }

    private void DrawMonitors()
    {
        MonitorCanvas.Children.Clear();
        var bounds = MonitorCanvas.Bounds;
        if (_monitors.Count == 0 || bounds.Width < 10 || Current is null) return;
        int minX = _monitors.Min(m => m.X), minY = _monitors.Min(m => m.Y);
        int maxX = _monitors.Max(m => m.X + m.Width), maxY = _monitors.Max(m => m.Y + m.Height);
        const double pad = 14;
        var scale = Math.Min((bounds.Width - pad * 2) / Math.Max(1, maxX - minX), (bounds.Height - pad * 2) / Math.Max(1, maxY - minY));
        var offsetX = (bounds.Width - (maxX - minX) * scale) / 2;
        var offsetY = (bounds.Height - (maxY - minY) * scale) / 2;
        var main = MainDevice();
        var accent = new SolidColorBrush(Color.Parse("#206EDC"));

        foreach (var m in _monitors)
        {
            var mon = m;
            var used = IsUsed(mon);
            var isMain = used && mon.DeviceName == main;
            var box = new Border
            {
                Width = Math.Max(10, mon.Width * scale - 4),
                Height = Math.Max(10, mon.Height * scale - 4),
                Background = used ? accent : new SolidColorBrush(Color.Parse("#DCDFE4")),
                BorderBrush = isMain ? Brushes.Orange : (used ? accent : Brushes.Silver),
                BorderThickness = new Thickness(isMain ? 3 : 1),
                CornerRadius = new CornerRadius(3),
                Opacity = used ? 1 : 0.8,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new Viewbox
                {
                    Margin = new Thickness(6),
                    StretchDirection = StretchDirection.DownOnly,
                    Child = new TextBlock
                    {
                        Text = $"{(isMain ? "★ " : "")}{mon.RdpId + 1}\n{mon.Resolution}",
                        TextAlignment = TextAlignment.Center,
                        Foreground = used ? Brushes.White : Brushes.DimGray,
                        FontWeight = isMain ? FontWeight.Bold : FontWeight.Normal,
                    },
                },
            };
            ToolTip.SetTip(box, $"{mon.Describe()}\nClick: use / don't use. Right-click: make main.");
            box.PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton == MouseButton.Right) SetMain(mon);
                else if (e.InitialPressMouseButton == MouseButton.Left) SetUsed(mon, !IsUsed(mon));
            };
            Canvas.SetLeft(box, offsetX + (mon.X - minX) * scale + 2);
            Canvas.SetTop(box, offsetY + (mon.Y - minY) * scale + 2);
            MonitorCanvas.Children.Add(box);
        }
    }

    private void Identify_Click(object? sender, RoutedEventArgs e) => Platform.IdentifyScreens(_monitors);
    private void RdpNumbers_Click(object? sender, RoutedEventArgs e) => Platform.ShowRdpNumbers();

    // ---------- drives ----------

    private void UpdateDriveBox()
    {
        var show = Current?.Devices.Drives == DriveSharing.Selected;
        DriveListLabel.IsVisible = DriveListBox.IsVisible = show;
        if (Current is null) return;
        if (Platform.IsWindows)
        {
            DriveListLabel.Text = "Drive letters to share, e.g. C D";
            DriveListBox.Text = string.Join(" ", Current.Devices.DriveLetters);
        }
        else
        {
            DriveListLabel.Text = "Folders to share, separated by ; (e.g. /home/adam;/mnt/media)";
            DriveListBox.Text = string.Join(";", Current.Devices.DrivePaths);
        }
    }

    private void DriveListBox_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        var text = DriveListBox.Text ?? "";
        if (Platform.IsWindows)
            Current.Devices.DriveLetters = text.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim().TrimEnd(':', '\\').ToUpperInvariant())
                .Where(s => s.Length == 1 && char.IsLetter(s[0])).Distinct().ToList();
        else
            Current.Devices.DrivePaths = text.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.StartsWith('/') || s.StartsWith('~'))
                .Select(s => s.StartsWith('~') ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + s[1..] : s)
                .Distinct().ToList();
        UpdateDriveBox();
    }

    // ---------- secrets ----------

    private async void SavePassword_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        if (string.IsNullOrWhiteSpace(p.Host) || string.IsNullOrWhiteSpace(p.Username))
        { PasswordStatus.Text = "Enter the computer address and user name first."; return; }
        var pw = PasswordBox.Text ?? "";
        if (pw.Length == 0) { PasswordStatus.Text = "Type the password first."; return; }
        try
        {
            await Task.Run(() => Platform.SavePassword(p, pw));
            PasswordBox.Text = "";
            PasswordStatus.Text = $"Password saved for {p.Host}.";
        }
        catch (Exception ex) { PasswordStatus.Text = ex.Message; }
    }

    private async void RemovePassword_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p || string.IsNullOrWhiteSpace(p.Host)) return;
        await Task.Run(() => Platform.DeletePassword(p));
        PasswordStatus.Text = $"No password saved for {p.Host}.";
    }

    private async void SaveHelperKey_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        var key = (HelperKeyBox.Text ?? "").Trim();
        if (!IsValidKey(key)) { HelperStatusText.Text = "That doesn't look like a pairing key. Copy the whole key that install-host.ps1 printed."; return; }
        try
        {
            p.Helper.ProtectedKey = await Task.Run(() => Platform.ProtectHelperKey(p, key));
            p.Helper.Enabled = true;
            HelperKeyBox.Text = "";
            Editor.DataContext = null; Editor.DataContext = p; // refresh the Enabled checkbox
            _app.SaveProfiles();
            HelperStatusText.Text = "Pairing key saved.";
            UpdateButtons();
        }
        catch (Exception ex) { HelperStatusText.Text = ex.Message; }
    }

    private static bool IsValidKey(string key)
    {
        try { return Convert.FromBase64String(key).Length >= 16; } catch { return false; }
    }

    private async void TestHelper_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        HelperStatusText.Text = "Testing…";
        try
        {
            var typed = (HelperKeyBox.Text ?? "").Trim();
            var status = await _app.Sessions.TestHelperAsync(p, typed.Length > 0 ? typed : null);
            var sessions = status.Sessions.Count == 0 ? "nobody signed in"
                : string.Join(", ", status.Sessions.Select(s => $"{s.User} ({(s.IsRemote ? "remote, " : "")}{s.State.ToLowerInvariant()})"));
            HelperStatusText.Text = $"Connected to {status.Machine}, helper {status.Version}. Sessions: {sessions}.";
            try
            {
                var latest = await UpdateChecker.GetLatestAsync("RdpLauncher");
                if (latest != null && UpdateChecker.ParseVersion(status.Version) is Version hv && UpdateChecker.IsNewer(latest.Version, hv))
                    HelperStatusText.Text += $" Helper {latest.Tag} is available: run install-host.ps1 again on {status.Machine} to update.";
            }
            catch { }
        }
        catch (Exception ex) { HelperStatusText.Text = "Couldn't reach the helper: " + ex.Message; }
    }

    // ---------- other ----------

    private async void WakeNow_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        try
        {
            await WakeOnLan.SendAsync(p.Network.MacAddress, p.Network.BroadcastAddress, p.Network.WakePort);
            SetStatus($"Wake-up packet sent to {p.Network.MacAddress}.");
        }
        catch (Exception ex) { SetStatus("Couldn't send wake-up: " + ex.Message); }
    }

    private async void ShowCommand_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        try
        {
            var text = await Task.Run(() => Platform.DescribeCommand(p, MonitorResolver.ResolveIds(p, _monitors)));
            await Dialogs.AskAsync(this, "FreeRDP command", text, "Close");
        }
        catch (Exception ex) { await Dialogs.InfoAsync(this, ex.Message); }
    }

    private void OpenLog_Click(object? sender, RoutedEventArgs e)
    {
        var log = Path.Combine(AppPaths.Data, "last-session.log");
        if (File.Exists(log)) Platform.OpenFolder(log);
        else SetStatus("No session log yet.");
    }

    public void SetStatus(string text) => Dispatcher.UIThread.Post(() => StatusText.Text = text);

    private void CommitAndSave()
    {
        if (FocusManager?.GetFocusedElement() == DriveListBox) DriveListBox_LostFocus(this, new RoutedEventArgs());
        _app.SaveProfiles();
        if (Current is Profile p) RefreshItem(p);
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        CommitAndSave();
        SetStatus("Saved.");
    }

    private async void Connect_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is not Profile p) return;
        CommitAndSave();
        if (p.Display.MainMonitor is null && !p.Display.UseAllMonitors && MainDevice() is string main)
            p.Display.MainMonitor = main;
        await _app.ConnectAsync(p);
    }

    private async void LeaveUnlocked_Click(object? sender, RoutedEventArgs e)
    {
        if (Current is Profile p) await _app.LeaveUnlockedAsync(p);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!Program.SmokeTest) _app.SaveProfiles();
        if (_app.Settings.CloseToTray && _app.HasTray && !Program.SmokeTest)
        {
            e.Cancel = true;
            Hide();
            if (!_app.Settings.TrayHintShown)
            {
                Platform.Notify("RDP Launcher is still running in the tray. Use its icon to connect or exit.");
                _app.Settings.TrayHintShown = true;
                _app.Settings.Save();
            }
            return;
        }
        base.OnClosing(e);
        if (!Program.SmokeTest) _app.ExitApp();
    }

    /// <summary>CI check: load a connection and visit every tab.</summary>
    public async Task SmokeTestAsync()
    {
        ProfileList.SelectedIndex = 0;
        for (var i = 0; i < Tabs.ItemCount; i++)
        {
            Tabs.SelectedIndex = i;
            await Task.Delay(150);
        }
        _monitors = new List<LocalMonitor>
        {
            new(0, "DP-1", "Ultrawide", 0, 0, 3440, 1440, true),
            new(1, "DP-2", "Portrait", 3440, -500, 1440, 2560, false),
        };
        Tabs.SelectedIndex = 1;
        await Task.Delay(150);
        BuildMonitorRows();
        DrawMonitors();
        SetUsed(_monitors[1], false);
        SetMain(_monitors[1]);
        if (Current!.Display.MainMonitor != "DP-2") throw new Exception("main display selection failed");
        var ids = MonitorResolver.ResolveIds(Current, _monitors);
        if (ids is null || ids[0] != 1) throw new Exception("monitor order wrong");
        _ = Platform.DescribeCommand(Current, ids);
        await Task.Delay(150);
    }
}
