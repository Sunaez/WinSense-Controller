# Architecture

How WinSenseController is put together, and the rules a change has to keep. For what it does, see the [README](../README.md).

## Rules that must not break

1. **It works before sign-in.** Everything about the controller happens in a Windows service that starts with the PC. Closing the window, never opening it or signing out makes no difference.
2. **It survives** lock, sign-out, user switching, sleep, Fast Startup, and controllers coming and going.
3. **No anti-cheat evasion.** Never hide, rename or disguise the service, the driver or the virtual controller. The job is to make turning it off easy and complete.
4. **No network use** by the service or the app: no telemetry, and no looking for updates.
5. **No PlayStation or Xbox logos** or other brand artwork. The drawings and icons are our own.
6. **Button presses are never logged,** and live input is never sent while the PC is locked. Somebody may be entering their PIN with the controller.
7. **Don't claim something works unless it was tested.** Say what was only tested with automated tests.

## The parts

```
controller ──HID──> WinSense.Service ──ViGEmBus──> virtual Xbox 360 controller ──> games
                     (LocalSystem)
                          │ named pipe
                     WinSense.App  (window and tray icon, normal user)
```

| Folder | What it is |
|---|---|
| `src/WinSense.Core` | Reading reports, mapping, turbo, lights, settings, pipe messages and logging. No Windows calls, so its tests run anywhere |
| `src/WinSense.Service` | The service. Owns the controllers, the virtual controllers, the settings file and the log |
| `src/WinSense.App` | The WPF window and the tray icon. Never runs as administrator |
| `installer` | The Inno Setup script, and `build.sh`, which builds the setup file |
| `tests` | One project for each part. The service is tested with a pipe standing in for the controller, and the window with a made-up service |
| `prototype` | The batch file this began as. Its byte offsets are the reference, and the tests compare with a copy of its code. Keep it unchanged |

## From the controller to the game

1. `ControllerManager` finds controllers. Windows reports new ones, and a scan every 30 seconds is a safety net. It scans every second just after starting, after sleep and after a failure.
2. `HidPadSource` opens one: exclusively if possible, so that games don't see two, then shared, then read-only.
3. `PadPump` runs on its own thread for each controller. It reads a report, and `ReportParser` turns it into a `PadState`.
4. `Turbo` changes that state while it is in use, and `InputProfile` turns it into an `XboxState`.
5. `ViGEmBus` passes that on, only when something changed. Rumble comes back the same way and leaves through `OutputReport`.

The input path must not allocate or wait for anything else: not for the app, the log or the settings file. New settings arrive as a new `InputProfile` that replaces the old one as a whole. A test checks that mapping allocates nothing.

`InputProfile` never changes after it is made, because several controllers can share one. What has to be remembered from one report to the next belongs to the pump and is passed in, such as which triggers count as pressed.

ViGEmBus is no longer developed, so it is behind `IVirtualController` and can be replaced.

## Settings

- `C:\ProgramData\WinSenseController\settings.json`. Only the service writes it, to a temporary file that then replaces the old one. Only administrators and the system can change that folder.
- `Settings` has what concerns the PC, plus the settings that a new controller starts with. `Settings.Controllers` has those of each known controller, under a key made from its address, the same by cable and Bluetooth.
- `SettingsValidator` puts anything out of range back to its default. A bad or missing file never stops the controller. Something new needs a default that behaves like before, because older files don't have it.
- Exporting and importing happens in the app (`SettingsFile`). The service must not be given a path, because it runs as the system.
- At the lock screen the standard layout is used, so a change can't lock anyone out.

## The pipe

Small JSON messages with a length in front, at most 64 KB (`Protocol`, `Messages`). Only people signed in at this PC can open it, and only the service can create it.

- The service treats every message as untrusted: an unknown type, a value out of range or another version is refused, and fields it doesn't know are ignored. **Never accept a path, a command or a program name to run.**
- Raise `Protocol.Version` when messages or settings change. The setup file always replaces both sides together.
- A slow or stuck app is disconnected. It can't hold up a controller.
- Two things need an administrator: starting the service and repairing the driver. The app starts `WinSense.Service.exe` with one of two fixed arguments and a UAC prompt for them.

## The window

- `AppModel` asks the service for its status every second while the window can be seen, holds the settings, and saves a moment after the last change. The pages listen to it.
- `Form` makes rows that show and change one setting. `PadPanel` has the tabs for a controller, and `PadMap` is the drawing that can be clicked.
- Colours come from `Theme.xaml` by name, through `Ui` in code. `Look` replaces them while a contrast theme is on, so never use a colour directly, and add new ones there too.
- Nothing is shown by colour alone. Everything has a name for screen readers and can be reached with the keyboard, and messages use `Ui.Announced`. It has to fit in 800 x 440, which is less than a 1080p screen has room for at 200%. The tests check these.
- What a user calls a controller must not end up in the log or the exported report.

## Making a release

1. Set the version in `Directory.Build.props` and describe it in `CHANGELOG.md` under the same number.
2. Go through the list below on a real PC, and update "What has been tested" in the README.
3. Push a tag, such as `v0.8.0`. GitHub Actions runs all tests on Windows, builds the setup file, and publishes it with its checksum.

Tag the commit on `main` after merging: `git tag v0.8.0`, then `git push origin v0.8.0`. A published version is never changed, so a mistake gets a new number.

### What only a real PC and controller can show

- [ ] After a restart, without signing in: the PS button connects the controller, and it works at the lock screen
- [ ] The same after shutting down with Fast Startup on
- [ ] Still works after Win+L, signing out, switching user, and sleep
- [ ] Still works with the window closed and the tray icon quit
- [ ] By cable and by Bluetooth, and when changing between them
- [ ] Ten disconnects and reconnects in a row, and with Steam already running
- [ ] Rumble works and stops when it should
- [ ] Turned off: games see the real controller and no virtual one
- [ ] A changed button is back to normal at the lock screen
- [ ] New install, update, repair and uninstall
- [ ] Close to 0% processor use when idle, and no growing memory after an hour
- [ ] Each kind of controller that is supported, including the back and Fn buttons of an Edge
