# PowerHz – end-to-end tests on a real Windows machine (run by GitHub Actions).
# Copyright (C) 2026 Noel Chan
# SPDX-License-Identifier: GPL-3.0-or-later
#
# Covers: built-in self-test, silent install/uninstall, the "start with Windows" choice,
# upgrading from earlier releases (named Refresh Rate Switcher), single-instance behaviour, the settings window,
# and idle memory / CPU use. Results and screenshots go to test-results\.

$ErrorActionPreference = 'Stop'
$results = Join-Path $PWD 'test-results'
New-Item -ItemType Directory -Force $results | Out-Null
$exeName = 'PowerHz.exe'
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\PowerHz'
$installedExe = Join-Path $installDir $exeName
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$approvedKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
$uninstKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PowerHz'
$settingsKey = 'HKCU:\Software\PowerHz'
$setup = (Get-ChildItem out -Filter 'PowerHz-Setup-*.exe' | Select-Object -First 1).FullName
$Version = [IO.Path]::GetFileNameWithoutExtension($setup) -replace '^PowerHz-Setup-', ''
$windowTitle = 'PowerHz'
# The same app under its old name, Refresh Rate Switcher (up to 1.2.4)
$oldExeName = 'RefreshRateSwitcher.exe'
$oldInstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Refresh Rate Switcher'
$oldInstalledExe = Join-Path $oldInstallDir $oldExeName
$oldUninstKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RefreshRateSwitcher'
$oldSettingsKey = 'HKCU:\Software\RefreshRateSwitcher'
$oldLnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Refresh Rate Switcher.lnk'
$script:failures = 0
$summary = New-Object System.Collections.Generic.List[string]

function Check([bool]$ok, [string]$what) {
  $line = $(if ($ok) { 'PASS  ' } else { 'FAIL  ' }) + $what
  Write-Host $line
  $summary.Add($line)
  if (-not $ok) { $script:failures++ }
}
function Note([string]$text) { Write-Host "      $text"; $summary.Add("      $text") }

function RunValue { (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).PowerHz }
function OldRunValue { (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).RefreshRateSwitcher }
function AppProcs { @(Get-Process PowerHz -ErrorAction SilentlyContinue) }
function OldAppProcs { @(Get-Process RefreshRateSwitcher -ErrorAction SilentlyContinue) }
function StopApp { @(AppProcs; OldAppProcs) | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 1 }

function Install([string]$file, [string[]]$extra = @()) {
  # -Wait would also wait for anything setup starts; wait for setup itself, with a time limit
  $p = Start-Process $file -ArgumentList (@('/S') + $extra) -PassThru
  if (-not $p.WaitForExit(120000)) { $p.Kill(); return -1 }
  return $p.ExitCode
}
function Uninstall {
  StopApp
  if (-not (Test-Path "$installDir\Uninstall.exe")) { return }
  Start-Process "$installDir\Uninstall.exe" -ArgumentList '/S' -Wait
  # The NSIS uninstaller re-launches itself from %TEMP%; wait for it to finish
  for ($i = 0; $i -lt 60 -and (Test-Path $uninstKey); $i++) { Start-Sleep -Milliseconds 500 }
  Start-Sleep 1
}

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class W32 {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint ms, out IntPtr result);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

function Screenshot([string]$name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $h = [W32]::FindWindow([NullString]::Value, $windowTitle)
  if ($h -ne [IntPtr]::Zero) {
    $r = New-Object W32+RECT
    [W32]::GetWindowRect($h, [ref]$r) | Out-Null
    $w = [Math]::Min($r.Right, $b.Width) - [Math]::Max($r.Left, 0)
    $hh = [Math]::Min($r.Bottom, $b.Height) - [Math]::Max($r.Top, 0)
    if ($w -gt 0 -and $hh -gt 0) {
      $crop = $bmp.Clone((New-Object System.Drawing.Rectangle ([Math]::Max($r.Left, 0)), ([Math]::Max($r.Top, 0)), $w, $hh), $bmp.PixelFormat)
      $crop.Save((Join-Path $results "$name-window.png"))
      $crop.Dispose()
    }
  }
  $bmp.Save((Join-Path $results "$name-desktop.png"))
  $g.Dispose(); $bmp.Dispose()
}

