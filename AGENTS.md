# PowerHz: notes for AI agents

Read this first, whichever AI tool you are (Claude, Codex, Gemini, etc.). `CLAUDE.md` and `GEMINI.md` only point here. Keep it up to date when how the repo is built, tested or released changes. `README.md` is for people.

## Working with the owner
- The owner reviews results, not code. Make the changes, test them, push them and report back in plain language; don't ask him to run commands, edit files, merge or tag.
- Several AIs may work on this repo and review each other. Keep commits small and clearly described.
- Commit as `Noel Chan <noelchan127@users.noreply.github.com>`, plus any attribution trailer your tool requires.

## What it is
- A Windows tray app (C#, .NET Framework 4.8 built with the .NET 10 SDK, WinForms) that switches display refresh rate between AC power and battery, including Windows 11 Dynamic refresh rate (DRR). Installed with an NSIS installer (`installer.nsi`).
- Named **Refresh Rate Switcher** up to 1.2.4. The old names stay in the code on purpose, for upgrades: `Settings.LegacyKeyPath` (settings moved on first start), and in `installer.nsi` the `OLD*` defines (closes and removes the old app, keeps its startup choice). Tests in `test-windows.ps1` install the last old-name releases and upgrade them.
- DRR: `NativeDisplay` reads `DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE` (0x10) with the Windows 11 virtual-refresh-rate query flags, and turns it on or off with `SetDisplayConfig` (dry run with `SDC_VALIDATE`, apply, then read back). Windows stores Dynamic as the BOOST flag + the path's "virtual" rate a whole fraction of the panel's rate (120 → 60 Hz: same numerator, denominator ×2), and only accepts it in a dry run while the panel runs at 120 Hz or more: `CheckDrrSupport` returns null (unknown) below that. Whether to offer it is `TrayApp.DecideDrr` (remembered per display as `DrrKnown`; a final no from Windows — `DrrFailure.Refused`/`Ignored` — sets `DrrRefused` on a display never seen working, or adds the top rate to `DrrRefusedTops` on one where it works; any other failure blocks Dynamic on that display for the session, so the fallback's display change can't loop). Switching one display is `TrayApp.ApplyDisplay` with an `IDisplayDriver`, played by `FakeDriver` in the self-test scenarios. New displays default to Dynamic only when confirmed. One "Dynamic (n Hz)" per rate ≥ 120 Hz (`RateTarget.DynamicTops`); the chosen top is `PluggedInDynamicHz`/`BatteryDynamicHz`, the fixed Hz stays as the fallback. What it asked Windows is kept in `NativeDisplay.DrrLog` and shown in "Copy system info" (with graphics driver info from WMI). CI's virtual monitors don't support DRR, so real behaviour can only be checked on a DRR laptop or monitor.
- Switching speed: Windows and the driver take about 1.7 s per screen change on a real laptop, and HDR turning off on battery is one of its own: whichever asks second waits for the first (seen as "check 1700" or a late start in the switch log). With Dynamic on battery only the wait remains (60-80 ms for the switch itself). Tried and removed: listening to GUID_ACDC_POWER_SOURCE as well; it came first but made nothing faster. A real power change is applied at once (`TrayApp.SwitchNow`, posted from the event), other power notifications are looked at again after `PowerWaitMs`, and a second change within `BounceMs` waits too (USB-C chargers drop out while negotiating). Because the driver may still be busy then, that pass is `early`: a failure is retried (`RetryMs`) before it's reported, before falling back and before Dynamic is remembered as refused. `Settle` sets a rate again once if something resets it within `SettleMs`. Timings of the last switches are in `TrayApp.SwitchLog` ("Copy system info").
- Look: `Theme.cs` (light, dark and contrast-theme colours, title bar, tray-menu drawing) and `Controls.cs` (standard Windows Forms controls that only draw themselves differently, so keyboard and screen readers keep working). `SettingsForm.FitPages` lays everything out by hand for the monitor's scaling; there's no auto-scaling. Colours are read when the window or menu opens and on `UserPreferenceChanged` while the window is open. The self-test checks text contrast and saves pictures of both modes.
- Windows Forms traps: `ContextMenuStrip.Opening` arrives with `Cancel = true` while the menu is empty (`TrayMenu.Create` clears it), and `NotifyIcon.ShowBalloonTip` shows an old tray icon on Windows 11 (`Balloon` sends its own picture). The small icon in a notification's header comes from the app's registered identity (`NotificationIdentity`, `app.ico` installed next to the exe); without one Windows keeps the first tray icon it ever saw.
- Main files: `Program.cs` (entry; `--selftest <dir>` runs built-in checks for CI), `TrayApp.cs`, `TrayMenu.cs`, `SettingsForm.cs`, `Theme.cs`, `Controls.cs`, `Settings.cs`, `NativeDisplay.cs` (Windows display APIs), `AppHost.cs` (`AppInfo`, `RateTarget`), `DisplayCache.cs`, `SelfTest.cs`.

## Making a change
1. Work on a `feature/...` branch and open a pull request into `main`. CI (`release.yml`) builds the app and installer and runs the Windows end-to-end tests (`.github/scripts/test-windows.ps1`); `hardware-sim.yml` runs virtual-monitor and battery scenarios on pull requests and `test/**` branches. Merge when both are green. Docs-only changes can go straight to `main`.
2. Building needs Windows, so rely on CI; an agent's Linux shell can't build or run it.
3. **Don't change the version** for ordinary changes. Note them in `.github/release-notes.md` for the next release.

## README pictures
Retake them when the window, menu or notifications change (the About picture shows the version). The set in `docs/screenshots` was made in CI on a `test/**` branch that is never merged: a 2880×1800 virtual monitor made the main one, 200% scaling set live with `DisplayConfigSetDeviceInfo` (type -4), and the real `SettingsForm`, `TrayMenu` and `Balloon` shown with the self-test's `FakeHost`. Corners were rounded afterwards, as CI machines don't draw them. For notifications: turn off Do Not Disturb first (Win+N, Space) and have no full-screen window open.

## Releasing (only when the owner explicitly says so)
1. Bump the version in `PowerHz.csproj` (`<Version>`) and `installer.nsi` (`!define VERSION`); CI fails if they differ. Update `.github/release-notes.md`.
2. Merge to `main`.
3. Run the "Build and release" workflow by hand (`workflow_dispatch`, input `version`), e.g. `gh api -X POST repos/noelchan127/powerhz/actions/workflows/release.yml/dispatches -f ref=main -f inputs[version]=1.2.5`. It creates tag `v<version>` and the release with the installer, checksums and build provenance.
4. Agent sessions can't push tags or use the releases API; the workflow does both.
5. Check the run succeeded and the release has its files.
6. Update the PowerHz card and pictures on the home page (repo `noelchan127/noelchan127.github.io`, see its `AGENTS.md`) if the look or description changed, then tell the owner.

## Gotchas
- Use `gh api` (REST) rather than GraphQL `gh` commands, which may be blocked in agent sessions.
- Dependabot opens update PRs for Actions; they get the same CI.
