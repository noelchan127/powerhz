; PowerHz (formerly Refresh Rate Switcher) – per-user installer (no admin rights needed)
; Copyright (C) 2026 Noel Chan
; SPDX-License-Identifier: GPL-3.0-or-later
;
; Build: makensis installer.nsi   (expects the built app in bin\Release\net48, or set /DBINDIR=path)
;
; Silent install:   PowerHz-Setup-x.y.z.exe /S              (starts with Windows)
;                   PowerHz-Setup-x.y.z.exe /S /NOSTARTUP   (doesn't)
;
; Installing over Refresh Rate Switcher (this app's name up to 1.2.4) replaces it: the old copy is
; closed and removed, its startup choice is kept, and the app moves its settings on first start.

Unicode true
!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "Win\COM.nsh"
!include "Win\Propkey.nsh"

!define APPNAME   "PowerHz"
!define APPID     "PowerHz"
!define EXENAME   "PowerHz.exe"
!define VERSION   "1.3.0"
!define PUBLISHER "Noel Chan"
!define NOTIFYID  "NoelChan.PowerHz"   ; the same as AppInfo.NotificationId
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APPID}"
!define RUNKEY    "Software\Microsoft\Windows\CurrentVersion\Run"
!define APPROVEDKEY "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"   ; Windows' Startup apps on/off switch
; The same app under its old name (up to 1.2.4)
!define OLDNAME    "Refresh Rate Switcher"
!define OLDID      "RefreshRateSwitcher"
!define OLDEXE     "RefreshRateSwitcher.exe"
!define OLDUNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${OLDID}"
!ifndef BINDIR
  !define BINDIR "bin\Release\net48"
!endif

Var StartWithWindows   ; 1 = add the startup entry
Var OptionsCheckbox
Var OldDir             ; where an earlier version was installed
Var LegacyDir          ; where Refresh Rate Switcher (the old name) is installed, if it is
Var StopEvent          ; StopApp: exit signal, single-instance mutex and exe of the copy to close
Var StopMutex
Var StopName           ; the app's name in the "still running" message
Var LegacyRun          ; Refresh Rate Switcher's startup entry (also found for a copy that was never installed)
Var StopExe

Name "${APPNAME}"
OutFile "out\PowerHz-Setup-${VERSION}.exe"
InstallDir "$LOCALAPPDATA\Programs\${APPNAME}"
InstallDirRegKey HKCU "${UNINSTKEY}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma
ManifestDPIAware true

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName"     "${APPNAME}"
VIAddVersionKey "FileDescription" "${APPNAME} Setup"
VIAddVersionKey "FileVersion"     "${VERSION}"
VIAddVersionKey "ProductVersion"  "${VERSION}"
VIAddVersionKey "CompanyName"     "${PUBLISHER}"
VIAddVersionKey "LegalCopyright"  "Copyright (C) 2026 ${PUBLISHER} - GPL-3.0-or-later"

!define MUI_ICON   "app.ico"
!define MUI_UNICON "app.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXENAME}"
!define MUI_FINISHPAGE_RUN_TEXT "Start ${APPNAME} now"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
Page custom OptionsPage OptionsPageLeave
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

; Sets $StartWithWindows to 0 if the startup entry NAME is missing, or turned off in Task Manager →
; Startup apps (stored as 12 bytes; an odd first byte means off)
!macro ReadStartupChoice NAME
  ReadRegStr $1 HKCU "${RUNKEY}" "${NAME}"
  ${If} $1 == ""
    StrCpy $StartWithWindows 0
  ${Else}
    System::Alloc 16
    Pop $2
    System::Call 'advapi32::RegGetValueW(p 0x80000001, w "${APPROVEDKEY}", w "${NAME}", i 0x08, p 0, p r2, *i 16) i .r3'   ; HKCU, binary only
    ${If} $3 = 0
      System::Call '*$2(&i1 .r4)'
      IntOp $4 $4 & 1
      ${If} $4 = 1
        StrCpy $StartWithWindows 0
      ${EndIf}
    ${EndIf}
    System::Free $2
  ${EndIf}
!macroend

Function .onInit
  ; Default: start with Windows. When upgrading, keep whatever the user chose before.
  StrCpy $StartWithWindows 1
  ReadRegStr $0 HKCU "${UNINSTKEY}" "InstallLocation"
  StrCpy $OldDir $0

  ; Refresh Rate Switcher (the old name): found by its Installed-apps entry, or in its default folder
  ReadRegStr $LegacyDir HKCU "${OLDUNINSTKEY}" "InstallLocation"
  ${If} $LegacyDir == ""
  ${AndIf} ${FileExists} "$LOCALAPPDATA\Programs\${OLDNAME}\${OLDEXE}"
    StrCpy $LegacyDir "$LOCALAPPDATA\Programs\${OLDNAME}"
  ${EndIf}

  ReadRegStr $LegacyRun HKCU "${RUNKEY}" "${OLDID}"

  ${If} $OldDir != ""
    !insertmacro ReadStartupChoice "${APPID}"
  ${ElseIf} $LegacyDir != ""
  ${OrIf} $LegacyRun != ""
    !insertmacro ReadStartupChoice "${OLDID}"   ; keep the choice made for the old version
  ${EndIf}
  ; Command-line overrides (mainly for silent installs)
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/NOSTARTUP" $R1
  ${IfNot} ${Errors}
    StrCpy $StartWithWindows 0
  ${EndIf}
  ClearErrors
  ${GetOptions} $R0 "/STARTUP" $R1
  ${IfNot} ${Errors}
    StrCpy $StartWithWindows 1
  ${EndIf}
FunctionEnd

Function OptionsPage
  !insertmacro MUI_HEADER_TEXT "Options" "Choose how ${APPNAME} starts."
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateCheckbox} 0 0 100% 12u "&Start ${APPNAME} automatically when I sign in to Windows"
  Pop $OptionsCheckbox
  ${If} $StartWithWindows == 1
    ${NSD_Check} $OptionsCheckbox
  ${EndIf}
  ${NSD_CreateLabel} 12u 16u -12u 36u "Recommended. The app sits in the system tray and switches the refresh rate when you plug in or unplug the charger. You can change this later in the app's settings."
  Pop $0
  nsDialogs::Show