# "Memory" in Task Manager's Processes tab = private working set
function PrivateWS([System.Diagnostics.Process]$p) {
  try { (Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "IDProcess=$($p.Id)").WorkingSetPrivate } catch { 0 }
}
function Usage([System.Diagnostics.Process]$p) {
  $p.Refresh()
  '{0:N1} MB in Task Manager (private working set), {1:N1} MB working set, {2} threads, {3} handles' -f ((PrivateWS $p) / 1MB), ($p.WorkingSet64 / 1MB), $p.Threads.Count, $p.HandleCount
}
$errorLog = Join-Path $env:TEMP 'PowerHz-errors.log'
Remove-Item $errorLog -ErrorAction SilentlyContinue

# ------------------------------------------------------------------ machine info
$os = Get-CimInstance Win32_OperatingSystem
Note "Runner: $($os.Caption) $($os.Version), $([Environment]::ProcessorCount) CPUs"
Get-CimInstance Win32_VideoController | ForEach-Object { Note "GPU: $($_.Name), $($_.CurrentHorizontalResolution)x$($_.CurrentVerticalResolution) @ $($_.CurrentRefreshRate) Hz" }
Note "Power: $([System.Windows.Forms.SystemInformation]::PowerStatus.PowerLineStatus)"

# ------------------------------------------------------------------ 1. built-in self-test
Write-Host "`n== Built-in self-test"
$p = Start-Process "bin\Release\net48\$exeName" -ArgumentList '--selftest', "`"$results`"" -Wait -PassThru
Get-Content "$results\selftest.txt" | Write-Host
Check ($p.ExitCode -eq 0) "self-test exit code $($p.ExitCode)"

# ------------------------------------------------------------------ 2. fresh install, default options
Write-Host "`n== Fresh silent install"
StopApp
Remove-Item $settingsKey -Recurse -ErrorAction SilentlyContinue
Remove-ItemProperty $runKey PowerHz, RefreshRateSwitcher -ErrorAction SilentlyContinue
Remove-Item $oldSettingsKey -Recurse -ErrorAction SilentlyContinue
Check ((Install $setup) -eq 0) 'installer exit code 0'
foreach ($f in $exeName, "$exeName.config", 'LICENSE.txt', 'Uninstall.exe') {
  Check (Test-Path (Join-Path $installDir $f)) "installed $f"
}
Check (Test-Path (Join-Path $installDir 'app.ico')) 'icon file for notifications installed'
$lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'PowerHz.lnk'
Check (Test-Path $lnk) 'Start Menu shortcut created'
$item = (New-Object -ComObject Shell.Application).NameSpace((Split-Path $lnk)).ParseName('PowerHz.lnk')
Check ($item.ExtendedProperty('System.AppUserModel.ID') -eq 'NoelChan.PowerHz') "shortcut has the app's identity ($($item.ExtendedProperty('System.AppUserModel.ID')))"
Check ((New-Object -ComObject WScript.Shell).CreateShortcut($lnk).TargetPath -eq $installedExe) 'shortcut starts the installed app'
$u = Get-ItemProperty $uninstKey -ErrorAction SilentlyContinue
Check ($u.DisplayVersion -eq $Version) "Installed apps entry shows version $($u.DisplayVersion)"
Check ((RunValue) -eq "`"$installedExe`" --background") "starts with Windows by default: $(RunValue)"

# ------------------------------------------------------------------ 3. running app
Write-Host "`n== Running in the background"
Start-Process $installedExe -ArgumentList '--background'
Start-Sleep 6
$procs = AppProcs
Check ($procs.Count -eq 1) "app is running ($($procs.Count) process)"
$app = $procs[0]
Note ('idle in tray: ' + (Usage $app))
$idKey = 'HKCU:\Software\Classes\AppUserModelId\NoelChan.PowerHz'
$idv = Get-ItemProperty $idKey -ErrorAction SilentlyContinue
Check ($idv.DisplayName -eq 'PowerHz' -and $idv.IconUri -eq (Join-Path $installDir 'app.ico')) "notifications have their own name and icon ($($idv.IconUri))"
$cpu0 = $app.TotalProcessorTime; Start-Sleep 20; $app.Refresh()
$cpuMs = ($app.TotalProcessorTime - $cpu0).TotalMilliseconds
Note ("CPU over 20 s idle: {0:N0} ms" -f $cpuMs)
Check ($cpuMs -lt 200) 'idle CPU use is negligible'
$idlePrivate = PrivateWS $app
Check ($idlePrivate -gt 0 -and $idlePrivate -lt 20MB) 'idle memory (Task Manager) under 20 MB'
$displays = @(Get-ChildItem "$settingsKey\Displays" -ErrorAction SilentlyContinue)
Check ($displays.Count -ge 1) "settings saved for $($displays.Count) display(s)"
$displays | ForEach-Object { $v = Get-ItemProperty $_.PSPath; Note "display '$($v.Name)' id=$($v.Key) switched=$($v.Managed) $($v.PluggedInHz)/$($v.BatteryHz) Hz" }

Write-Host "`n== Second launch opens the settings window"
Start-Process $installedExe -Wait
Start-Sleep 4
Check ((AppProcs).Count -eq 1) 'still a single instance'
$h = [W32]::FindWindow([NullString]::Value, $windowTitle)
Check ($h -ne [IntPtr]::Zero) 'settings window opened'
Screenshot 'installed-app'
Note ('with window open: ' + (Usage $app))

# Dark mode turned on in Windows while the window is open: it follows at once
function WindowsDark([int]$dark) {
  Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme (1 - $dark) -Type DWord
  $r = [IntPtr]::Zero
  [W32]::SendMessageTimeout([IntPtr]0xffff, 0x001A, [IntPtr]::Zero, 'ImmersiveColorSet', 2, 3000, [ref]$r) | Out-Null   # WM_SETTINGCHANGE
  Start-Sleep 3
}
function Brightness([string]$png) {
  $b = New-Object System.Drawing.Bitmap $png
  $c = $b.GetPixel([int]($b.Width / 2), $b.Height - 14); $b.Dispose()   # the window's background, below the text
  ($c.R + $c.G + $c.B) / 3
}
Check ((Brightness "$results\installed-app-window.png") -gt 200) 'light window while Windows uses light mode'
WindowsDark 1
Screenshot 'installed-app-dark'
Check ((Brightness "$results\installed-app-dark-window.png") -lt 60) 'dark mode turned on in Windows: the open window follows'
Note ('with window open, after changing colours: ' + (Usage $app))
WindowsDark 0
Screenshot 'installed-app-light-again'
Check ((Brightness "$results\installed-app-light-again-window.png") -gt 200) '…and back to light'
Remove-Item "$results\installed-app-light-again-*.png"

# Windows' "Text size" raised while the window is open: the whole window grows, and shrinks back
function WindowWidth { $r = New-Object W32+RECT; [W32]::GetWindowRect($h, [ref]$r) | Out-Null; $r.Right - $r.Left }
$ak = 'HKCU:\Software\Microsoft\Accessibility'
$w0 = WindowWidth
if (-not (Test-Path $ak)) { New-Item $ak -Force | Out-Null }
Set-ItemProperty $ak TextScaleFactor 150 -Type DWord; WindowsDark 0
$w1 = WindowWidth
Screenshot 'installed-app-text150'
Remove-ItemProperty $ak TextScaleFactor; WindowsDark 0
Check ($w1 -gt $w0 * 1.4 -and (WindowWidth) -eq $w0) "text size 150%: window width $w0 → $w1 → $(WindowWidth)"

[W32]::PostMessage($h, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null   # WM_CLOSE
Start-Sleep 3
Check ([W32]::FindWindow([NullString]::Value, $windowTitle) -eq [IntPtr]::Zero) 'window closed'
Check ((AppProcs).Count -eq 1) 'app keeps running in the tray after the window closes'
Start-Sleep 2
Note ('after closing window: ' + (Usage $app))
Check ((PrivateWS $app) -le $idlePrivate * 1.5) 'memory returns close to the idle level after closing the window'
Screenshot 'after-close'

# Open and close the window repeatedly: memory and handles must not keep growing
$app.Refresh(); $h0 = $app.HandleCount
for ($i = 1; $i -le 6; $i++) {
  Start-Process $installedExe -Wait; Start-Sleep 2
  $hw = [W32]::FindWindow([NullString]::Value, $windowTitle)
  [W32]::PostMessage($hw, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 2
  if ($i -eq 1) { $app.Refresh(); $h1 = $app.HandleCount; $m1 = PrivateWS $app }
}
Start-Sleep 2; $app.Refresh()
Note ("after 6 open/close cycles: " + (Usage $app) + " (after 1st cycle: $h1 handles)")
Check ($app.HandleCount -le $h1 + 15) 'no handle leak from opening/closing the window'
Check ((PrivateWS $app) -le [Math]::Max($m1, $idlePrivate) * 1.5) 'no memory growth from opening/closing the window'

Start-Process $installedExe -ArgumentList '--background' -Wait
Check ((AppProcs).Count -eq 1) 'a second --background launch exits quietly'
Check ([W32]::FindWindow([NullString]::Value, $windowTitle) -eq [IntPtr]::Zero) '…without opening the window'

# ------------------------------------------------------------------ 4. uninstall
Write-Host "`n== Uninstall"
# As if the user had turned the app off in Task Manager → Startup apps
New-Item $approvedKey -Force | Out-Null
Set-ItemProperty $approvedKey PowerHz ([byte[]](3,0,0,0,0,0,0,0,0,0,0,0))
Uninstall
Check ($null -eq (Get-ItemProperty $approvedKey -ErrorAction SilentlyContinue).PowerHz) 'Startup apps on/off entry removed'
Check (-not (Test-Path $installDir)) 'install folder removed'
Check (-not (Test-Path $lnk)) 'Start Menu shortcut removed'
Check (-not (Test-Path $uninstKey)) 'Installed apps entry removed'
Check ($null -eq (RunValue)) 'startup entry removed'
Check (-not (Test-Path $settingsKey)) 'settings removed'

# ------------------------------------------------------------------ 5. "start with Windows" unticked, and kept on upgrade
Write-Host "`n== Install without startup"
Install $setup @('/NOSTARTUP') | Out-Null
Check ($null -eq (RunValue)) '/NOSTARTUP: no startup entry'
Start-Process $installedExe -ArgumentList '--background'; Start-Sleep 5; StopApp
Check ($null -eq (RunValue)) 'app does not add a startup entry by itself'
Install $setup | Out-Null
Check ($null -eq (RunValue)) 'reinstall keeps the earlier choice (still off)'
Install $setup @('/STARTUP') | Out-Null
Check ((RunValue) -eq "`"$installedExe`" --background") '/STARTUP turns it on'
Install $setup | Out-Null
Check ($null -ne (RunValue)) 'reinstall keeps the earlier choice (still on)'

# Turned off in Task Manager → Startup apps: an upgrade must show it unticked and keep it off
if (-not (Test-Path $approvedKey)) { New-Item $approvedKey -Force | Out-Null }
Set-ItemProperty $approvedKey PowerHz ([byte[]](3,0,0,0,0,0,0,0,0,0,0,0))
Install $setup | Out-Null
Check ($null -eq (RunValue)) 'upgrade keeps startup off when it was turned off in Task Manager'
Check ($null -eq (Get-ItemProperty $approvedKey -ErrorAction SilentlyContinue).PowerHz) '…and tidies up the Task Manager entry'
# Turned off in Task Manager, then ticked in the installer: really on again
Install $setup @('/STARTUP') | Out-Null
Set-ItemProperty $approvedKey PowerHz ([byte[]](3,0,0,0,0,0,0,0,0,0,0,0))
Install $setup @('/STARTUP') | Out-Null
Check ((RunValue) -eq "`"$installedExe`" --background" -and
       $null -eq (Get-ItemProperty $approvedKey -ErrorAction SilentlyContinue).PowerHz) 'ticking it in the installer turns it back on in Task Manager too'
# An "on" entry in Task Manager (even first byte) keeps the earlier choice
Set-ItemProperty $approvedKey PowerHz ([byte[]](2,0,0,0,0,0,0,0,0,0,0,0))
Install $setup | Out-Null
Check ($null -ne (RunValue)) 'upgrade keeps startup on when Task Manager shows it on'
Uninstall

# ------------------------------------------------------------------ 5b. setup closes only the installed copy
Write-Host "`n== Setup closes only the installed copy"
Install $setup | Out-Null
# An unrelated program that happens to have the same file name (a renamed copy of ping)
$decoyDir = Join-Path $env:RUNNER_TEMP 'decoy'
New-Item -ItemType Directory -Force $decoyDir | Out-Null
Copy-Item "$env:WINDIR\System32\PING.EXE" (Join-Path $decoyDir $exeName) -Force
$decoy = Start-Process (Join-Path $decoyDir $exeName) -ArgumentList '-n', '600', '127.0.0.1' -WindowStyle Hidden -PassThru
Start-Process $installedExe -ArgumentList '--background'; Start-Sleep 5
function InstalledProcs { @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -eq $installedExe }) }
$before = @(InstalledProcs)
Check ($before.Count -eq 1) 'installed app running before reinstall'
Check ((Install $setup) -eq 0) 'reinstall over a running app: exit code 0'
Check ((InstalledProcs).Count -eq 0) 'reinstall asked the running app to exit (and setup finished: it doesn''t leave the app running under it)'
$decoy.Refresh(); Check (-not $decoy.HasExited) 'unrelated program with the same file name still running after reinstall'
Start-Process $installedExe -ArgumentList '--background'; Start-Sleep 5
Start-Process "$installDir\Uninstall.exe" -ArgumentList '/S' -Wait
for ($i = 0; $i -lt 60 -and (Test-Path $uninstKey); $i++) { Start-Sleep -Milliseconds 500 }
Start-Sleep 1
Check (-not (Test-Path $installDir)) 'uninstall over a running app removes the install folder'
$decoy.Refresh(); Check (-not $decoy.HasExited) 'unrelated program with the same file name still running after uninstall'
Stop-Process -Id $decoy.Id -Force -ErrorAction SilentlyContinue
Uninstall

# ------------------------------------------------------------------ 6. upgrade from 1.1.3 (Refresh Rate Switcher)
# Checks that the old app is closed and removed, and what it leaves behind is moved to PowerHz
function OldAppGone([string]$what) {
  Check ((OldAppProcs).Count -eq 0) "$what`: the running Refresh Rate Switcher was closed"
  Check (-not (Test-Path $oldInstallDir)) "$what`: Refresh Rate Switcher's folder removed"
  Check (-not (Test-Path $oldUninstKey)) "$what`: Refresh Rate Switcher removed from Installed apps"
  Check (-not (Test-Path $oldLnk)) "$what`: Refresh Rate Switcher's Start Menu shortcut removed"
  Check ($null -eq (OldRunValue) -and $null -eq (Get-ItemProperty $approvedKey -ErrorAction SilentlyContinue).RefreshRateSwitcher) "$what`: Refresh Rate Switcher's startup entry removed"
  Check (Test-Path $installedExe) "$what`: PowerHz installed"
}

Write-Host "`n== Upgrade from 1.1.3 (Refresh Rate Switcher)"
$old = Join-Path $env:RUNNER_TEMP 'old'
New-Item -ItemType Directory -Force $old | Out-Null
try {
  gh release download v1.1.3 --repo $env:GITHUB_REPOSITORY --pattern '*.exe' --dir $old --clobber
  $oldSetup = Get-ChildItem $old -Filter '*Setup*.exe' | Select-Object -First 1
  Install $oldSetup.FullName | Out-Null
  Start-Process $oldInstalledExe; Start-Sleep 6           # 1.1.3 first run: saves settings, adds startup entry
  Note ('1.1.3 for comparison: ' + (Usage (OldAppProcs)[0]))
  # 1.1.3 is left running: it predates the exit signal, so setup has to stop it by its exact path
  Note "1.1.3 startup entry: $(OldRunValue)"
  $legacy = Get-ItemProperty $oldSettingsKey
  Note "1.1.3 settings: $($legacy.PluggedInHz)/$($legacy.BatteryHz) Hz, display $($legacy.Display)"
  Set-ItemProperty $oldSettingsKey PluggedInHz 61   # recognisable values to check the migration
  Set-ItemProperty $oldSettingsKey BatteryHz 59

  Check ((Install $setup) -eq 0) 'upgrade over a running 1.1.3: exit code 0'
  OldAppGone 'upgrade from 1.1.3'
  Check ((RunValue) -eq "`"$installedExe`" --background") 'startup entry moved to PowerHz (tray-only)'
  Start-Process $installedExe -ArgumentList '--background'; Start-Sleep 6; StopApp
  $migrated = @(Get-ChildItem "$settingsKey\Displays" | ForEach-Object { Get-ItemProperty $_.PSPath } | Where-Object { $_.Managed -eq 1 })
  Check ($migrated.Count -eq 1 -and $migrated[0].PluggedInHz -eq 61 -and $migrated[0].BatteryHz -eq 59) `
        "1.1.3 rates carried over to the display it controlled ($($migrated.Count) switched display)"
  Check (-not (Test-Path $oldSettingsKey)) 'old settings moved to PowerHz (none left under the old name)'
  Uninstall
  Check (-not (Test-Path $settingsKey) -and -not (Test-Path $oldSettingsKey) -and $null -eq (RunValue)) 'uninstall after upgrade leaves nothing behind'
} catch {
  Check $false "upgrade test: $_"
}

# ------------------------------------------------------------------ 7. upgrade from the last 1.2.x release (Refresh Rate Switcher)
$prev = gh release list --repo $env:GITHUB_REPOSITORY --exclude-drafts --limit 20 --json tagName --jq '.[].tagName' |
        Where-Object { $_ -match '^v1\.2\.' -and $_ -ne "v$Version" } | Select-Object -First 1
Write-Host "`n== Upgrade from $prev (Refresh Rate Switcher)"
if ($prev) {
  try {
    $old2 = Join-Path $env:RUNNER_TEMP 'old2'
    New-Item -ItemType Directory -Force $old2 | Out-Null
    gh release download $prev --repo $env:GITHUB_REPOSITORY --pattern '*.exe' --dir $old2 --clobber
    $prevSetup = Get-ChildItem $old2 -Filter '*Setup*.exe' | Select-Object -First 1

    # a) running, starts with Windows, a recognisable choice in its settings
    Install $prevSetup.FullName | Out-Null
    Start-Process $oldInstalledExe -ArgumentList '--background'; Start-Sleep 6
    Set-ItemProperty $oldSettingsKey Notifications 0
    $savedBefore = @(Get-ChildItem "$oldSettingsKey\Displays").Count
    Check ((Install $setup) -eq 0) "upgrade over a running $prev`: exit code 0"
    OldAppGone "upgrade from $prev"
    Check ((RunValue) -eq "`"$installedExe`" --background") 'starts with Windows as before (now as PowerHz)'
    Start-Process $installedExe -ArgumentList '--background'; Start-Sleep 6
    Check ((AppProcs).Count -eq 1) 'PowerHz starts after the upgrade'
    StopApp
    Check ((Get-ItemProperty $settingsKey).Notifications -eq 0 -and @(Get-ChildItem "$settingsKey\Displays").Count -eq $savedBefore) `
          "settings moved to PowerHz ($savedBefore display(s), notifications still off)"
    Check (-not (Test-Path $oldSettingsKey)) 'no settings left under the old name'
    Uninstall

    # b) turned off in Task Manager → Startup apps: stays off after the upgrade
    Install $prevSetup.FullName | Out-Null
    if (-not (Test-Path $approvedKey)) { New-Item $approvedKey -Force | Out-Null }
    Set-ItemProperty $approvedKey RefreshRateSwitcher ([byte[]](3,0,0,0,0,0,0,0,0,0,0,0))
    Check ((Install $setup) -eq 0) "upgrade from $prev with startup turned off in Task Manager: exit code 0"
    Check ($null -eq (RunValue)) '…PowerHz doesn''t start with Windows either'
    OldAppGone "upgrade from $prev (startup off)"
    Uninstall
    Remove-Item $oldSettingsKey -Recurse -ErrorAction SilentlyContinue
  } catch { Check $false "upgrade from $prev`: $_" }
} else { Note 'no earlier 1.2.x release to upgrade from' }

# ------------------------------------------------------------------ 8. reinstall into a different folder while running
Write-Host "`n== Reinstall into a different folder while the app is running"
Install $setup | Out-Null
Start-Process $installedExe -ArgumentList '--background'; Start-Sleep 5
$otherDir = Join-Path $env:LOCALAPPDATA 'Programs\PowerHz Other Folder'
$p = Start-Process $setup -ArgumentList '/S', "/D=$otherDir" -PassThru; $p.WaitForExit(120000) | Out-Null
Check ($p.ExitCode -eq 0) 'install into another folder: exit code 0'
Check ((AppProcs).Count -eq 0) 'the copy running from the old folder was closed'
Check (Test-Path (Join-Path $otherDir $exeName)) 'installed in the new folder'
Check (-not (Test-Path $installDir)) 'old install folder removed'
Check ((RunValue) -eq "`"$(Join-Path $otherDir $exeName)`" --background") 'startup entry points at the new folder'
Start-Process (Join-Path $otherDir 'Uninstall.exe') -ArgumentList '/S' -Wait
for ($i = 0; $i -lt 60 -and (Test-Path $uninstKey); $i++) { Start-Sleep -Milliseconds 500 }
Start-Sleep 1
Check (-not (Test-Path $otherDir) -and -not (Test-Path $settingsKey) -and $null -eq (RunValue) -and -not (Test-Path $idKey)) 'uninstall from the new folder leaves nothing behind'

# ------------------------------------------------------------------ result
Check (-not (Test-Path $errorLog)) 'no errors logged by the app'
if (Test-Path $errorLog) { Get-Content $errorLog | Write-Host }
$summary | Set-Content (Join-Path $results 'install-tests.txt')

# Print the screenshots as base64 so they can be read from the log as well as the artifact
foreach ($img in Get-ChildItem $results -Filter *.png) {
  $b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($img.FullName))
  Write-Host "##IMG-BEGIN $($img.Name)"
  for ($i = 0; $i -lt $b64.Length; $i += 4000) { Write-Host ('##IMG ' + $b64.Substring($i, [Math]::Min(4000, $b64.Length - $i))) }
  Write-Host "##IMG-END"
}
Write-Host ''
if ($script:failures -gt 0) { Write-Host "$($script:failures) failure(s)"; exit 1 }
Write-Host 'All Windows tests passed'
