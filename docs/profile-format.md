# Profile format (v1)

Profiles are JSON with camelCase names and enum values as camelCase strings. The app stores them in
`%APPDATA%\RdpLauncher\profiles.json` (Windows) or `~/.config/rdp-launcher/profiles.json` (Linux) as `{ "formatVersion": 1, "profiles": [ … ] }`.
**Export** writes a single profile without secrets; **Import** accepts either form and gives
each profile a new `id`. Passwords and pairing keys are never exported.

```json
{
  "formatVersion": 1,
  "id": "3f1c…",
  "name": "Laptop",
  "host": "laptop.lan",
  "port": 3389,
  "username": "adam",
  "adminSession": false,
  "display": {
    "useAllMonitors": false,
    "monitors": [ { "deviceName": "\\\\.\\DISPLAY1", "label": "3440×1440", "rdpIdOverride": null },
                  { "deviceName": "\\\\.\\DISPLAY2", "label": "1080×1920" } ],
    "mainMonitor": "\\\\.\\DISPLAY1",
    "swapLocalPrimary": false,
    "mode": "fullScreen",               // fullScreen | windowed
    "windowWidth": 1600, "windowHeight": 900,
    "dynamicResolution": true, "smartSizing": false,
    "scalePercent": null,               // null = match this device, or 100–500
    "colorDepth": 32,
    "showConnectionBar": true, "pinConnectionBar": false
  },
  "audio": { "playback": "thisDevice", "microphone": false },   // thisDevice | remoteComputer | doNotPlay
  "devices": { "clipboard": true, "printers": false, "smartCards": false, "comPorts": false,
               "drives": "none", "driveLetters": [], "drivePaths": [], "cameras": false, "usbDevices": false, "location": false },
  "keyboard": "fullScreenOnly",         // thisDevice | remoteComputer | fullScreenOnly
  "performance": { "quality": "autoDetect", "wallpaper": true, "fontSmoothing": true, "desktopComposition": true,
                   "windowContentsWhileDragging": true, "menuAnimations": true, "visualStyles": true,
                   "bitmapCaching": true, "compression": true },
  "program": { "mode": "fullDesktop", "path": "", "arguments": "", "workingDirectory": "" },  // fullDesktop | remoteApp | startProgram
  "network": { "wakeOnLan": false, "macAddress": "", "broadcastAddress": "255.255.255.255", "wakePort": 9,
               "waitForHostSeconds": 90, "autoReconnect": true, "reconnectRetries": 20, "askToReconnect": true,
               "gatewayHost": "", "gatewayUsage": "doNotUse" },   // doNotUse | always | ifDirectFails
  "helper": { "enabled": true, "address": "", "port": 47800 },
  "linux": { "client": "auto", "certificate": "trustFirstUse", "extraArguments": "" }  // auto | sdl | x11
}
```

Monitor `deviceName`s are per device (`\\.\DISPLAY1` on Windows, KDE output names like `DP-2` on Linux), so after importing on another device, pick the screens again. `driveLetters` is used on Windows, `drivePaths` on Linux, `linux` only on Linux; each client leaves the others' fields alone.
