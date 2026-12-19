using System.Runtime.InteropServices;

namespace RdpLauncher.App.Platform.Windows;

/// <summary>
/// Ctrl+Alt+Shift+U anywhere = "leave unlocked" for the newest session. Runs its own message
/// loop thread, because RegisterHotKey(NULL) posts WM_HOTKEY to the registering thread.
/// </summary>
public sealed class Hotkey : IDisposable
{
    private const int WM_HOTKEY = 0x0312, WM_QUIT = 0x0012;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000, VK_U = 0x55;
    private const int Id = 0x5244;

    public const string Description = "Ctrl+Alt+Shift+U";
    private readonly Thread _thread;
    private uint _threadId;
    private readonly ManualResetEventSlim _ready = new();
    public bool Registered { get; private set; }

    public Hotkey(Action pressed)
    {
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            Registered = RegisterHotKey(IntPtr.Zero, Id, MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, VK_U);
            _ready.Set();
            if (!Registered) return;
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                if (msg.message == WM_HOTKEY && msg.wParam.ToInt32() == Id) pressed();
            UnregisterHotKey(IntPtr.Zero, Id);
        }) { IsBackground = true, Name = "Hotkey" };
        _thread.Start();
        _ready.Wait(2000);
    }

    public void Dispose()
    {
        if (Registered) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public int message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX, ptY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint threadId, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