FunctionEnd

Function OptionsPageLeave
  ${NSD_GetState} $OptionsCheckbox $0
  ${If} $0 == ${BST_CHECKED}
    StrCpy $StartWithWindows 1
  ${Else}
    StrCpy $StartWithWindows 0
  ${EndIf}
FunctionEnd

; ---------------------------------------------------------------- closing a running copy
; Other programs that happen to use the same file name are never touched.
;  1. Ask any running copy to exit (1.2.2+ listens for this signal, wherever it was installed) and wait.
;  2. If the installed exe is still in use (1.2.1 or older, or the app is stuck): stop only the process
;     running from that exact path.
;  3. Still in use: ask the user to close it (Retry / Cancel), or fail a silent install with exit code 2.
!define EXITEVENT "Local\PowerHz_Exit"                 ; must match TrayApp.ExitEventName
!define APPMUTEX  "Local\PowerHz_SingleInstance"       ; must match AppInfo.MutexName
!define OLDEXITEVENT "Local\RefreshRateSwitcher_Exit"            ; the same, under the old name
!define OLDAPPMUTEX  "Local\RefreshRateSwitcher_SingleInstance"

; $R9 = 1 if $StopExe exists and can't be opened for writing (i.e. it's running)
!macro ExeInUse
  StrCpy $R9 0
  ${If} ${FileExists} $StopExe
    ClearErrors
    FileOpen $R8 $StopExe a
    ${If} ${Errors}
      StrCpy $R9 1
    ${Else}
      FileClose $R8
    ${EndIf}
  ${EndIf}
!macroend

