using System.Windows;
using Forms = System.Windows.Forms;

namespace RdpLauncher.Windows;

/// <summary>Notification-area icon with quick connect and leave-unlocked.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly App _app;
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu = new();
    private Action? _balloonAction;
    private bool _disposed;

    public TrayIcon(App app)
    {
        _app = app;
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))?.Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = stream != null ? new System.Drawing.Icon(stream) : System.Drawing.SystemIcons.Application,
            Text = "RDP Launcher",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _menu.Opening += (_, _) => BuildMenu();
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) _app.ShowMain(); };
        _icon.BalloonTipClicked += (_, _) => { var a = _balloonAction; _balloonAction = null; a?.Invoke(); };
        _icon.BalloonTipClosed += (_, _) => _balloonAction = null;
        BuildMenu();
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();
        var profiles = _app.Profiles.Profiles;
        if (profiles.Count == 0) _menu.Items.Add(new Forms.ToolStripMenuItem("No profiles yet") { Enabled = false });
        foreach (var p in profiles)
        {
            var profile = p;
            _menu.Items.Add(new Forms.ToolStripMenuItem("Connect: " + profile, null, (_, _) => _ = _app.ConnectAsync(profile)));
        }

        var running = _app.Sessions.Running;
        if (running.Count > 0)
        {
            _menu.Items.Add(new Forms.ToolStripSeparator());
            foreach (var s in running)
            {
                var profile = s.Profile;
                _menu.Items.Add(new Forms.ToolStripMenuItem($"Disconnect && leave unlocked: {profile}", null,
                    (_, _) => _ = _app.LeaveUnlockedAsync(profile)) { Enabled = profile.Helper.Enabled });
            }
        }

        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(new Forms.ToolStripMenuItem("Open RDP Launcher", null, (_, _) => _app.ShowMain()));
        _menu.Items.Add(new Forms.ToolStripMenuItem("Check for updates", null, (_, _) => _ = _app.CheckForUpdatesAsync(manual: true)));
        _menu.Items.Add(new Forms.ToolStripMenuItem("Exit", null, (_, _) => _app.ExitApp()));
    }

    public void Notify(string text, Forms.ToolTipIcon icon = Forms.ToolTipIcon.Info, Action? onClick = null)
    {
        if (_disposed) return;
        _balloonAction = onClick;
        _icon.ShowBalloonTip(5000, "RDP Launcher", text, icon);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
