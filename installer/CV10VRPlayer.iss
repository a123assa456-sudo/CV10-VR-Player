#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\app"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{B7F4D92A-6E1C-4C3B-9F2E-8A4C7D5E1B09}
AppName=CV10 VR Player
AppVersion={#MyAppVersion}
AppVerName=CV10 VR Player {#MyAppVersion}
AppPublisher=CV10 VR Player
DefaultDirName={autopf}\CV10 VR Player
DefaultGroupName=CV10 VR Player
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename=CV10_VR_Player_Setup_{#MyAppVersion}
SetupIconFile=CV10Player.ico
UninstallDisplayIcon={app}\CV10Hub.exe
Compression=zip/5
SolidCompression=no
CloseApplications=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes

[Languages]
Name: "chinesesimp"; MessagesFile: "ChineseSimplified.isl"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\CV10 VR Player"; Filename: "{app}\CV10Hub.exe"
Name: "{group}\直接启动播放器"; Filename: "{app}\CV10Player.exe"
Name: "{group}\修复华为 VR Glass 驱动环境"; Filename: "{app}\CV10Hub.exe"; Parameters: "--install-system-drivers"
Name: "{group}\卸载 CV10 VR Player"; Filename: "{uninstallexe}"
Name: "{autodesktop}\CV10 VR Player"; Filename: "{app}\CV10Hub.exe"; Comment: "CV10 VR 启动器（华为 VR Glass 连接与应用中心）"

[Run]
Filename: "{app}\CV10Hub.exe"; Parameters: "--setup-env --silent"; StatusMsg: "正在配置华为 VR Glass 与 SteamVR 驱动环境..."; Flags: runhidden waituntilterminated
Filename: "{app}\RegisterNoloHome.exe"; Parameters: "--install --silent"; StatusMsg: "正在注册到 SteamVR 应用列表..."; Flags: runhidden waituntilterminated
Filename: "{app}\CV10Hub.exe"; Description: "立即打开 CV10 VR 启动器"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\CV10Hub.exe"; Parameters: "--uninstall-driver --silent"; RunOnceId: "UnregisterHuaweiDriver"; Flags: runhidden waituntilterminated
Filename: "{app}\RegisterNoloHome.exe"; Parameters: "--uninstall --silent"; RunOnceId: "UnregisterNoloHome"; Flags: runhidden waituntilterminated

[UninstallDelete]
Type: files; Name: "{app}\cv10_vr_player.vrmanifest"
