using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace RdpLauncher.App.Platform.Windows;

/// <summary>Small notification in the bottom-right corner (Windows). Click it to run its action.</summary>
public static class ToastWindow
{
    private static Window? _current;

    public static void Show(string text, Action? onClick)
    {
        _current?.Close();
        var w = new Window
        {
            SystemDecorations = SystemDecorations.None,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            CanResize = false,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            Background = new SolidColorBrush(Color.FromRgb(0x24, 0x2B, 0x36)),
            Cursor = onClick != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default,
            Content = new StackPanel
            {
                Margin = new Thickness(16, 12),
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = "RDP Launcher", FontWeight = FontWeight.SemiBold, Foreground = Brushes.White },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xDE, 0xE8)) },
                },
            },
        };
        w.PointerReleased += (_, _) => { w.Close(); onClick?.Invoke(); };
        w.Opened += (_, _) =>
        {
            var screen = w.Screens.Primary;
            if (screen is null) return;
            var area = screen.WorkingArea;
            var scale = screen.Scaling;
            var size = new PixelSize((int)(w.Bounds.Width * scale), (int)(w.Bounds.Height * scale));
            w.Position = new PixelPoint(area.Right - size.Width - (int)(16 * scale), area.Bottom - size.Height - (int)(16 * scale));
        };
        w.Show();
        _current = w;
        DispatcherTimer.RunOnce(() => { if (_current == w) { w.Close(); _current = null; } }, TimeSpan.FromSeconds(onClick != null ? 10 : 6));
    }
}
