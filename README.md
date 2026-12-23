# PowerHz

*Formerly Refresh Rate Switcher. Installing PowerHz over it replaces it and keeps your settings.*

<p align="center"><img src="docs/screenshots/settings-light-dark.png" width="800" alt="Settings window in light and dark mode, with the built-in display set to 120 Hz plugged in and Dynamic (120 Hz) on battery"></p>

## About
High refresh rate laptop screens look smooth but use more battery, and Windows doesn't change the
refresh rate when you unplug. PowerHz does it for you: choose one rate for when you're plugged in and
another for when you're on battery, and it switches automatically whenever the power source changes.
It sits in the system tray, works with multiple displays (each with its own settings), and needs no
admin rights or internet access.

On Windows 11 laptops whose screen supports **Dynamic refresh rate** (DRR), you can also choose
**Dynamic** for either power state: Windows then runs the screen at its full rate when something moves
(scrolling, video, the mouse) and drops it when nothing does. For example: a fixed 120 Hz when plugged
in, and Dynamic (120 Hz) on battery. See [Dynamic refresh rate](#dynamic-refresh-rate).

This is a one-person hobby project I made to fix a personal annoyance. To report a problem or make a
suggestion, open an [issue](../../issues) (issues are public, so please don't post personal details). For
security problems, use the [private reporting form](../../security/advisories/new) instead. I'll look at
reports when I can, but please forgive me if I'm slow to respond.

## Install
Download `PowerHz-Setup-<version>.exe` from the [latest release](../../releases/latest) and run it. It installs per-user (no admin) to
`%LOCALAPPDATA%\Programs\PowerHz`, adds a Start Menu entry, and registers
in Settings → Apps → Installed apps. Running the setup again upgrades in place and keeps your settings.
If you choose a different folder when upgrading, the old copy is closed and removed.

**Upgrading from Refresh Rate Switcher** (1.2.4 or earlier): just run the PowerHz installer. It closes and
removes Refresh Rate Switcher (files, Start Menu entry, startup entry and its Installed apps entry), keeps
your "start with Windows" choice, and PowerHz takes over your settings the first time it starts.

<img src="docs/screenshots/start-menu.png" width="110" alt="Start Menu entry" align="right">

Setup asks whether to **start the app when you sign in to Windows** (recommended; you can change it later).
For silent installs, use `/S`, and add `/NOSTARTUP` to skip the startup entry. A silent install closes a
running copy but doesn't start the app again (so scripts that wait for setup to finish don't wait forever);
it starts at the next sign-in, or from the Start Menu.

On first run, the built-in laptop screen is set to switch between its highest rate when plugged in and
60 Hz (or its lowest rate) on battery; if it supports Dynamic refresh rate, it gets Dynamic on battery instead. External monitors are left alone until you turn them on in Settings,
with one exception: on a PC with no built-in screen (a desktop), the main monitor is switched from the start.

### Security warnings
The installer and app are **not code-signed**, so Windows may warn you the first time:
- **SmartScreen** ("Windows protected your PC"): click **Run anyway**. On some versions of Windows,
  click **More info** first.
- **Antivirus**: some products may flag unsigned installers like this one. Setup asks a running copy of the
  app to exit before upgrading; only for versions before 1.2.2, which don't understand that request, does it
  stop the process running from the install folder (never other programs with the same name).

<p align="center"><img src="docs/screenshots/smartscreen.png" width="420" alt="Windows SmartScreen warning for the unsigned setup file, with a Run anyway button"></p>

Every release is built by [GitHub Actions](../../actions/workflows/release.yml) directly from the source in
this repository, so you can see exactly what went into it. If you'd rather not trust a pre-built binary,
[build it from source](#build-from-source).

To check that a download is genuine (1.2.3 and later): each release lists the installer's SHA-256
checksum in `SHA256SUMS.txt` (compare it with `Get-FileHash PowerHz-Setup-<version>.exe` in
PowerShell), and carries a signed record that GitHub Actions built it from this repository
(`gh attestation verify PowerHz-Setup-<version>.exe --repo noelchan127/powerhz`).

## Use
The tray icon shows the current refresh rate: **blue** when plugged in, **amber** on battery, **grey** when auto-switch is off.
A short bar under the number means Dynamic refresh rate is on.
Hover over it to see the current rate and both settings, for example
"120 Hz · Plugged in / AC 120 Hz · Battery Dyn 120".

| Plugged in | On battery |
|:---:|:---:|
| <img src="docs/screenshots/tray-icon-plugged-in.png" width="142" alt="Blue 120 Hz tray icon"> | <img src="docs/screenshots/tray-icon-battery.png" width="142" alt="Amber 120 Hz tray icon with a bar under the number: Dynamic on battery"> |

Click the icon to show the quick menu:

| Plugged in | On battery |
|:---:|:---:|
| <img src="docs/screenshots/tray-menu-plugged-in.png" width="400" alt="Tray menu when plugged in, with the Plugged in submenu open showing Dynamic (120 Hz), 120 Hz (current) and lower rates"> | <img src="docs/screenshots/tray-menu-battery.png" width="400" alt="Tray menu on battery, with the On battery submenu open showing Dynamic (120 Hz) (current), 120 Hz and lower rates"> |

- **Settings…**: opens the settings window
- **Auto-switch enabled**: master on/off toggle
- **Plugged in ▸ / On battery ▸**: pick the rate for each state (or **Dynamic**, where it's supported).
  With more than one display, each display gets its own submenu.
- **Switch this display**: turn switching on or off for a display (with one display it's in the main menu)
- **Start with Windows**, **Show notifications**, **About**, **Exit**

**Start with Windows** follows Windows' own switch too: if you turn the app off in Task Manager → Startup apps
(or Settings → Apps → Startup), it shows as off here, and switching it on here turns it back on. The installer
follows it too: upgrading keeps it off, and ticking the option in the installer turns it back on.

### Settings window
Open it from **Settings…** in the tray menu, or from the Start Menu. Each connected display has its own
card: switch it on to choose its plugged-in and battery rates (a display that isn't switched takes one line). A new
monitor appears as soon as it's connected, and the rate lists update if you change resolution.

Changes apply immediately, and only to the display and power state you changed: a rate you picked in
Windows for another display stays. You can choose rates while auto-switch is off, ready for when you turn
it on. The line under each display shows its current rate, and says so if it was changed outside the app.
Closing the window keeps the app running in the tray.

| Plugged in | On battery |
|:---:|:---:|
| <img src="docs/screenshots/settings-window-plugged-in.png" width="380" alt="Settings window when plugged in: built-in display now 120 Hz, using the plugged-in rate"> | <img src="docs/screenshots/settings-window-battery.png" width="380" alt="Settings window on battery: built-in display now Dynamic 120 Hz, using the battery rate"> |

<p align="center"><img src="docs/screenshots/settings-2displays.png" width="429" alt="Settings window with a built-in display and an external monitor, each with its own rates"><br>
<sub>Example with an external monitor connected</sub></p>

Settings follow the monitor rather than the port, so a monitor keeps its settings when you plug it into a
different port or dock. Two identical monitors (same make and model) are told apart by the port they were
last connected to, and are named (1) and (2) in port order: plugging in a second one doesn't change the
first one's settings, but if you swap their cables, they swap settings. A monitor that briefly disconnects (a dock reconnecting, switching inputs, a
graphics driver update) is set back to its rate when it returns.

The window and the tray menu follow Windows' light or dark mode, accent colour and contrast themes; **Colours**
in the window can keep them light or dark whatever Windows uses. The window also follows Windows' text size
(Settings → Accessibility → Text size).

The **About** tab shows the version, copyright and licence (it opens the copy installed with the app), and
links to the latest release, the source code, issues and the private security reporting form. The app itself never connects
to the internet, so it doesn't check for updates automatically: to update, download the latest installer and
run it. **Copy system info** copies your display details, and how long the last switches took, to paste into a report.

<p align="center"><img src="docs/screenshots/about.png" width="380" alt="About tab: version 1.4.0, copyright Noel Chan, licence, update, source code and problem-report links, and Copy system info"></p>

When the power source changes it asks Windows for the new rate straight away and, if notifications are
on, tells you. How long the screen then takes is up to Windows and the graphics driver, often a second or two:

<img src="docs/screenshots/notification-plugged-in.png" width="380" alt="Notification: Plugged in, refresh rate set to 120 Hz"> <img src="docs/screenshots/notification-battery.png" width="380" alt="Notification: On battery, refresh rate set to Dynamic (120 Hz)">

It's lightweight and uses very few resources: about 6 MB of memory in the tray, and no CPU while idle,
because it sleeps until the power source or display setup changes. Reacting to a change takes the app
around 10 ms. The settings window is only created when you open it and is freed again when you close it.

<img src="docs/screenshots/task-manager.png" width="600" alt="Task Manager showing PowerHz as a background process using 0% CPU and 0.5 MB of memory">

## Uninstall
Settings → Apps → Installed apps → PowerHz → Uninstall.
This closes the app and removes files, the Start Menu entry, the startup entry (including Windows'
Startup apps setting for it) and saved settings.

## Dynamic refresh rate
Windows 11's Dynamic refresh rate (DRR) needs a screen with variable refresh rate (VRR) that runs at 120 Hz or
more, and a graphics driver that supports it. Where Windows supports it, PowerHz offers **Dynamic (*xx* Hz)** at
the top of each rate list, next to the fixed rates: one for each rate of 120 Hz or more, like Windows Settings
(for example a monitor with both Dynamic (120 Hz) and Dynamic (240 Hz)). It's the same setting as "Dynamic" in
Settings → System → Display → Advanced display, and PowerHz turns it on or off as the power source changes.

- Choose Dynamic for one power state and a fixed rate for the other, or Dynamic for both.
- A fixed rate always turns Dynamic off; choosing Dynamic sets the screen to that top rate first.
- When you choose Dynamic, the fixed rate chosen before is kept as the fallback. If Windows won't turn Dynamic
  on, PowerHz sets that fixed rate straight away, tells you once, and doesn't try again until the PC wakes from
  sleep or you open its settings. If Windows says no for good, that choice isn't offered again: just that top
  rate on a screen where Dynamic works at another (e.g. Dynamic at 144 Hz on a monitor that only does 120 and
  240 Hz), or Dynamic altogether on a screen where it never worked (until Windows is seen with it on, e.g. after
  turning it on in Windows Settings).
- A new screen gets Dynamic on battery by default only once Windows has confirmed it works there; otherwise it
  starts with fixed rates and you can choose Dynamic yourself.
- Windows only answers whether a screen supports Dynamic while it runs at 120 Hz or more. PowerHz remembers
  screens where it works, offers it on built-in screens of 120 Hz or more, and on an external monitor once
  Windows has shown it works there (it's on, or the monitor ran at 120 Hz or more when PowerHz asked).
- Displays without DRR, and Windows 10, show only fixed rates.
- After the PC wakes from sleep, PowerHz switches once you unlock: Windows doesn't allow display changes on the
  lock screen.
- The tray icon has a short bar under the number while Dynamic is on.
- **Copy system info** (About tab) shows each display's Dynamic refresh rate state, your graphics driver, and
  what PowerHz asked Windows, which helps if something doesn't work on your PC.

## Known limitations
- Laptop vendor utilities (e.g. Armoury Crate, Lenovo Vantage, Dell/HP tools) that also change the refresh rate
  on power events will conflict with this app. Turn that feature off in the vendor tool.
- Displays set to **Duplicate** share one refresh rate, so they appear as a single entry.
- If you change a display's rate yourself in Windows Settings, the app leaves it until the next time you
  plug in or unplug, the PC wakes from sleep (some drivers reset the rate on wake, so it's set again then),
  the monitor is reconnected, or you change that display's rates in the app. Only in the first few seconds after
  a switch is another rate set back, once: that's usually a driver or vendor tool reacting to the charger.
- On laptops where Windows turns HDR off on battery, plugging in or unplugging changes the screen twice (HDR and
  the refresh rate), so it can take a few seconds. Dynamic on battery avoids the second change.
- Only progressive (non-interlaced) refresh rates are offered.

## Build from source
`dotnet build -c Release` (needs the .NET SDK; the .NET Framework 4.8 reference assemblies come from NuGet automatically).

Installer: `makensis installer.nsi` (NSIS 3) after building; output goes to `out\`.

Tests: `PowerHz.exe --selftest <folder>` checks the Windows display APIs on your machine
(without changing anything), the settings logic and the window layout, and writes a report and preview
images to the folder. GitHub Actions also runs [`.github/scripts/test-windows.ps1`](.github/scripts/test-windows.ps1),
which installs, upgrades, runs and uninstalls the app on Windows for every change, and
[`.github/scripts/test-hardware.ps1`](.github/scripts/test-hardware.ps1), which runs the app with virtual
monitors (several refresh rates, plugged in and out) and a simulated charger, sleep and wake.

## Reporting problems and security issues
Bugs and suggestions: open an [issue](../../issues). Please include the app version, your Windows version,
your laptop or monitor model, and what happened (**Copy system info** on the About tab helps). Issues are
public, so leave out anything personal.

Security problems: please don't post them as issues. Use the
[private reporting form](../../security/advisories/new) instead. See [SECURITY.md](SECURITY.md) for details.

## Licence
Copyright (C) 2026 Noel Chan

This program is free software: you can redistribute it and/or modify it under the terms of the
GNU General Public License as published by the Free Software Foundation, either version 3 of the
License, or (at your option) any later version. It is distributed WITHOUT ANY WARRANTY; see
[LICENSE](LICENSE) for the full terms.

