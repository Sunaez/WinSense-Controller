# WinSense-Controller

Makes a DualSense, DualSense Edge or DualShock 4 act as an Xbox 360 controller on Windows 11, from startup and at the lock screen. The work is done by a Windows service that starts with the PC. A window and tray icon show the status and settings, but the controller works without them.

## Install, update or repair

Download [`WinSenseController-Setup.exe`](download/WinSenseController-Setup.exe) (version 0.4.0) and run it. The page before **Install** lists everything it will change.

- A newer setup file replaces the installed version and keeps your settings. The same version repairs it. An older one changes nothing.
- The old version is only removed once the new service is running. If it doesn't start, the old one is put back.
- It never uses the network, so it doesn't look for updates by itself.

The setup file isn't signed, so SmartScreen may show "Windows protected your PC". **More info > Run anyway** continues. If Smart App Control blocks it, there is no per-app exception: leave Smart App Control on and don't install.

Uninstall it in Settings > Apps > Installed apps.

## Using it

Open **WinSenseController** from the Start menu or the tray icon. Right-click the tray icon to turn it off, or off until the PC restarts. Quitting the tray icon doesn't stop the controller.

![Controller page](docs/screenshots/controller.png)

- **When the PC turns on:** it works immediately, even at the lock screen. You can make it wait until someone signs in instead.
- **Buttons:** change what each one does. The lock screen keeps the standard layout, so a change can't lock you out.
- **Sticks and triggers:** dead zones, inverted or swapped sticks, and hair triggers.
- **Controller:** rumble strength, light bar, and turning off a Bluetooth controller that isn't used.
- **Notifications:** controller connected, low battery, problems, and a warning when a game you list starts.

More pictures: [Status](docs/screenshots/status.png), [Adding a controller](docs/screenshots/add-controller.png), [Settings](docs/screenshots/settings.png), [Logs](docs/screenshots/logs.png), [Tray icon](docs/screenshots/tray.png). The controllers and log lines in them are made up.

### Several controllers

Up to four work at once, in any mix. **Add a controller** on the Status page explains how to connect another one. From the second one on, each shows its number on its lights: small white lights on a DualSense, or blue, red, green and pink on a DualShock 4. A controller connected by cable and Bluetooth at the same time counts once.

Sony's USB wireless adapter for the DualShock 4 isn't supported. Use a cable or Bluetooth.

### Battery level in BatteryHub and similar apps

This program keeps the real controller to itself, so games don't see two. That also stops battery apps from asking the controller. There are two ways round it, under **Settings > Battery in other apps**. Neither has been confirmed with BatteryHub yet:

1. **Tell Windows the battery level of Bluetooth controllers** (on). It is stored where Windows keeps the battery level of other Bluetooth devices, and battery apps can read it there. Changes can take half a minute to appear.
2. **Share controllers with other apps** (off). Battery apps can then ask the controller themselves, also over a cable. Games may see two controllers. If you use HidHide to hide the real one, also add the battery app to HidHide's list of allowed applications.

## What has been tested

- **Version 0.3.0** works on a real Windows 11 laptop with a DualSense, including after a restart and at the lock screen.
- **New in 0.4.0, and so far only tested with automated tests and simulated Windows:** the DualShock 4, several controllers, and the battery level in other apps.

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
