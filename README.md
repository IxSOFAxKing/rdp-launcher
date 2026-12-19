# RDP Launcher

A friendlier front end for Windows Remote Desktop. It writes the `.rdp` settings for you and
launches Windows' own Remote Desktop client (`mstsc`), so you keep its multi-monitor support.
An Android client is planned.

## Features

- **Screen picker:** click which of your screens to use, and star the one that should be the
  remote computer's **main display**. Backup option: temporarily make that screen this PC's
  main display while connected.
- **Audio routing:** play the remote sound on this PC, on the remote computer, or not at all,
  plus microphone pass-through.
- **Disconnect & leave unlocked:** ends the connection and leaves the remote computer signed in
  on its own screen instead of the sign-in screen (needs the host helper, below).
- **Wake-on-LAN** before connecting, **auto-reconnect**, and a click-to-reconnect notification.
- **Saved profiles**, a **tray icon** with quick connect, **desktop shortcuts**, and a command line.
- Everything else Remote Desktop offers: clipboard, drives, printers, webcams, USB, smart cards,
  COM ports, location; where Windows key combos go; window/full screen, resizing, scaling,
  colors, connection bar; speed presets; RemoteApp (one program as a normal window) or start a
  program; RD Gateway; admin session.
- Passwords live in **Windows Credential Manager**, never in the app's files.
- **Updates** from GitHub Releases, in the app.

## Install

### On the PC you connect FROM

1. Download **RdpLauncher.exe** from the [latest release](https://github.com/IxSOFAxKing/rdp-launcher/releases/latest).
2. Put it in a folder you own, e.g. `%LOCALAPPDATA%\Programs\RdpLauncher\` (in-app updates
   can't write to Program Files), and run it. Windows SmartScreen may warn because the exe
   isn't signed: choose **More info → Run anyway**.

### On the computer you connect TO (for "leave unlocked")

That computer needs Windows **Pro** or higher, with Remote Desktop turned on.

1. Download **install-host.ps1** from the latest release.
2. Open **PowerShell as administrator** in that folder and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install-host.ps1 -EnableRdp
   ```

   Add `-AllowAnyRemoteApp` if you want RemoteApp profiles. The script downloads the helper,
   starts it at boot, opens its port on **Private** networks only, and prints the **pairing
   key**, IP address and MAC address.
3. In RDP Launcher, open the profile's **Host helper** tab, paste the key, click **Save key**,
   then **Test connection**.

Run `install-host.ps1` again any time to update the helper (the key is kept). Add `-NewKey` to
make a new key, `-ShowKey` to print it again. `uninstall-host.ps1` removes it.

## Command line

```
RdpLauncher.exe --connect "Laptop"          connect a profile (name or ID)
RdpLauncher.exe --leave-unlocked "Laptop"   disconnect & leave unlocked
RdpLauncher.exe --tray                      start in the tray
```

If the app is already running, the command is passed to it. Handy for stream-deck buttons.

## Notes

- **Main display:** Remote Desktop makes the first screen in its list the remote main display.
  Some Remote Desktop versions ignore this; if that happens, turn on the backup option in the
  Displays tab.
- **Screen numbers:** RDP Launcher guesses Remote Desktop's screen numbers from Windows' order.
  Compare with **Show Remote Desktop's numbers (mstsc /l)** and type the right number in
  “RDP #” if they differ.
- **Leave unlocked** means anyone at that computer can use it. Only use it where you trust
  everyone nearby.
- The shortcut **Ctrl+Alt+Shift+U** leaves the newest session unlocked. When the remote window
  has the keyboard, Remote Desktop may grab the keys first; use the tray menu then.

## Build

Needs the .NET 8 SDK on Windows.

```
dotnet run --project tests/RdpLauncher.SelfTest
dotnet publish src/RdpLauncher.Windows -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
dotnet publish src/RdpLauncher.Host -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

GitHub Actions builds every push. Pushing a tag such as `v0.1.0` publishes a release.

## Layout

```
src/RdpLauncher.Core      shared: profiles, .rdp writer, helper protocol, Wake-on-LAN, updates
src/RdpLauncher.Windows   Windows client (WPF)
src/RdpLauncher.Host      host helper
tests/RdpLauncher.SelfTest
scripts/                  install-host.ps1, uninstall-host.ps1
docs/                     helper-protocol.md, profile-format.md
```
