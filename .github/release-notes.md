Windows tray app that sets the display refresh rate automatically when you plug in or unplug.

### What's new in 1.3.0
- **New name: PowerHz** (formerly Refresh Rate Switcher). Installing PowerHz replaces Refresh Rate Switcher: it closes and removes the old app, keeps your "start with Windows" choice, and takes over your settings.
- **Windows 11 Dynamic refresh rate (DRR).** On screens that support it, each power state can now be set to **Dynamic**: full speed when something on screen moves, a lower rate when nothing does. For example, a fixed 120 Hz when plugged in and Dynamic (120 Hz) on battery. Monitors with more than one Dynamic option (e.g. 120 and 240 Hz) get each of them. New laptops with DRR get Dynamic on battery by default, and the tray icon shows a small bar while Dynamic is on. The app no longer turns DRR off unless you choose a fixed rate.
- If a screen is left with the desktop at a lower rate than the panel (e.g. Dynamic turned off elsewhere), the app now notices and sets it properly.
- Waking from sleep to the lock screen: switching now waits until you unlock (Windows allows no display changes on the lock screen).
- **Copy system info** now includes your graphics card and driver version.
- **Report a problem** link on the About tab, and a bug report form on GitHub. Security problems still go through the private reporting form.
- About tab: link to all my apps at [noelchan127.github.io](https://noelchan127.github.io/).

Earlier changes are listed in the [previous releases](https://github.com/noelchan127/powerhz/releases).

### Install
Download the **PowerHz-Setup** installer below and run it. It installs just for your account (no admin), and upgrading keeps your settings. Windows SmartScreen may warn because the installer isn't code-signed: click **More info**, then **Run anyway**. To check your download, compare it with `SHA256SUMS.txt` (see the README).

Requires Windows 10 (1903+) or 11; Dynamic refresh rate needs Windows 11 and a screen that supports it. Licensed under GNU GPL v3 (or later). Problems and suggestions: [open an issue](https://github.com/noelchan127/powerhz/issues). Security problems: use the [private reporting form](https://github.com/noelchan127/powerhz/security/advisories/new).
