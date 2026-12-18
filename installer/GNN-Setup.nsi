; 星火启动器 GNN 0.0.7 NSIS 安装脚本
; 功能：可选安装位置、界面语言（简体中文 / English，默认跟随系统）、可选桌面快捷方式；
;       安装时按所选语言写入 gnncfg\config.json 的 Language 字段，供启动器按语言显示单语协议。
Unicode True
SetCompressor /SOLID lzma

!define PRODUCT_NAME "星火启动器 GNN"
!define PRODUCT_VERSION "0.0.7"
!define PRODUCT_PUBLISHER "GNN"
!define PRODUCT_EXE "GNN.exe"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\GNNLauncher"
!define DIST_DIR "..\release\dist-0.0.7-win-x64-20261218"
!define SIGN_SCRIPT "${__FILEDIR__}\sign.ps1"

; 编译期内置卸载器时同步做代码签名（生成的 uninstall.exe 也带有效签名）
!uninstfinalize 'pwsh -NoProfile -ExecutionPolicy Bypass -File "${SIGN_SCRIPT}" "%1"'

Name "${PRODUCT_NAME} ${PRODUCT_VERSION}"
OutFile "..\release\星火启动器-0.0.7-win-x64-Setup-20261218.exe"
InstallDir "$LOCALAPPDATA\Programs\GNN"
RequestExecutionLevel user

!include "MUI2.nsh"
!include "FileFunc.nsh"
!include "LogicLib.nsh"

!define MUI_ICON "..\src\GNN.App\assets\spark.ico"
!define MUI_UNICON "..\src\GNN.App\assets\spark.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${PRODUCT_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "$(LaunchAppText)"
!define MUI_FINISHPAGE_RUN_NOTCHECKED

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; 语言列表（顺序与 MUI_LANGDLL 默认匹配有关：简体中文在前）
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "English"

LangString LaunchAppText ${LANG_SIMPCHINESE} "立即运行 ${PRODUCT_NAME}"
LangString LaunchAppText ${LANG_ENGLISH} "Launch ${PRODUCT_NAME} now"
LangString SecMain ${LANG_SIMPCHINESE} "星火启动器 GNN 核心文件（必需）"
LangString SecMain ${LANG_ENGLISH} "GNN Spark Launcher core files (required)"
LangString SecDesktop ${LANG_SIMPCHINESE} "创建桌面快捷方式"
LangString SecDesktop ${LANG_ENGLISH} "Create desktop shortcut"
LangString UninstallConfirm ${LANG_SIMPCHINESE} "确定要卸载 $(^Name) 吗？$\r$\n用户配置目录 gnncfg（登录状态与设置）会保留。"
LangString UninstallConfirm ${LANG_ENGLISH} "Are you sure you want to uninstall $(^Name)?$\r$\nYour user data in gnncfg (sign-in and settings) will be kept."

; 进入安装界面后弹出语言选择：NSIS 按系统默认语言自动预选（简体中文系统=简体中文，其他=English）
Function .onInit
  ; 支持命令行指定安装语言：Setup.exe /LANG=2052 或 /LANG=1033（静默安装时同样生效）
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/LANG=" $R1
  ${IfNot} ${Errors}
    ${If} $R1 == 1033
      StrCpy $LANGUAGE 1033
    ${ElseIf} $R1 == 2052
      StrCpy $LANGUAGE 2052
    ${EndIf}
  ${EndIf}
  !insertmacro MUI_LANGDLL_DISPLAY
FunctionEnd

Function un.onInit
  !insertmacro MUI_UNGETLANGUAGE
  MessageBox MB_YESNO|MB_ICONQUESTION "$(UninstallConfirm)" IDYES +2
  Abort
FunctionEnd

Section "$(SecMain)" SecMain
  SectionIn RO
  SetOutPath "$INSTDIR"
  File "${DIST_DIR}\${PRODUCT_EXE}"
  File "${DIST_DIR}\README-分发说明.txt"
  SetOutPath "$INSTDIR\assets"
  File "${DIST_DIR}\assets\versions.json"
  File "${DIST_DIR}\assets\sponsor.json"
  SetOutPath "$INSTDIR\rules"
  File "${DIST_DIR}\rules\crash-rules.json"
  SetOutPath "$INSTDIR\certs"
  File "${DIST_DIR}\certs\GNN-CodeSigning-Public.cer"
  SetOutPath "$INSTDIR"

  ; 预置协议语言配置（不覆盖已有配置，保留用户登录与设置）
  CreateDirectory "$INSTDIR\gnncfg"
  IfFileExists "$INSTDIR\gnncfg\config.json" cfg_done
    FileOpen $0 "$INSTDIR\gnncfg\config.json" w
    ${If} $LANGUAGE == ${LANG_ENGLISH}
      FileWrite $0 '{"Language":"en-US"}'
    ${Else}
      FileWrite $0 '{"Language":"zh-CN"}'
    ${EndIf}
    FileClose $0
  cfg_done:

  WriteUninstaller "$INSTDIR\uninstall.exe"

  ; 开始菜单快捷方式
  CreateDirectory "$SMPROGRAMS\星火启动器 GNN"
  CreateShortcut "$SMPROGRAMS\星火启动器 GNN\星火启动器 GNN.lnk" "$INSTDIR\${PRODUCT_EXE}" "" "$INSTDIR\${PRODUCT_EXE}" 0
  CreateShortcut "$SMPROGRAMS\星火启动器 GNN\卸载 星火启动器 GNN.lnk" "$INSTDIR\uninstall.exe"

  ; 卸载信息写入当前用户注册表
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "${PRODUCT_NAME}"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${PRODUCT_VERSION}"
  WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "${PRODUCT_PUBLISHER}"
  WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\${PRODUCT_EXE}"
  WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1
  ${If} $LANGUAGE == ${LANG_ENGLISH}
    WriteRegDWORD HKCU "${UNINST_KEY}" "Language" 1033
  ${Else}
    WriteRegDWORD HKCU "${UNINST_KEY}" "Language" 2052
  ${EndIf}
SectionEnd

Section /o "$(SecDesktop)" SecDesktop
  CreateShortcut "$DESKTOP\星火启动器 GNN.lnk" "$INSTDIR\${PRODUCT_EXE}" "" "$INSTDIR\${PRODUCT_EXE}" 0
SectionEnd

Function .onInstSuccess
FunctionEnd

Section "Uninstall"
  Delete "$DESKTOP\星火启动器 GNN.lnk"
  Delete "$SMPROGRAMS\星火启动器 GNN\星火启动器 GNN.lnk"
  Delete "$SMPROGRAMS\星火启动器 GNN\卸载 星火启动器 GNN.lnk"
  RMDir "$SMPROGRAMS\星火启动器 GNN"

  Delete "$INSTDIR\${PRODUCT_EXE}"
  Delete "$INSTDIR\README-分发说明.txt"
  Delete "$INSTDIR\assets\versions.json"
  Delete "$INSTDIR\assets\sponsor.json"
  RMDir "$INSTDIR\assets"
  Delete "$INSTDIR\rules\crash-rules.json"
  RMDir "$INSTDIR\rules"
  Delete "$INSTDIR\certs\GNN-CodeSigning-Public.cer"
  RMDir "$INSTDIR\certs"
  Delete "$INSTDIR\uninstall.exe"
  ; 保留 gnncfg 用户数据；目录非空时 RMDir 不会删除
  RMDir "$INSTDIR\gnncfg"
  RMDir "$INSTDIR"

  DeleteRegKey HKCU "${UNINST_KEY}"
SectionEnd