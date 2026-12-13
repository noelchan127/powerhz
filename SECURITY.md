# Security Policy

## Supported versions

Only the [latest release](https://github.com/noelchan127/powerhz/releases/latest)
receives security fixes. Please update to it before reporting a problem.

## Reporting a vulnerability

**Please don't report security problems publicly**, including in this repository's public [issues](https://github.com/noelchan127/powerhz/issues).

Report them privately through GitHub instead:

1. Go to the [Security tab](https://github.com/noelchan127/powerhz/security) of this repository.
2. Click **Report a vulnerability**
   ([direct link](https://github.com/noelchan127/powerhz/security/advisories/new)).
3. Describe the problem, the version and Windows version you used, and the steps to reproduce it.

Only the maintainer can see the report. This is a one-person hobby project, so replies are
best-effort, but I'll let you know what happens next. Once a fix is released, you'll be credited in the advisory unless you'd prefer not to be.

## Scope

In scope:
- The PowerHz app (formerly Refresh Rate Switcher) and its installer/uninstaller
- The build and release workflow in `.github/workflows`

Not security issues (please report these, and ordinary bugs, as [issues](https://github.com/noelchan127/powerhz/issues)):
- The Windows SmartScreen / antivirus warning caused by the installer not being code-signed
- Dynamic refresh rate not being offered or not turning on for a display (please include **Copy system info**)
