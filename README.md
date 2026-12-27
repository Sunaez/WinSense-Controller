# WinSense-Controller

Makes a DualSense, DualSense Edge or DualShock 4 act as an Xbox 360 controller on Windows 11, from startup and at the lock screen. The work is done by a Windows service that starts with the PC. A window and tray icon show the status and settings, but the controller works without them.

## Install, update or repair

Download `WinSenseController-Setup.exe` from the [latest release](https://github.com/Sunaez/WinSense-Controller/releases/latest) and run it. The page before **Install** lists everything it will change. What is new in each version is in the [changelog](CHANGELOG.md).

- A newer setup file replaces the installed version and keeps your settings. The same version repairs it. An older one changes nothing.
- The old version is only removed once the new service is running. If it doesn't start, the old one is put back.
- It never uses the network, so it doesn't look for updates by itself.

The setup file isn't signed, so SmartScreen may show "Windows protected your PC". **More info > Run anyway** continues. If Smart App Control blocks it, there is no per-app exception: leave Smart App Control on and don't install.

To check that the download is complete and unchanged, compare the result of this in PowerShell with `SHA256.txt` from the same release:

```
(Get-FileHash WinSenseController-Setup.exe).Hash
```

Uninstall it in Settings > Apps > Installed apps.

## Using it

Open **WinSenseController** from the Start menu or the tray icon. Right-click the tray icon to turn it off, or off until the PC restarts. Quitting the tray icon doesn't stop the controller.

![Controllers page with four controllers](docs/screenshots/controllers.png)

- **Controllers:** every connected controller is at the top and moves as you use it, whether it's selected or not. Select one to see it large and change its settings.
- **Colours:** each controller appears in the colour you chose for its light bar, and the rest of the window has the colour of controller 1. Dark colours are lightened so you can still see them.
- **Names:** click **Rename** to give a controller a name, so two of the same kind are easy to tell apart. The name is never in a log or report.
- **Buttons and triggers:** point at one on the drawing to see what it does, and click it to change it. On a DualSense, the left and right side of the touchpad can do different things. The lock screen keeps the standard layout, so a change can't lock you out.
- **Everything else about a controller** is next to the drawing. **Sticks** has dead zones, a raw or circular range, and inverted or swapped sticks. **Triggers** has dead zones, hair triggers and turbo. **Lights and rumble** also has turning it off when it isn't used.
- **Settings:** what concerns the PC. When it starts working, the battery level in other apps, notifications, a warning when a game you list starts, and a backup of all your settings.
- **The top bar** says whether it works, on every page, and has the button to turn it off or fix it.

More pictures: [One controller](docs/screenshots/controller.png), [DualSense Edge](docs/screenshots/edge.png), [Changing a button](docs/screenshots/button.png), [Adding a controller](docs/screenshots/add-controller.png), [Settings](docs/screenshots/settings.png), [Logs](docs/screenshots/logs.png), [Tray icon](docs/screenshots/tray.png). The controllers and log lines in them are made up.

### Triggers and the DualSense Edge

- Any button can act as the left or right trigger, and pulls it all the way.
- L2 and R2 can act as a button. They are then pressed half way to where they count as fully pressed, which you can set under **Triggers**. They can also be swapped, and stay gradual.
- The two back buttons and the two Fn buttons of a DualSense Edge do nothing until you click them on the drawing and choose something.
- The Edge also has profiles of its own, which this program can't see or change. If a back button already does something in the profile that is in use, the game may get both. Holding Fn with △, ○, ✕ or □ still changes the profile.

### Turbo

Hold the **PS button** and pull **R2** or **L2**. Each pull moves that trigger one step on:

| Step | Presses a second while you hold the trigger | Light bar |
|---|---|---|
| 1 | 8 | Flashes once in colour 1 |
| 2 | 12 | Flashes twice in colour 2 |
| 3 | 20 | Flashes three times in colour 3 |
| 4 | Off | The controller's normal colour, without flashing |

The three colours are worked out from the controller's own colour. Together they are four colours evenly spread around the colour wheel, so they stand out from it. The controller's page [shows them](docs/screenshots/turbo.png). For blue they are pink, yellow and mint.

The flashes appear when you choose a step, and repeat while you use it. They stay at three a second or fewer whatever the speed, because faster flashing can trigger seizures in some people.

- The game doesn't see the PS button or the trigger while you choose. For this to work, a tap of the PS button now counts when you let go of it.
- Turbo never works at the lock screen. It is off again after the PC was locked or the controller disconnected.
- After flashing, the light bar goes back to the colour you chose, or to blue if you didn't choose one.
- It also repeats a trigger that acts as a button.
- Turn it off for a controller under **Triggers** on its page. Some online games don't allow turbo, so check their rules.

### Settings for each controller

Each controller has its own settings and keeps them, by cable and by Bluetooth. **Reset this controller** puts everything back to normal. With no controller connected, the page shows what a new controller starts with. **Export settings** on the Settings page saves all of it in a file, and **Import settings** brings it back, on this PC or another one.

### Several controllers

Up to four work at once, in any mix. **Add a controller** on the Controllers page explains how to connect another one. From the second one on, each shows its number on its lights: small white lights on a DualSense, or blue, red, green and pink on a DualShock 4. A controller connected by cable and Bluetooth at the same time counts once.

Sony's USB wireless adapter for the DualShock 4 isn't supported. Use a cable or Bluetooth.

### Battery level in BatteryHub and similar apps

This program keeps the real controller to itself, so games don't see two. That also stops battery apps from asking the controller. There are two ways round it, under **Settings > Battery in other apps**:

1. **Tell Windows the battery level of the controllers** (on). It is stored where Windows keeps the battery level of Bluetooth devices, and battery apps can read it there. For a controller on a cable it is stored with its USB device too, but an app may not look there. Changes can take half a minute to appear.
2. **Share controllers with other apps** (off). Battery apps can then ask the controller themselves, also over a cable. Games may see two controllers. If you use HidHide to hide the real one, also add the battery app to HidHide's list of allowed applications.

## What has been tested

- **On a real Windows 11 laptop:** version 0.5.0 works with a DualSense, and BatteryHub shows its battery level. The lock screen after a restart was checked with version 0.3.0.
- **Not confirmed on real hardware yet:** the DualShock 4, several controllers at once, and the battery level of a controller on a cable.
- **So far only tested with automated tests and simulated Windows:** everything new since 0.5.0. That includes the back and Fn buttons of a DualSense Edge, which were built from [SDL's](https://github.com/libsdl-org/SDL) description of its reports, without one to try.

If something doesn't work, open an issue. The template explains which report to attach.

## Going back to the prototype

Uninstall WinSenseController, then run `prototype/DualSense-Xbox-Setup.bat` and choose 1.

## What's where

| Folder | What it is |
|---|---|
| `src` | The service, the window and the code they share |
| `installer` | The setup script and licences of what it includes |
| `tests` | Automated tests |
| `prototype` | The original `DualSense-Xbox-Setup.bat` |
| `docs` | [How it is put together](docs/architecture.md), and screenshots |

## Building

`installer/build.sh` builds the setup file in `artifacts`. It needs the .NET 10 SDK and Inno Setup 6, and runs in Git Bash on Windows, or on Linux with Wine.

`dotnet test` runs the tests. Those of the service and the window need Windows. GitHub runs all of them for every push, and [publishes a release](docs/architecture.md#making-a-release) for every version tag.

## Licence

[MIT](LICENSE). The setup file includes parts of others under their own [licences](installer/licences).
