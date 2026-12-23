Windows tray app that sets the display refresh rate automatically when you plug in or unplug.

### What's new in 1.4.0
- **New look with dark mode.** The settings window and tray menu follow Windows' light or dark mode and accent colour, or can be set to always light or dark. Contrast themes are supported. It uses no more memory than before.
- The settings window follows Windows' text size (Settings → Accessibility), and opens at the right size on a monitor with different scaling.
- The window has no Close button any more: use the X or Esc (it keeps running in the tray, as before). Ctrl+Tab goes to About and back.
- With several displays the settings window is shorter: a display that isn't switched takes one line. The mouse wheel over a closed list scrolls the window instead of changing the rate.
- **Switches as soon as you plug in or unplug.** It used to wait half a second first. A charger that drops out for a moment while connecting (common with USB-C) still causes only one switch.
- After unlocking, switching starts sooner, and a change Windows refuses is tried again after 1 second instead of 5.
- If the graphics driver or a laptop maker's tool resets the rate just after a switch, PowerHz sets it again, once. Rates you pick in Windows later are still left alone.
- A refusal at the moment of plugging in or unplugging no longer makes PowerHz give up on Dynamic refresh rate, or show a warning, unless Windows refuses again.
- **Fixed:** the first click on the tray icon after every start did nothing.
- **Fixed:** notifications showed an old icon, e.g. "60" when the rate had just been set to 120 Hz. They now show the new rate, and PowerHz's own logo at the top. Windows lists PowerHz's notifications under a new entry, so if you had turned them off in Windows Settings, turn them off again there.
- **Fixed:** in the tray menu, submenus were all bold, and `&` in a monitor's name was shown wrongly.
- **Fixed:** a laptop that briefly reports its power source as unknown is no longer taken as plugged in.
- **Copy system info** now lists the last switches and how long each took.

Earlier changes are listed in the [previous releases](https://github.com/noelchan127/powerhz/releases).

### Install
Download the **PowerHz-Setup** installer below and run it. It installs just for your account (no admin), and upgrading keeps your settings. Windows SmartScreen may warn because the installer isn't code-signed: click **More info**, then **Run anyway**. To check your download, compare it with `SHA256SUMS.txt` (see the README).

Requires Windows 10 (1903+) or 11; Dynamic refresh rate needs Windows 11 and a screen that supports it. Licensed under GNU GPL v3 (or later). Problems and suggestions: [open an issue](https://github.com/noelchan127/powerhz/issues). Security problems: use the [private reporting form](https://github.com/noelchan127/powerhz/security/advisories/new).
