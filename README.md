# RDP Launcher

A friendlier front end for Remote Desktop, as **one app for Windows and Linux**:

- **Windows:** writes the `.rdp` settings and runs Windows' own Remote Desktop (`mstsc`).
- **Linux** (made for CachyOS / Arch with KDE Plasma): runs **FreeRDP 3**.

Connections use the same format on both, so you can export on one and import on the other.
An Android client is planned.

## Features

- **Screen picker:** click which screens to use, and star the one that should be the remote
  computer's **main display**. Linux switches KDE's main display while you're connected and
  switches it back afterwards; Windows has that as a backup option.
- **Audio routing:** play the remote sound on this device, on the remote computer, or not at
  all, plus microphone pass-through.
- **Disconnect & leave unlocked:** ends the connection and leaves the remote computer signed in
  on its own screen instead of the sign-in screen (needs the host helper, below).
- **Wake-on-LAN** before connecting, **auto-reconnect**, and a click-to-reconnect notification.
- **Saved connections**, a **tray icon** with quick connect, **one-click shortcuts**, a command line.
- Everything else Remote Desktop offers: clipboard, drives/folders, printers, webcams, USB, smart
  cards, COM ports; where Windows key combos go; full screen or window, resizing, scaling,
  colors, connection bar; speed presets; RemoteApp or start a program; RD Gateway; admin session.
- Passwords: on Windows in **Windows Credential Manager**; on Linux in the app's own encrypted
  file (`~/.config/rdp-launcher/secrets.json`, key in `~/.local/share/rdp-launcher/secrets.key`,
  both readable only by your account; no keyring needed). On Linux the password reaches
  FreeRDP through a private pipe, not the command line.
- **Updates** from GitHub Releases, in the app.

## Install

### Linux client (CachyOS / KDE)

```bash
curl -fsSL https://github.com/IxSOFAxKing/rdp-launcher/releases/latest/download/install-linux.sh | bash
```

It installs `~/.local/bin/rdp-launcher`, adds **RDP Launcher** to the app menu, and offers to
install what it needs: `freerdp` (3.x), `libnotify`, `libkscreen`.

### Windows client

Download **RdpLauncher.exe** from the [latest release](https://github.com/IxSOFAxKing/rdp-launcher/releases/latest)
and put it in a folder you own, e.g. `%LOCALAPPDATA%\Programs\RdpLauncher\` (in-app updates can't
write to Program Files). SmartScreen may warn because it isn't signed: **More info → Run anyway**.

### Host helper (on the Windows computer you connect TO)

Needs Windows **Pro** or higher with Remote Desktop on. Download **install-host.ps1** from the latest
release, then in **PowerShell as administrator**:

```powershell
powershell -ExecutionPolicy Bypass -File .\install-host.ps1 -EnableRdp
```

Add `-AllowAnyRemoteApp` for RemoteApp connections. It starts the helper at boot, opens its port
on **Private** networks only, and prints the **pairing key**, IP and MAC address. Paste the key in
the connection's **Host helper** tab, click **Save key**, then **Test connection**.

Run it again any time to update (the key is kept). `-NewKey` makes a new key, `-ShowKey` prints
it again, `uninstall-host.ps1` removes it.

## Command line

```
rdp-launcher --connect "Desktop"           connect (name or ID)      (RdpLauncher.exe on Windows)
rdp-launcher --leave-unlocked "Desktop"    disconnect & leave unlocked
rdp-launcher --leave-unlocked              … the newest session
rdp-launcher --tray                        start in the tray
```

If the app is already running, the command goes to it. On KDE, bind `rdp-launcher --leave-unlocked`
to a key in **System Settings → Keyboard → Shortcuts → Add New → Command** (Wayland doesn't let
apps grab global keys themselves). On Windows, **Ctrl+Alt+Shift+U** is built in.

## Notes

- **Linux multi-screen:** FreeRDP has known multi-monitor bugs on KDE Wayland (ignored screen
  choice, one screen mirrored). If that happens, switch the connection's **Linux → FreeRDP
  program** between `sdl-freerdp3` and `xfreerdp3`. **Show the FreeRDP command** and **Open the
  last session log** help with troubleshooting.
- **Certificates (Linux):** the remote computer's certificate is trusted the first time and
  checked after that.
- **Windows screen numbers:** RDP Launcher guesses `mstsc`'s screen numbers from Windows' order.
  Compare with **Show Remote Desktop's numbers** and type the right one in “RDP #” if they differ.
- **Leave unlocked** means anyone at that computer can use it. Only use it where you trust
  everyone nearby.

## Build

.NET 8 SDK.

```
dotnet run --project tests/RdpLauncher.SelfTest
dotnet publish src/RdpLauncher.App -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true   # or -r win-x64
dotnet publish src/RdpLauncher.Host -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

GitHub Actions builds and smoke-tests every push on Windows and Linux. To release, change the
number in `VERSION` and push to `main`: GitHub publishes release `vX.Y.Z` with all downloads, and
the apps offer the update.

## Layout

```
src/RdpLauncher.Core   shared: connections, .rdp + FreeRDP options, helper protocol, screens, Wake-on-LAN, updates
src/RdpLauncher.App    the app (Avalonia); Platform/Windows and Platform/Linux hold the system-specific parts
src/RdpLauncher.Host   host helper for the Windows computer you connect to
tests/                 self-tests
scripts/               install-host.ps1, uninstall-host.ps1, install-linux.sh
docs/                  helper-protocol.md, profile-format.md
```
