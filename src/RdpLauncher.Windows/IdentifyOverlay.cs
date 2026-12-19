using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RdpLauncher.Windows.Native;

namespace RdpLauncher.Windows;

/// <summary>Shows a big number on each screen for a few seconds.</summary>
public static class IdentifyOverlay
{
    public static void Show(IEnumerable<LocalMonitor> monitors)
    {
        var windows = new List<Window>();
        foreach (var m in monitors)
        {
            var mon = m;
            var w = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = false,
                Width = 260,
                Height = 200,
                Content = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(230, 32, 110, 220)),
                    CornerRadius = new CornerRadius(12),
                    Child = new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock { Text = (mon.Index + 1).ToString(), FontSize = 96, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                            new TextBlock { Text = $"{mon.Resolution}  ·  RDP {mon.Index}", FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                        },
                    },
                },
            };
            // Position in real pixels, so it lands on the right screen whatever its scaling.
            w.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                SetWindowPos(hwnd, IntPtr.Zero, mon.X + 40, mon.Y + 40, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            };
            w.Show();
            windows.Add(w);
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => { timer.Stop(); foreach (var w in windows) w.Close(); };
        timer.Start();
    }

    private const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
