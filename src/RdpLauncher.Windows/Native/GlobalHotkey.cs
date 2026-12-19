using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace RdpLauncher.Windows.Native;

/// <summary>
/// Ctrl+Alt+Shift+U anywhere on this PC = "leave unlocked" for the newest session.
/// When an RDP window has keyboard focus with Windows key combos sent to the remote
/// computer, the RDP window may capture the keys first; use the tray menu then.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    private const uint VK_U = 0x55;
    private const int Id = 0x5244;

    private readonly HwndSource _source;
    private readonly Action _pressed;
    public bool Registered { get; }
    public const string Description = "Ctrl+Alt+Shift+U";

    public GlobalHotkey(Action pressed)
    {
        _pressed = pressed;
        // Message-only window (parent HWND_MESSAGE).
        _source = new HwndSource(new HwndSourceParameters("RdpLauncherHotkey") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
        _source.AddHook(WndProc);
        Registered = RegisterHotKey(_source.Handle, Id, MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, VK_U);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == Id) { handled = true; _pressed(); }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (Registered) UnregisterHotKey(_source.Handle, Id);
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
