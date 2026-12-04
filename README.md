# Battery level of peripheral devices

Shows the battery level of your wireless peripherals right on the Windows 11 taskbar, next to the tray:

```
🖱 74%   🎮 86%   🎧 60%
```

Right-click for the device list with model names, and to choose which devices are shown.

No installer, no runtime to download, no third-party libraries: it is a few C# files compiled with the
C# compiler that already ships with Windows (.NET Framework 4.x).

## Supported devices

| Device | How the level is read |
|---|---|
| **Logitech wireless mice** (Lightspeed / Unifying / Bolt receiver) | Asked directly via Logitech's HID++ 2.0 protocol (features `0x1004`, `0x1000`, `0x1001`); the model name comes from feature `0x0005` |
| **Any Bluetooth device whose battery Windows knows** — gamepads (e.g. Xbox Wireless Controller), mice, keyboards, headsets, speakers, … | Read-only: the battery value Windows itself stores as a device property (`DEVPKEY_Bluetooth_Battery`) |

The icon is picked from the Windows device category: gamepad, mouse, keyboard, headphones, speaker, pen,
phone, watch, or a generic Bluetooth icon.

If a device does not report its battery to Windows (some headphones only report it to their own phone app),
it cannot be shown.

## Features

- Label drawn on the taskbar just left of the tray, in the system text colour (white on a dark taskbar,
  black on a light one), DPI-aware. It is part of the taskbar, so it stays visible while tray flyouts
  (sound, network, notifications) are open and slides away with an auto-hidden taskbar.
- Hidden automatically while a fullscreen app or game is running.
- Bluetooth devices appear / disappear instantly on connect / disconnect.
- Logitech mouse is polled every 5 minutes; if it is asleep, the last value is shown dimmed.
- Right-click menu: a checkable list of devices (unchecked = not shown; the Logitech mouse is then not polled
  at all), *Refresh*, *Exit*. The choice is saved to `settings.txt` next to the exe.
- Double-click the label to refresh now.
- Menu language follows the Windows display language: Russian or English.

## Build

Windows 10/11 with .NET Framework 4.x (present on every current Windows install).

```powershell
.\build.ps1
```

This produces:

- `PeripheralBatteryCharge.exe` — the taskbar app
- `PeripheralBatteryChargeProbe.exe` — console diagnostics: `PeripheralBatteryChargeProbe.exe --probe`

`app.ico` is the application icon; `make-icon.ps1` regenerates it.

## Start with Windows

Put a shortcut to `PeripheralBatteryCharge.exe` into the Startup folder (`Win+R` → `shell:startup`), or:

```powershell
$s = (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('Startup'))\PeripheralBatteryCharge.lnk")
$s.TargetPath = "$PWD\PeripheralBatteryCharge.exe"; $s.WorkingDirectory = "$PWD"; $s.Save()
```

## What it does (and doesn't) touch

- Runs as a normal user process: no drivers, no admin rights, no services.
- Does not inject into games or Explorer and does not read or simulate input. The label is a window of
  this program placed as a child of the taskbar window; no code runs inside Explorer.
- Talks only to the Logitech receiver's vendor HID interface (the same requests Logitech G HUB sends).
  Bluetooth devices are not contacted at all — only Windows' device properties are read.
- Writes nothing except `settings.txt` next to the exe.

## Files

| File | Purpose |
|---|---|
| `PeripheralBatteryCharge.cs` | HID access, Logitech HID++ protocol, entry point |
| `Bluetooth.cs` | Bluetooth battery / connection / category from Windows device properties |
| `Overlay.cs` | Taskbar label, menu, polling, device-change notifications |
| `Settings.cs` | Hidden-devices list (`settings.txt`) |
| `Strings.cs` | UI strings (Russian / English) |
| `build.ps1`, `make-icon.ps1`, `app.ico` | Build script, icon generator, icon |
| `release.ps1` | Packs a release zip + SHA-256 into `release\v<version>`; refuses an already packed version |
| `app.manifest` | Windows 10/11 compatibility (needed for the taskbar label) and per-monitor DPI awareness |

## Note

Written with the help of an AI assistant (Claude); tested on my own hardware.

## Status

A small personal project, provided as is. It works on my machine; issues and pull requests may go unanswered.

## License

[MIT](LICENSE)