; Wait up to 5 seconds for the installed exe to be free
!macro WaitExeFree
  StrCpy $R7 0
  ${Do}
    !insertmacro ExeInUse
    ${If} $R9 == 0
    ${OrIf} $R7 >= 50
      ${Break}
    ${EndIf}
    Sleep 100
    IntOp $R7 $R7 + 1
  ${Loop}
!macroend

; Wait up to 5 seconds for the running copy to finish exiting (it holds this mutex while it runs)
!macro WaitAppExited
  StrCpy $R7 0
  ${Do}
    System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, t "$StopMutex") p .R6'   ; SYNCHRONIZE
    ${If} $R6 P= 0
      ${Break}
    ${EndIf}
    System::Call 'kernel32::CloseHandle(p R6)'
    ${If} $R7 >= 50
      ${Break}
    ${EndIf}
    Sleep 100
    IntOp $R7 $R7 + 1
  ${Loop}
!macroend

; Closes the copy described by $StopEvent, $StopMutex and $StopExe (set by StopApp / StopLegacyApp)
!macro StopAppFunction UN
Function ${UN}StopCopy
  System::Call 'kernel32::OpenEventW(i 0x0002, i 0, t "$StopEvent") p .R6'   ; EVENT_MODIFY_STATE
  ${If} $R6 P<> 0
    System::Call 'kernel32::SetEvent(p R6)'
    System::Call 'kernel32::CloseHandle(p R6)'
    !insertmacro WaitAppExited
  ${EndIf}

  !insertmacro WaitExeFree
  ${If} $R9 == 1
    ; The path goes through an environment variable so no quoting can break the command
    System::Call 'kernel32::SetEnvironmentVariableW(t "POWERHZ_STOP_EXE", t "$StopExe")'
    StrCpy $R5 "$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe"   ; 64-bit PowerShell from this 32-bit setup
    ${IfNot} ${FileExists} $R5
      StrCpy $R5 "$SYSDIR\WindowsPowerShell\v1.0\powershell.exe"
    ${EndIf}
    ; Only needed for 1.2.1 and older. A process of the same user needs no -Force, and an inline command needs no execution-policy change
    nsExec::Exec `"$R5" -NoProfile -NonInteractive -Command "Get-CimInstance Win32_Process | Where-Object { $$_.ExecutablePath -eq $$env:POWERHZ_STOP_EXE } | ForEach-Object { Stop-Process -Id $$_.ProcessId }"`
    Pop $R4
    !insertmacro WaitExeFree
  ${EndIf}

  ${DoWhile} $R9 == 1
    ${If} ${Silent}
      SetErrorLevel 2
      DetailPrint "$StopName is still running and couldn't be closed."
      Abort
    ${EndIf}
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$StopName is still running.$\r$\n$\r$\nClose it from its tray icon (right-click, then Exit), then click Retry." IDRETRY +2
      Abort
    !insertmacro WaitExeFree
  ${Loop}
FunctionEnd

Function ${UN}StopApp
  StrCpy $StopName "${APPNAME}"
  StrCpy $StopEvent "${EXITEVENT}"
  StrCpy $StopMutex "${APPMUTEX}"
  ; Usually the copy that runs is in the install folder. When upgrading into another folder, the old
  ; folder's copy is checked too (a copy in either one is closed).
  StrCpy $StopExe "$INSTDIR\${EXENAME}"
  Call ${UN}StopCopy
  ${If} $OldDir != ""
  ${AndIf} $OldDir != $INSTDIR
    StrCpy $StopExe "$OldDir\${EXENAME}"
    Call ${UN}StopCopy
  ${EndIf}
FunctionEnd
!macroend
!insertmacro StopAppFunction ""
!insertmacro StopAppFunction "un."

