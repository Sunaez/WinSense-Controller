# WinSense-Controller

Makes a DualSense act as an Xbox 360 controller on Windows 11, from startup and at the lock screen. The work is done by a Windows service that starts with the PC. The full window and tray icon are still to come.

## Install, update or repair

Download [`WinSenseController-Setup.exe`](download/WinSenseController-Setup.exe) (version 0.2.0) and run it. The page before **Install** lists everything it will change.

- A newer setup file replaces the installed version and keeps your settings. The same version repairs it. An older one changes nothing.
- The old version is only removed once the new service is running. If it doesn't start, the old one is put back.
- It never uses the network, so it doesn't look for updates by itself.

The setup file isn't signed, so SmartScreen may show "Windows protected your PC". **More info > Run anyway** continues. If Smart App Control blocks it, there is no per-app exception: leave Smart App Control on and don't install.

**WinSenseController** in the Start menu shows the status and turns it on or off. Uninstall it in Settings > Apps > Installed apps.

## The window

Built, but not in the setup file yet. The controllers and log lines in these pictures are made up.

![Controller page](docs/screenshots/controller.png)

More: [Status](docs/screenshots/status.png), [Settings](docs/screenshots/settings.png), [Logs](docs/screenshots/logs.png)

## What has been tested

So far only automated tests and simulated Windows. It hasn't been confirmed with a real controller yet.

## Going back to the prototype

Uninstall WinSenseController, then run `prototype/DualSense-Xbox-Setup.bat` and choose 1.

## What's where

| Folder | What it is |
|---|---|
| `download` | The ready-made setup file |
| `src` | The service, the window and the code they share |
| `installer` | The setup script and licences of what it includes |
| `tests` | Automated tests |
| `prototype` | The original `DualSense-Xbox-Setup.bat` |
| `docs` | The build instructions and screenshots |

## Building

`installer/build.sh` builds the setup file on Linux, with the .NET 10 SDK, Wine and Inno Setup 6.
