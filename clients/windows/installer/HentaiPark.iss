; HentaiPark Windows User-Mode Installer (Inno Setup 6)
; All paths and version metadata are injected via ISCC /D defines; no machine-local paths.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef AppArch
  #define AppArch "x64"
#endif
#ifndef SourceDir
  #error "SourceDir must be provided via /DSourceDir=..."
#endif
#ifndef OutputDir
  #error "OutputDir must be provided via /DOutputDir=..."
#endif
#ifndef OutputBaseFilename
  #error "OutputBaseFilename must be provided via /DOutputBaseFilename=..."
#endif

[Setup]
#ifdef R3Edition
AppId={{B0FDB225-4679-4738-9A9C-3A5F59A35027}
AppName=HentaiPark R3
AppVersion={#AppVersion}
AppVerName=HentaiPark R3.5.9 (v{#AppVersion})
AppPublisher=HentaiPark Contributors (local build)
AppPublisherURL=https://github.com/twobirdsfly/Hentai-Park
DefaultDirName={localappdata}\Programs\HentaiPark-R3
DefaultGroupName=HentaiPark R3
PrivilegesRequired=lowest
ShowLanguageDialog=no
MinVersion=10.0.19041
#define ShortcutName "HentaiPark R3"
#else
#define ShortcutName "HentaiPark"
AppId={{8E74A2B1-5C19-4F3A-9D82-6B01E4C92710}
AppName=HentaiPark
AppVersion={#AppVersion}
AppVerName=HentaiPark v{#AppVersion}
AppPublisher=HentaiPark Contributors
AppPublisherURL=https://github.com/drdon1234/Hentai-Park
AppSupportURL=https://github.com/drdon1234/Hentai-Park/issues
DefaultDirName={autopf}\HentaiPark
DefaultGroupName=HentaiPark
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
#endif
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
LicenseFile={#SourceDir}\assets\LICENSE
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
#ifdef R3Edition
CloseApplications=yes
CloseApplicationsFilter=HentaiPark.exe
#else
CloseApplications=yes
#endif
SetupIconFile={#SourceDir}\Branding\app.ico
UninstallDisplayIcon={app}\HentaiPark.exe
#if AppArch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

#ifdef R3Edition
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
#ifdef R3Edition
Source: "{#WebViewBootstrapper}"; DestName: "MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy noencryption
#endif
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#ShortcutName}"; Filename: "{app}\HentaiPark.exe"
Name: "{autodesktop}\{#ShortcutName}"; Filename: "{app}\HentaiPark.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\HentaiPark.exe"; Description: "{cm:LaunchProgram,HentaiPark}"; Flags: nowait postinstall skipifsilent

#ifdef R3Edition
[CustomMessages]
english.RuntimePrompt=Microsoft Edge WebView2 Runtime is required for browsing and sign-in. Download and install it from Microsoft now?
chinesesimplified.RuntimePrompt=浏览和登录需要 Microsoft Edge WebView2 运行时。现在从微软下载并安装吗？
english.RuntimeRequired=Please install Microsoft Edge WebView2 Runtime and retry. https://developer.microsoft.com/microsoft-edge/webview2/
chinesesimplified.RuntimeRequired=请安装 Microsoft Edge WebView2 运行时后重试。https://developer.microsoft.com/microsoft-edge/webview2/
english.SeparateFolder=Please select a separate empty folder. Your existing installation and data will be preserved.
chinesesimplified.SeparateFolder=请选择单独的空文件夹，以保留原安装和数据。

[Code]
function RuntimeInstalled: Boolean;
var
  Version: String;
  Key: String;
begin
  Key := 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  Result := (RegQueryStringValue(HKLM32, Key, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0')) or
            (RegQueryStringValue(HKCU, Key, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\portable.flag')) or
     (FileExists(ExpandConstant('{app}\HentaiPark.exe')) and not FileExists(ExpandConstant('{app}\r3.flag'))) then
  begin
    Result := CustomMessage('SeparateFolder');
    Exit;
  end;
  if RuntimeInstalled then Exit;
  Result := CustomMessage('RuntimeRequired');
  if WizardSilent then Exit;
  if MsgBox(CustomMessage('RuntimePrompt'), mbConfirmation, MB_YESNO) <> IDYES then Exit;
  ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
  if Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '',
          SW_HIDE, ewWaitUntilTerminated, Code) and RuntimeInstalled then
    Result := '';
end;
#endif
