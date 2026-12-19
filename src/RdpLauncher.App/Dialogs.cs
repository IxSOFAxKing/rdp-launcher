using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using RdpLauncher.Core;

namespace RdpLauncher.App;

/// <summary>Simple message boxes and the password prompt (Avalonia has none built in).</summary>
public static class Dialogs
{
    /// <summary>Shows a message with buttons; returns the clicked button's text, or null if closed.</summary>
    public static async Task<string?> AskAsync(Window? owner, string title, string message, params string[] buttons)
    {
        if (buttons.Length == 0) buttons = new[] { "OK" };
        string? result = null;
        var w = NewWindow(title, 460);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var b in buttons)
        {
            var btn = new Button { Content = b, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (b == buttons[0]) btn.Classes.Add("primary");
            btn.Click += (_, _) => { result = b; w.Close(); };
            row.Children.Add(btn);
        }
        w.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
                row,
            },
        };
        await ShowAsync(w, owner);
        return result;
    }

    public static Task InfoAsync(Window? owner, string message) => AskAsync(owner, "RDP Launcher", message, "OK");

    /// <summary>Asks for the connection's password. Returns null if cancelled.</summary>
    public static async Task<(string Password, bool Remember)?> AskPasswordAsync(Window? owner, Profile p, string storeName)
    {
        (string, bool)? result = null;
        var w = NewWindow($"Password for {p}", 420);
        var box = new TextBox { PasswordChar = '●', Watermark = "Password" };
        var remember = new CheckBox { Content = $"Remember it in {storeName}", IsChecked = true };
        var ok = new Button { Content = "Connect", Classes = { "primary" }, IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        ok.Click += (_, _) => { if (box.Text?.Length > 0) { result = (box.Text, remember.IsChecked == true); w.Close(); } };
        cancel.Click += (_, _) => w.Close();
        w.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = $"{(string.IsNullOrWhiteSpace(p.Username) ? "Your account" : p.Username)} on {p.Host}", TextWrapping = TextWrapping.Wrap },
                box,
                remember,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Children = { ok, cancel } },
            },
        };
        w.Opened += (_, _) => box.Focus();
        await ShowAsync(w, owner);
        return result;
    }

    private static Window NewWindow(string title, double width) => new()
    {
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        ShowInTaskbar = true,
        Topmost = true,
    };

    private static async Task ShowAsync(Window w, Window? owner)
    {
        if (owner is { IsVisible: true })
        {
            w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            await w.ShowDialog(owner);
            return;
        }
        var tcs = new TaskCompletionSource();
        w.Closed += (_, _) => tcs.TrySetResult();
        w.Show();
        await tcs.Task;
    }
}
