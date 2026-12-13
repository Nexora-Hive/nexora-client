Unicode true
SetCompressor /SOLID lzma
SetCompressorDictSize 64

!define APP_NAME "Nexora Hub"
!define APP_VERSION "8.2.0-stage3.rc3+2026121301"
!define APP_VERSION_SHORT "8.2.0"
!define APP_STAGE "Stage 3 RC3"
!define APP_BUILD "2026121301"
!define APP_PUBLISHER "Nexora"
!define APP_EXE "Nexora Hub.exe"
!define APP_DIR "Nexora Hub"

Name "${APP_NAME}"
OutFile "NexoraHub-Setup-8.2.0-stage3-rc3-b2026121301.exe"
InstallDir "$LOCALAPPDATA\Programs\${APP_DIR}"
InstallDirRegKey HKCU "Software\Nexora\Nexora Hub" "InstallDir"
RequestExecutionLevel user
BrandingText "${APP_NAME} ${APP_VERSION_SHORT} · ${APP_STAGE} · Build ${APP_BUILD}"
Icon "assets\icon.ico"
UninstallIcon "assets\icon.ico"
VIProductVersion "8.2.0.3"
VIAddVersionKey "ProductName" "${APP_NAME}"
VIAddVersionKey "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey "FileDescription" "${APP_NAME} Setup"
VIAddVersionKey "FileVersion" "8.2.0.3"
VIAddVersionKey "ProductVersion" "${APP_VERSION_SHORT} · ${APP_STAGE} · Build ${APP_BUILD}"
VIAddVersionKey "LegalCopyright" "Nexora"

Page directory
Page instfiles
UninstPage uninstConfirm
UninstPage instfiles

Section "Nexora Hub" SecMain
  SetOutPath "$INSTDIR"
  File /r "dist\Nexora Hub-win32-x64\*.*"

  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateDirectory "$SMPROGRAMS\Nexora Hub"
  CreateShortcut "$SMPROGRAMS\Nexora Hub\Nexora Hub.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0
  CreateShortcut "$DESKTOP\Nexora Hub.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0

  WriteRegStr HKCU "Software\Nexora\Nexora Hub" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nexora Hub" "DisplayName" "${APP_NAME}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nexora Hub" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nexora Hub" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nexora Hub" "DisplayIcon" "$INSTDIR\${APP_EXE}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nexora Hub" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nexora Hub" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nexora Hub" "NoRepair" 1

  ExecShell "" "$INSTDIR\${APP_EXE}"
SectionEnd

Section "Uninstall"
  Delete "$DESKTOP\Nexora Hub.lnk"
  Delete "$SMPROGRAMS\Nexora Hub\Nexora Hub.lnk"
  RMDir "$SMPROGRAMS\Nexora Hub"

  RMDir /r "$INSTDIR\locales"
  RMDir /r "$INSTDIR\resources"
  Delete "$INSTDIR\*.*"
  RMDir "$INSTDIR"

  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nexora Hub"
  DeleteRegKey HKCU "Software\Nexora\Nexora Hub"
  DeleteRegKey /ifempty HKCU "Software\Nexora"
SectionEnd
