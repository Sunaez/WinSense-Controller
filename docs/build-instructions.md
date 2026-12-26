# WinSenseController: build instructions

Build a Windows 11 app that makes a DualSense act as an Xbox 360 controller from boot, including at the lock screen, with a proper installer, a small dark interface, logs, settings and a tray icon.

A working prototype, `DualSense-Xbox-Setup.bat`, is in this folder. It is a batch/PowerShell file with the full C# service embedded in it. The user has confirmed it works on their laptop (Lenovo ThinkPad P14s Gen 2, Windows).

**Read the whole prototype before writing any code.** Its controller and driver code is the reference: port its behaviour, and don't redesign the protocol. If this document and the prototype disagree on a byte offset or constant, trust the prototype.

## Rules that must not break

1. **It works before sign-in.** All controller handling lives in a Windows service that starts automatically at boot. The interface is optional: closing it, never opening it, or signing out must not affect the controller.
2. **It survives everything the laptop does:** lock, sign-out, user switching, sleep, hibernate, Fast Startup, and the controller disconnecting and reconnecting.
3. **No anti-cheat evasion.** EA's anti-cheat blocks virtual controllers. Never hide, rename or disguise the service, driver or virtual device to get past any anti-cheat. The app's job is to make switching off easy and complete.
4. **No network use** by the service or app: no telemetry and no update checks.
5. **No PlayStation or Xbox logos** or other brand artwork. Plain text such as "Xbox controller" is fine.
6. **Don't claim something works unless it was tested.** Say which checks you ran and which need the user.

## Architecture

| Project | What it is |
|---|---|
| `WinSense.Core` | Class library: report parsing, mapping, dead zones, settings model, pipe messages. No Windows calls, so it can be unit tested. |
| `WinSense.Service` | Windows service, runs as LocalSystem. Owns the DualSense, the virtual controller, settings and logs. |
| `WinSense.App` | WPF window and tray icon. Runs as the normal user, never elevated. |
| `WinSense.Tests` | Unit tests for Core. |
| `installer` | Inno Setup script. |

- Use C# on the current .NET LTS release, x64, published self-contained so the user doesn't have to install a runtime.
- Keep third-party packages to a minimum. The prototype talks to ViGEmBus and HID directly, so no controller library is needed.
- Service name: `WinSenseController`. Install folder: `C:\Program Files\WinSenseController`.
- Settings and logs: `C:\ProgramData\WinSenseController`. Only administrators and SYSTEM can write there; normal users can read.

### Service and app communication

- Use a named pipe with small, versioned JSON messages: get status, get/set settings, turn on/off, reconnect controller, test rumble, subscribe to live input.
- The service runs as SYSTEM, so treat every message as untrusted. Allow only locally signed-in users, refuse remote clients, cap the message size and validate every value. Never accept a file path, command or program name to run.
- The service is the only writer of the settings file. Write to a temporary file and then replace the original. If the file is missing or corrupt, use defaults and log it. Bad settings must never stop the controller working.
- A slow or crashed app must never block controller input. Send live input at no more than 30 updates a second, and only while the Controller page is visible.

## Controller behaviour to carry over

- DualSense (`054C:0CE6`) and DualSense Edge (`054C:0DF2`), by USB and Bluetooth, up to 4 at once.
- Register for device arrival with `CM_Register_Notification`, with a 1-second retry as backup.
- Open the controller in this order: exclusive, shared, then read-only. Exclusive access stops games seeing two controllers. Log the error code from each failed attempt.
- Reading feature report `0x05` switches Bluetooth to full reports. Keep support for the basic Bluetooth report too.
- Bluetooth output reports need the CRC the prototype calculates.
- Reconnect everything on resume from sleep.
- Input should reach the virtual controller immediately. Avoid allocations in the input loop, and only send when something has changed.

**Known issue:** the first prototype failed with "Access is denied" when opening the DualSense. The next version added the service to HidHide's allowed list and added the open fallbacks, and then it worked. Which of the two fixed it was never confirmed, so keep both.

