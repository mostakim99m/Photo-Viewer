; Photo Viewer installer (for the current user; no administrator rights needed)
Unicode true
SetCompressor /SOLID lzma
!include "MUI2.nsh"

!define APP      "Photo Viewer"
!ifndef VERSION
  !define VERSION "2.2"  ; the GitHub workflow passes /DVERSION from the VERSION file
!endif
!define EXE      "PhotoViewer.exe"
!define KEY      "PhotoViewer"
!define UNKEY    "Software\Microsoft\Windows\CurrentVersion\Uninstall\PhotoViewer"
; the Inno Setup installer of 2.1 and earlier: removed first, so there is one Photo Viewer
!define OLDKEY   "Software\Microsoft\Windows\CurrentVersion\Uninstall\{FBDBFEB8-E5DE-4E33-B839-482FB7452E52}_is1"

Name "${APP}"
OutFile "..\dist\PhotoViewerSetup-${VERSION}.exe"
InstallDir "$LOCALAPPDATA\Programs\Photo Viewer"
InstallDirRegKey HKCU "${UNKEY}" "InstallLocation"
RequestExecutionLevel user
BrandingText "${APP} ${VERSION}"

!ifndef VIVERSION
  !define VIVERSION "${VERSION}.0.0"  ; four parts, as Windows wants them
!endif
VIProductVersion "${VIVERSION}"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "FileDescription" "${APP} Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Developed by Mostakim Alam"
VIAddVersionKey "CompanyName" "Mostakim Alam"

!define MUI_ICON   "..\PhotoViewer\Assets\AppIcon.ico"
!define MUI_UNICON "..\PhotoViewer\Assets\AppIcon.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Open Photo Viewer now"
!define MUI_FINISHPAGE_SHOWREADME ""
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Create a desktop shortcut"
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION DesktopShortcut

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

; "Open with" and Settings > Apps > Default apps. Windows doesn't let installers make themselves the default;
; the user picks Photo Viewer there (or via Open with > Always).
!macro Assoc EXT
  WriteRegStr HKCU "Software\Classes\${EXT}\OpenWithProgids" "${KEY}.Image" ""
  WriteRegStr HKCU "Software\Classes\Applications\${EXE}\SupportedTypes" "${EXT}" ""
  WriteRegStr HKCU "Software\${KEY}\Capabilities\FileAssociations" "${EXT}" "${KEY}.Image"
!macroend
!macro Unassoc EXT
  DeleteRegValue HKCU "Software\Classes\${EXT}\OpenWithProgids" "${KEY}.Image"
!macroend

; runs an old Inno Setup uninstaller ($0: its quoted path) quietly and waits until it is done
Function RemoveOld
  StrCpy $1 $0 "" 1
  StrCpy $1 $1 -1
  IfFileExists "$1" 0 done
  ExecShellWait "" "$1" "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART"
  StrCpy $2 0
  wait:   ; the Inno uninstaller hands over to a copy of itself; wait until it has removed itself
    IfFileExists "$1" 0 done
    IntOp $2 $2 + 1
    IntCmp $2 40 done
    Sleep 500
    Goto wait
  done:
FunctionEnd

Section "Install"
  nsExec::Exec 'taskkill /F /IM ${EXE}'
  ReadRegStr $0 HKCU "${OLDKEY}" "UninstallString"
  StrCmp $0 "" +2
    Call RemoveOld
  ReadRegStr $0 HKLM "${OLDKEY}" "UninstallString"   ; installed for all users: Windows asks for permission
  StrCmp $0 "" +2
    Call RemoveOld

  SetOutPath "$INSTDIR"
  File "..\out\${EXE}"
  File "..\out\PhotoViewer.exe.config"
  WriteUninstaller "$INSTDIR\Uninstall Photo Viewer.exe"
  CreateShortCut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${EXE}"

  WriteRegStr HKCU "Software\Classes\${KEY}.Image" "" "Photo"
  WriteRegStr HKCU "Software\Classes\${KEY}.Image\DefaultIcon" "" "$INSTDIR\${EXE},0"
  WriteRegStr HKCU "Software\Classes\${KEY}.Image\shell\open\command" "" '"$INSTDIR\${EXE}" "%1"'
  WriteRegStr HKCU "Software\Classes\Applications\${EXE}" "FriendlyAppName" "${APP}"
  WriteRegStr HKCU "Software\Classes\Applications\${EXE}\shell\open\command" "" '"$INSTDIR\${EXE}" "%1"'
  WriteRegStr HKCU "Software\${KEY}\Capabilities" "ApplicationName" "${APP}"
  WriteRegStr HKCU "Software\${KEY}\Capabilities" "ApplicationDescription" "${APP} by Mostakim Alam"
  WriteRegStr HKCU "Software\${KEY}\Capabilities" "ApplicationIcon" "$INSTDIR\${EXE},0"
  WriteRegStr HKCU "Software\RegisteredApplications" "${APP}" "Software\${KEY}\Capabilities"
  !insertmacro Assoc ".jpg"
  !insertmacro Assoc ".jpeg"
  !insertmacro Assoc ".jpe"
  !insertmacro Assoc ".jfif"
  !insertmacro Assoc ".png"
  !insertmacro Assoc ".bmp"
  !insertmacro Assoc ".gif"
  !insertmacro Assoc ".tif"
  !insertmacro Assoc ".tiff"
  !insertmacro Assoc ".webp"
  !insertmacro Assoc ".heic"
  !insertmacro Assoc ".heif"
  !insertmacro Assoc ".avif"
  !insertmacro Assoc ".ico"
  !insertmacro Assoc ".jxr"
  !insertmacro Assoc ".dng"
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'   ; SHCNE_ASSOCCHANGED

  WriteRegStr HKCU "${UNKEY}" "DisplayName" "${APP}"
  WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNKEY}" "Publisher" "Mostakim Alam"
  WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\${EXE}"
  WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall Photo Viewer.exe"'
  WriteRegDWORD HKCU "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNKEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  nsExec::Exec 'taskkill /F /IM ${EXE}'
  !insertmacro Unassoc ".jpg"
  !insertmacro Unassoc ".jpeg"
  !insertmacro Unassoc ".jpe"
  !insertmacro Unassoc ".jfif"
  !insertmacro Unassoc ".png"
  !insertmacro Unassoc ".bmp"
  !insertmacro Unassoc ".gif"
  !insertmacro Unassoc ".tif"
  !insertmacro Unassoc ".tiff"
  !insertmacro Unassoc ".webp"
  !insertmacro Unassoc ".heic"
  !insertmacro Unassoc ".heif"
  !insertmacro Unassoc ".avif"
  !insertmacro Unassoc ".ico"
  !insertmacro Unassoc ".jxr"
  !insertmacro Unassoc ".dng"
  DeleteRegKey HKCU "Software\Classes\${KEY}.Image"
  DeleteRegKey HKCU "Software\Classes\Applications\${EXE}"
  DeleteRegKey HKCU "Software\${KEY}\Capabilities"
  DeleteRegValue HKCU "Software\RegisteredApplications" "${APP}"
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKCU "${UNKEY}"
SectionEnd

; ticked on the last page
Function DesktopShortcut
  CreateShortCut "$DESKTOP\${APP}.lnk" "$INSTDIR\${EXE}"
FunctionEnd