; Refresh Rate Switcher (the old name) in $LegacyDir: close it and remove it. Its settings are left
; in place: PowerHz moves them to its own key the first time it starts.
Function RemoveLegacyApp
  StrCpy $StopName "${OLDNAME}"
  StrCpy $StopEvent "${OLDEXITEVENT}"
  StrCpy $StopMutex "${OLDAPPMUTEX}"
  ${If} $LegacyDir == ""
    ; Not installed, but a copy run from elsewhere may start with Windows: close it and remove that
    ; entry, so the two apps don't both switch rates. Its files aren't ours to delete.
    ${If} $LegacyRun == ""
      Return
    ${EndIf}
    StrCpy $StopExe ""
    StrCpy $R0 $LegacyRun 1
    ${If} $R0 == '"'                     ; "C:\path\RefreshRateSwitcher.exe" --background
      StrCpy $R1 1
      ${Do}
        StrCpy $R0 $LegacyRun 1 $R1
        ${If} $R0 == '"'
        ${OrIf} $R0 == ""
          ${ExitDo}
        ${EndIf}
        IntOp $R1 $R1 + 1
      ${Loop}
      IntOp $R1 $R1 - 1
      StrCpy $StopExe $LegacyRun $R1 1
    ${EndIf}
    Call StopCopy
    DeleteRegValue HKCU "${RUNKEY}" "${OLDID}"
    DeleteRegValue HKCU "${APPROVEDKEY}" "${OLDID}"
    DetailPrint "Removed the startup entry of ${OLDNAME} (now called ${APPNAME})."
    Return
  ${EndIf}
  StrCpy $StopExe "$LegacyDir\${OLDEXE}"
  Call StopCopy

  Delete "$LegacyDir\${OLDEXE}"
  Delete "$LegacyDir\${OLDEXE}.config"
  Delete "$LegacyDir\app.ico"
  Delete "$LegacyDir\LICENSE.txt"
  Delete "$LegacyDir\Uninstall.exe"
  RMDir  "$LegacyDir"   ; only if nothing else is in it
  Delete "$SMPROGRAMS\${OLDNAME}.lnk"
  DeleteRegValue HKCU "${RUNKEY}" "${OLDID}"
  DeleteRegValue HKCU "${APPROVEDKEY}" "${OLDID}"
  DeleteRegKey   HKCU "${OLDUNINSTKEY}"
  DetailPrint "Replaced ${OLDNAME} (now called ${APPNAME})."
FunctionEnd

; Gives the shortcut the same identity as the running app, so Windows shows one taskbar button for both when it's
; pinned. If any step fails the shortcut simply stays without it.
!macro ShortcutAppId LNK ID
  Push $0
  Push $1
  Push $2
  Push $3
  Push $4
  Push $5
  !insertmacro ComHlpr_CreateInProcInstance ${CLSID_ShellLink} ${IID_IShellLink} r0 ""
  ${If} $0 P<> 0
    ${IUnknown::QueryInterface} $0 '("${IID_IPersistFile}",.r1)'
    ${If} $1 P<> 0
      StrCpy $2 0
      ${IPersistFile::Load} $1 '("${LNK}",${STGM_READWRITE}).r3'
      ${If} $3 = 0   ; not opened: saving would replace the shortcut with an empty one
        ${IUnknown::QueryInterface} $0 '("${IID_IPropertyStore}",.r2)'
      ${EndIf}
      ${If} $2 P<> 0
        System::Call 'oleaut32::SysAllocString(w "${ID}")p.r3'
        System::Call '*${SYSSTRUCT_PROPERTYKEY}(${PKEY_AppUserModel_ID})p.r4'
        System::Call '*${SYSSTRUCT_PROPVARIANT}(${VT_BSTR},,&i4 $3)p.r5'   ; setup is 32-bit
        ${IPropertyStore::SetValue} $2 '($4,$5)'
        System::Free $4
        System::Free $5
        System::Call 'oleaut32::SysFreeString(p r3)'
        ${IPropertyStore::Commit} $2 ""
        ${IUnknown::Release} $2 ""
        ${IPersistFile::Save} $1 '("${LNK}",1)'
      ${EndIf}
      ${IUnknown::Release} $1 ""
    ${EndIf}
    ${IUnknown::Release} $0 ""
  ${EndIf}
  Pop $5
  Pop $4
  Pop $3
  Pop $2
  Pop $1
  Pop $0