**ViGEmBus** (v1.22.0) provides the virtual controller. It is retired, so put it behind an interface such as `IVirtualController` to allow a replacement later. Don't write a kernel driver.

## Interface

Dark and minimal. One window, about 760 x 520, resizable, with a slim left sidebar and four pages. No gradients, glow or decorative cards.

| Use | Colour |
|---|---|
| Background | `#111214` |
| Raised surface | `#1A1C1F` |
| Border | `#2A2D31` |
| Text | `#ECEDEE` |
| Secondary text | `#9BA1A6` |
| Accent | `#6EA8FE` |
| Working / attention / error | `#4CC38A` / `#F5B546` / `#F2656A` |

Use Segoe UI Variable, falling back to Segoe UI. Never show a status by colour alone. Everything must work by keyboard with a visible focus outline, and scale properly from 100% to 200%.

### 1. Status (opening page)

One plain sentence at the top answers "is it working?", with one button that fixes it when possible:

| State | Message | Button |
|---|---|---|
| Working | Working. Your DualSense is acting as an Xbox controller. | Turn off |
| Waiting | Ready. Press the PS button to connect. | Turn off |
| Off | Off. Your DualSense is behaving normally. | Turn on |
| Blocked | Another program is blocking the controller. Name it if known. | Try again |
| Driver missing | The virtual controller driver isn't installed. | Repair |
| Service stopped | The background service isn't running. | Start service |

Below it, show for each controller: USB or Bluetooth, battery, whether rumble is available, and how long it has been connected. Also show whether the service is set to start with Windows.

Service repair and start need administrator rights: launch a small elevated helper only for that action, with a UAC prompt.

### 2. Controller

- A simple original outline of a gamepad that lights up as buttons, sticks and triggers move.
- Button remapping, with a reset button.
- A test rumble button.

### 3. Settings

| Setting | Default |
|---|---|
| Left and right stick dead zones | 0% |
| Left and right trigger dead zones | 0% |
| Rumble strength | 100% |
| Touchpad click | View button |
| Mic button | Does nothing |
| Light bar colour and brightness | Leave unchanged |
| Turn off a Bluetooth controller when idle | Never |
| Always use the standard button layout at the lock screen | On |
| Open the tray icon when I sign in | On |
| Notifications: connected, low battery, problem | Problem only |
| Games to warn about | Empty list |

- Defaults must behave exactly like the prototype.
- The lock screen setting stops a bad remap locking the user out. Apply it before sign-in and whenever the session is locked.
- For light bar and battery, take the report layout from the Linux `hid-playstation.c` driver. It is GPL: use the facts, don't copy the code.
- If Bluetooth idle power-off can't be done reliably, leave it out and tell the user.
- For listed games, the tray app notices the game starting and warns the user if the service is on. Tell them to close the game, turn WinSenseController off, then relaunch, because the warning may come too late for an anti-cheat check.

### 4. Logs

- Newest first, in plain English, with time and level. Filter by level.
- Buttons: Copy, Open folder, Export report.
- The report is a text file with app, Windows and driver versions, service state, recent logs, whether HidHide is installed, and any known controller programs running (DS4Windows, DSX, reWASD, Steam). Leave out usernames and controller serial numbers or Bluetooth addresses.
- Keep log files small: 5 files of 1 MB. Collapse repeated messages into one line with a count. Never log button presses, because the user may enter their PIN with the controller.

## Turning it off

"Off" must unplug the virtual controller and close the DualSense so games see a normal DualSense. The service itself can stay running. It shouldn't need administrator rights.

Offer "Turn off" and "Turn off until restart" in the tray menu. Plain "Turn off" stays off after a reboot, and the Status page must make that obvious.

## Tray icon

- States: working, waiting, off, problem. They must differ by shape as well as colour and be readable at 16 px on light and dark taskbars.
- Hover text gives the status and battery.
- Left click opens the window. Right click: status line, Turn off/on, Turn off until restart, Open, View logs, Quit.
- Closing the window keeps the tray icon. "Quit" closes only the app; the menu should say the controller keeps working.
- Allow one copy of the app per user, and restore the icon if Explorer restarts.

