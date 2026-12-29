; PC Doctor kurulum sihirbazı (NSIS 3, Unicode)
; Derleme: makensis -DVERSION=1.0.0 -DSOURCE=<yayın klasörü> -DOUTFILE=<çıktı.exe> -DFILES=<dosya listesi.nsh> PC-Doctor.nsi
Unicode true
ManifestDPIAware true
SetCompressor /SOLID /FINAL lzma
SetCompressorDictSize 64

!include MUI2.nsh
!include x64.nsh
!include WinVer.nsh
!include FileFunc.nsh
!include "${FILES}"   ; build betiği üretir: InstallFiles ve RemoveFiles makroları

!define APP "PC Doctor"
!define EXE "PCDoctor.exe"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\PCDoctor"

Name "${APP}"
OutFile "${OUTFILE}"
InstallDir "$PROGRAMFILES64\${APP}"
InstallDirRegKey HKLM "Software\${APP}" "InstallDir"
RequestExecutionLevel admin
BrandingText "PC Doctor ${VERSION} · Furkan Baykal"
ShowInstDetails nevershow
ShowUninstDetails nevershow

VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1055 "ProductName" "${APP}"
VIAddVersionKey /LANG=1055 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1055 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1055 "FileDescription" "PC Doctor Kurulumu"
VIAddVersionKey /LANG=1055 "CompanyName" "Furkan Baykal"
VIAddVersionKey /LANG=1055 "LegalCopyright" "© 2026 Furkan Baykal. Tüm hakları saklıdır."

!define MUI_ICON "..\src\PcDoctor.App\Assets\pcdoctor.ico"
!define MUI_UNICON "..\src\PcDoctor.App\Assets\pcdoctor.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "welcome.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "welcome.bmp"
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "header.bmp"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "PC Doctor kurulumuna hoş geldin"
!define MUI_WELCOMEPAGE_TEXT "Bu sihirbaz PC Doctor ${VERSION} sürümünü bilgisayarına kurar.$\r$\n$\r$\nUygulama bilgisayarını izler, sorunları açıklar ve bakımı güvenle yapmana yardım eder. Ek bir program (.NET gibi) kurman gerekmez.$\r$\n$\r$\nDevam etmek için İleri'ye bas."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "PC Doctor'u şimdi aç"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchApp

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "license.txt"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_COMPONENTS
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Turkish"

; Uygulama açıkken dosyalar değiştirilemez; tekil çalışma kilidinden (mutex) anlaşılır.
!macro WaitForClose un
Function ${un}WaitForClose
  retry:
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "PCDoctor.TekOrnek") p .r0'
  StrCmp $0 0 done
  System::Call 'kernel32::CloseHandle(p r0)'
  IfSilent 0 +3
    SetErrorLevel 3
    Abort
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "PC Doctor şu an açık. Saatin yanındaki simgeye sağ tıklayıp Çıkış'ı seç, sonra Yeniden Dene'ye bas." IDRETRY retry
  Abort
  done:
FunctionEnd
!macroend
!insertmacro WaitForClose ""
!insertmacro WaitForClose "un."

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "PC Doctor yalnızca 64 bit Windows'ta çalışır." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "PC Doctor için Windows 10 ya da Windows 11 gerekir." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext all
FunctionEnd

Function un.onInit
  SetRegView 64
  SetShellVarContext all
FunctionEnd

; Kurulum yönetici olarak çalışır; uygulama ise normal yetkiyle açılmalı. Gezgin üzerinden başlatmak bunu sağlar.
Function LaunchApp
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE}"'
FunctionEnd

Section "PC Doctor (zorunlu)" SecMain
  SectionIn RO
  Call WaitForClose
  !insertmacro InstallFiles
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Kaldir.exe"
  CreateShortCut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0 SW_SHOWNORMAL "" "Bilgisayar sağlığı ve bakım"
  WriteRegStr HKLM "Software\${APP}" "InstallDir" "$INSTDIR"
  WriteRegStr HKLM "${UNKEY}" "DisplayName" "${APP}"
  WriteRegStr HKLM "${UNKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNKEY}" "Publisher" "Furkan Baykal"
  WriteRegStr HKLM "${UNKEY}" "DisplayIcon" "$INSTDIR\${EXE}"
  WriteRegStr HKLM "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNKEY}" "UninstallString" '"$INSTDIR\Kaldir.exe"'
  WriteRegStr HKLM "${UNKEY}" "QuietUninstallString" '"$INSTDIR\Kaldir.exe" /S'
  WriteRegDWORD HKLM "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNKEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKLM "${UNKEY}" "EstimatedSize" "$0"
SectionEnd

Section "Masaüstü kısayolu" SecDesktop
  CreateShortCut "$DESKTOP\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} "Uygulama dosyaları ve Başlat menüsü kısayolu."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Masaüstüne PC Doctor simgesi ekler."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Section "un.PC Doctor (zorunlu)"
  SectionIn RO
  Call un.WaitForClose
  ; Yalnızca kurulumun yazdığı dosyalar silinir; klasöre sonradan konan başka dosyalara dokunulmaz.
  !insertmacro RemoveFiles
  Delete "$INSTDIR\Kaldir.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  DeleteRegKey HKLM "${UNKEY}"
  DeleteRegKey HKLM "Software\${APP}"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${APP}"
SectionEnd

Section /o "un.Ayarlar, geçmiş ve karantina"
  SetShellVarContext current
  RMDir /r "$LOCALAPPDATA\${APP}"
  SetShellVarContext all
SectionEnd