!macroend

Section "Install"
  Call StopApp
  Call RemoveLegacyApp

  SetOutPath "$INSTDIR"
  File "${BINDIR}\${EXENAME}"
  File "${BINDIR}\${EXENAME}.config"
  File "/oname=LICENSE.txt" "LICENSE"
  File "app.ico"   ; the small icon on notifications: Windows wants it as a file (see NotificationIdentity)

  WriteUninstaller "$INSTDIR\Uninstall.exe"

  ; Start with Windows (per-user Run key). --background = tray only, no window at sign-in.
  ; Like the app's own setting: an old "off" in Task Manager → Startup apps would keep it off, so clear it
  ${If} $StartWithWindows == 1
    WriteRegStr HKCU "${RUNKEY}" "${APPID}" '"$INSTDIR\${EXENAME}" --background'
  ${Else}
    DeleteRegValue HKCU "${RUNKEY}" "${APPID}"
  ${EndIf}
  DeleteRegValue HKCU "${APPROVEDKEY}" "${APPID}"

  ; Start Menu shortcut (per-user Start Menu)
  CreateShortcut "$SMPROGRAMS\${APPNAME}.lnk" "$INSTDIR\${EXENAME}" "" "$INSTDIR\${EXENAME}" 0
  !insertmacro ShortcutAppId "$SMPROGRAMS\${APPNAME}.lnk" "${NOTIFYID}"

  ; Settings → Apps → Installed apps entry
  WriteRegStr   HKCU "${UNINSTKEY}" "DisplayName"     "${APPNAME}"
  WriteRegStr   HKCU "${UNINSTKEY}" "DisplayVersion"  "${VERSION}"
  WriteRegStr   HKCU "${UNINSTKEY}" "Publisher"       "${PUBLISHER}"
  WriteRegStr   HKCU "${UNINSTKEY}" "DisplayIcon"     "$INSTDIR\${EXENAME},0"
  WriteRegStr   HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr   HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr   HKCU "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "EstimatedSize" 360

  ; Installed to a different folder this time: remove the old copy's files (only ours, and the folder if empty)
  ${If} $OldDir != ""
  ${AndIf} $OldDir != $INSTDIR
  ${AndIf} ${FileExists} "$OldDir\${EXENAME}"
    Delete "$OldDir\${EXENAME}"
    Delete "$OldDir\${EXENAME}.config"
    Delete "$OldDir\app.ico"
    Delete "$OldDir\LICENSE.txt"
    Delete "$OldDir\Uninstall.exe"
    RMDir  "$OldDir"
  ${EndIf}

  ; A silent install doesn't start the app: a script waiting for setup to finish would otherwise wait
  ; for the app too (it runs until sign-out). It starts at the next sign-in, or from the Start Menu.
SectionEnd

Section "Uninstall"
  Call un.StopApp

  Delete "$SMPROGRAMS\${APPNAME}.lnk"
  Delete "$INSTDIR\${EXENAME}"
  Delete "$INSTDIR\${EXENAME}.config"
  Delete "$INSTDIR\app.ico"
  Delete "$INSTDIR\LICENSE.txt"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir  "$INSTDIR"

  ; Startup entry, settings and the Installed-apps entry
  DeleteRegValue HKCU "${RUNKEY}" "${APPID}"
  DeleteRegValue HKCU "${APPROVEDKEY}" "${APPID}"
  DeleteRegKey   HKCU "Software\${APPID}"
  DeleteRegKey   HKCU "Software\Classes\AppUserModelId\${NOTIFYID}"
  DeleteRegKey   HKCU "Software\${OLDID}"   ; settings under the old name, if they were never moved
  DeleteRegKey   HKCU "${UNINSTKEY}"
SectionEnd