## App icon

Design an original, simple icon: a minimal gamepad outline in a rounded dark square with one accent detail. Keep the SVG source and export an `.ico` with 16, 20, 24, 32, 48, 64 and 256 px sizes. Simplify the small sizes by hand. Render them and look at them before accepting them.

## Installer

One file, `WinSenseController-Setup.exe`, built with Inno Setup. The user should only need to approve UAC and click Install.

1. Check for 64-bit Windows 11, and ask the user to close DS4Windows, DSX or reWASD if they're running.
2. Install ViGEmBus only if it's missing. Bundle the official v1.22.0 installer with its licence, and check it before running:
   - Source: `https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe`
   - SHA-256: `89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A`
   - Work out its silent options from the installer itself and test them. If it needs a restart, say so and offer it; never restart automatically.
3. Replace the prototype. Its service is `DualSenseXbox` in `C:\Program Files\DualSenseXbox`. Stop and disable it, install and start the new service, and delete the old one only once the new one is running. If the new one fails, turn the old one back on.
4. If HidHide is installed, add the new service's full path to its allowed list, check it was added, and remove the prototype's entry. HidHide's allowed list depends on the exact path. Confirm the options with `HidHideCLI.exe --help`. Don't change any other HidHide setting.
5. Register the service: automatic start (not delayed), and restart on failure after 2, 5 and 30 seconds.
6. Add a Start menu shortcut, start the tray app as the normal user, and finish on the Status page.

Installing over an older version keeps the settings. Uninstalling removes the service, app, shortcuts, sign-in entry and HidHide entry. It asks whether to keep settings, and leaves ViGEmBus in place with a note, because other programs may use it.

The installer will be unsigned, so document the SmartScreen warning in the README. Never tell the user to switch off Smart App Control or other Windows security; if it blocks the app, explain the situation and stop.

## Order of work

Commit after each stage. Show the user the result at the stages marked with a star.

1. Read the prototype. Reply with a short plan and anything that's unclear.
2. Core library and tests.
3. Service with the prototype's behaviour. Test it against the real controller.*
4. Pipe, settings and logs.
5. Window, using fake data first. Send screenshots of all four pages and every Status state.*
6. Tray icon and app icon.*
7. Installer, upgrade from the prototype, and uninstall.*
8. Full acceptance test, then a short README and third-party licence notices.

Ask before installing or removing drivers, changing HidHide, stopping the prototype service, or restarting the laptop. The user relies on this controller, so keep the prototype file and make sure there's always a way back to it.

## Acceptance tests

**Unit tests:** USB, full Bluetooth and basic Bluetooth reports; every button and D-pad direction; stick ends and centre; inverted Y axes; dead zones; remapping; the Bluetooth CRC; corrupt settings; malformed pipe messages.

**On the laptop, with the user.** Remind them to keep a keyboard handy.

- [ ] Restart, don't sign in, press the PS button: the controller works at the lock screen
- [ ] The same after a full shutdown with Fast Startup on
- [ ] Lock with Win+L, then sign out, then switch user: still works each time
- [ ] Sleep and wake: reconnects without help
- [ ] App closed and tray icon quit: still works
- [ ] Bluetooth and USB, and swapping between them
- [ ] Ten disconnects and reconnects in a row
- [ ] Steam already running when the controller connects
- [ ] Rumble works and stops when it should
- [ ] Turned off: the virtual controller is gone and games see a DualSense
- [ ] Clean install, upgrade from the prototype, upgrade over itself, uninstall
- [ ] A remapped A button still acts as normal A at the lock screen
- [ ] Idle CPU use is close to 0%, and there's no memory growth over an hour of use

The work is finished when every box is ticked, or when anything left over is listed plainly with the reason.

## Not part of this version

Adaptive triggers, gyro aiming, macros, turbo, per-game profiles, automatic updates and other controllers.
