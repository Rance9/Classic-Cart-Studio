; Inno Setup script — Classic Cart Studio for Windows (per-user install, no administrator rights).
;   ISCC.exe /DAppVersion=0.13.0 /DEdition=offline|x64|arm64 /DSourceDir=..\..\build\dist\ClassicCartStudioBackend /DOutDir=..\..\build\release
;            /DWorkbenchDir=..\..\build\workbench-host /DPrereqDir=..\..\build\prereqs\<edition> installer.iss
; One script, three Setups with the same Classic Cart Studio: Edition=offline (ClassicCartStudio-Setup-<version>.exe, one file for x64 and
; Arm64 Windows carrying Microsoft's large prerequisite installers too), x64 (ClassicCartStudio-Setup-<version>-x64.exe, Intel/AMD Windows)
; and arm64 (ClassicCartStudio-Setup-<version>-arm64.exe, Windows on Arm), the last two carrying only Microsoft's small download installers.
; On Windows on Arm, Classic Cart Studio itself runs as an x64 program (Windows' x64 emulation); the Workbench installed there is its Arm64 build.
; The frozen backend tree (SourceDir) also carries ClassicCartStudio.exe and the WebView2 assemblies, copied there by the release workflow. The wizard's
; pictures (tools/publish/make_installer_art.py) and the setup's icon come from the repository, relative to this script, like the legal files.
; Needs Inno Setup 6.7.0 or later (the dark style's hidebevels, WizardBackColor and WizardBackImageFile).
; Stable technical identifiers are kept on purpose (upgrade compatibility with the earlier "companion" releases): AppId and the install
; folder; the program folder, the backend executable and the data folder carry the product name since 0.3.2.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\build\dist\ClassicCartStudioBackend"
#endif
#ifndef OutDir
  #define OutDir "..\..\build\release"
#endif
#ifndef Edition
  #define Edition "offline"
#endif
#if Edition != "offline" && Edition != "x64" && Edition != "arm64"
  #error Edition must be offline, x64 or arm64
#endif
; Microsoft's installers this edition carries and their record (tools/publish/setup_prereqs.py --setup <edition> writes this folder); each
; file's SHA-256 is fixed into the Setup here, and Setup starts a file only when it still has that SHA-256
#ifndef PrereqDir
  #define PrereqDir "..\..\build\prereqs\" + Edition
#endif
#define PrereqAbs (Pos(":", PrereqDir) > 0 ? PrereqDir : AddBackslash(SourcePath) + PrereqDir)
#if Edition == "offline"
  #define Wv2X64 "MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
  #define Wv2Arm64 "MicrosoftEdgeWebView2RuntimeInstallerARM64.exe"
  #define Wv2X64Sha GetSHA256OfFile(AddBackslash(PrereqAbs) + Wv2X64)
  #define Wv2Arm64Sha GetSHA256OfFile(AddBackslash(PrereqAbs) + Wv2Arm64)
  #define NetFx "NDP48-x86-x64-AllOS-ENU.exe"
  #define NetFxArm "NDP481-x86-x64-AllOS-ENU.exe"
#else
  #define Wv2Boot "MicrosoftEdgeWebview2Setup.exe"
  #define Wv2BootSha GetSHA256OfFile(AddBackslash(PrereqAbs) + Wv2Boot)
  #if Edition == "x64"
    #define NetFx "ndp48-web.exe"
  #else
    #define NetFxArm "NDP481-Web.exe"
  #endif
#endif
#ifdef NetFx
  #define NetFxSha GetSHA256OfFile(AddBackslash(PrereqAbs) + NetFx)
#endif
#ifdef NetFxArm
  #define NetFxArmSha GetSHA256OfFile(AddBackslash(PrereqAbs) + NetFxArm)
#endif
; A test build only (ISCC /DArchTest): the Setup also starts on an x64 computer, so the paths of Windows on Arm can be run there with the
; simulated system facts below; the Arm64 edition then also carries the x64 Workbench for its check. Its file name ends in -archtest and
; the release workflow never builds it.
#ifdef ArchTest
  #define ArchTestSuffix "-archtest"
#else
  #define ArchTestSuffix ""
#endif
; CCS Console Workbench's single-file program for x64 and Arm64 Windows (x64\ and arm64\, tools/console-backup/native-host/build_host.sh), byte
; for byte the files its own release publishes: Setup installs the one for this computer as {app}\workbench\CCS-Console-Workbench.exe, and
; Classic Cart Studio starts it there as its own program (tools/desktop/ClassicCartStudio/WorkbenchLauncher.cs)
#ifndef WorkbenchDir
  #define WorkbenchDir "..\..\build\workbench-host"
#endif
#define WorkbenchExe "CCS-Console-Workbench.exe"
; while any of these exists, Setup and the uninstaller change nothing (InitializeSetup, PrepareToInstall, InitializeUninstall): the installed
; Workbench window, any window of the Workbench file installed here (tools/console-backup/ccs-backup-utility/InstalledLaunch.cs) and the
; console lock every console task holds, whichever program runs it
; (tools/console-backup/CcsBackup/Engine/ConsoleLock.cs). Nothing is ever closed or ended to replace a file while a console task runs.
#define WorkbenchMutexes "Local\CCS.ConsoleWorkbench.Installed,Local\CCS.ConsoleWorkbench.InstalledFile,Local\CCS.ConsoleOperation"
#define AppName "Classic Cart Studio"
#define AppExe "ClassicCartStudio.exe"
#define BackendExe "ClassicCartStudioBackend.exe"
; held by every Classic Cart Studio window, whatever its data folder (tools/desktop/ClassicCartStudio/Program.cs MutexName)
#define StudioMutex "Local\ClassicCartStudio.Main"
#define AppPublisher "Rance9 LLC"
#define AppURL "https://classiccartstudio.com/"
#define RepoURL "https://github.com/Rance9/Classic-Cart-Studio"
#if Ver < EncodeVer(6, 7, 0)
  #error Inno Setup 6.7.0 or later is required (WizardStyle dark with hidebevels, WizardBackColor, WizardBackImageFile)
#endif

[Setup]
#ifdef CCS_SIGN
; A signed release (tools/publish/signing.py iscc-args defines the "ccs" SignTool on ISCC's command line): Inno Setup signs the uninstaller,
; its own temporary copies and the setup itself, in that order. An unsigned build has no SignTool and says so in its release information.
SignTool=ccs
SignedUninstaller=yes
#endif
AppId={{7E4C1C3A-6B0C-4B59-9F3D-2A1D5C0E9B11}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#RepoURL}/issues
AppUpdatesURL={#RepoURL}/releases
DefaultDirName={localappdata}\Programs\ClassicCartStudio
DisableDirPage=yes
DisableProgramGroupPage=yes
; per-user only: always the non-administrative install mode, with no install-mode dialog and no /ALLUSERS override
; (PrivilegesRequiredOverridesAllowed is left at its default, none); program files, shortcuts and registrations are all per user
PrivilegesRequired=lowest
OutputDir={#OutDir}
#if Edition == "offline"
OutputBaseFilename=ClassicCartStudio-Setup-{#AppVersion}{#ArchTestSuffix}
#else
OutputBaseFilename=ClassicCartStudio-Setup-{#AppVersion}-{#Edition}{#ArchTestSuffix}
#endif
SetupIconFile=..\publish\assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
; the look: dark, the title bar included, no bevel lines; the Welcome and Finished pages' picture, the CCS mark at
; the top right of every other page and the background, each at six display scalings (Setup picks the one that fits)
WizardStyle=modern dark includetitlebar hidebevels
WizardSizePercent=110
WizardImageFile=..\publish\assets\installer\wizard-panel-100.png,..\publish\assets\installer\wizard-panel-125.png,..\publish\assets\installer\wizard-panel-150.png,..\publish\assets\installer\wizard-panel-175.png,..\publish\assets\installer\wizard-panel-200.png,..\publish\assets\installer\wizard-panel-250.png
WizardSmallImageFile=..\publish\assets\installer\wizard-wordmark-100.png,..\publish\assets\installer\wizard-wordmark-125.png,..\publish\assets\installer\wizard-wordmark-150.png,..\publish\assets\installer\wizard-wordmark-175.png,..\publish\assets\installer\wizard-wordmark-200.png,..\publish\assets\installer\wizard-wordmark-250.png
WizardBackImageFile=..\publish\assets\installer\wizard-back-100.png,..\publish\assets\installer\wizard-back-125.png,..\publish\assets\installer\wizard-back-150.png,..\publish\assets\installer\wizard-back-175.png,..\publish\assets\installer\wizard-back-200.png,..\publish\assets\installer\wizard-back-250.png
WizardBackColor=#151220
ShowLanguageDialog=no
DisableReadyPage=yes
DisableWelcomePage=no
; Windows on Arm: Classic Cart Studio runs there as an x64 program, which needs Windows 11's x64 emulation (Windows 10 on Arm emulates
; x86 only), and the Arm64 Workbench needs .NET Framework 4.8.1, whose native Arm64 runtime Microsoft makes for Windows 11 only. So the
; Arm64 and offline Setups refuse an Arm PC with an earlier Windows than Windows 11 (build 22000) in InitializeSetup.
#if Edition == "offline"
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
#elif Edition == "x64"
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
#else
  #ifdef ArchTest
ArchitecturesAllowed=x64os or arm64
ArchitecturesInstallIn64BitMode=x64os or arm64
  #else
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
  #endif
; Windows 11 is required by InitializeSetup (ArmWindowsTooOld), which says so in its own words
MinVersion=10.0.17763
#endif
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=no
UsePreviousGroup=no
ChangesAssociations=yes
VersionInfoVersion={#AppVersion}
#if Edition == "offline"
VersionInfoDescription={#AppName} installer (complete, offline, x64 and Arm64 Windows)
#elif Edition == "x64"
VersionInfoDescription={#AppName} installer (x64 Windows)
#else
VersionInfoDescription={#AppName} installer (Arm64 Windows)
#endif
VersionInfoProductName={#AppName}

[Messages]
; every page in plain words (no technical terms anywhere in the installer)
SetupWindowTitle=Install %1
WelcomeLabel1=Welcome to Classic Cart Studio
WelcomeLabel2=Classic Cart Studio helps you choose your NES games, organize them into collections and put them on your NES Classic.%n%nIt installs just for you on this computer. Your games and collections stay on this computer.
ClickNext=Click Next to get started.
ExitSetupTitle=Stop Installing?
ExitSetupMessage=Classic Cart Studio is not installed yet. You can run this installer again anytime.%n%nStop now?
WizardSelectTasks=Shortcuts
SelectTasksDesc=Where would you like to find Classic Cart Studio?
SelectTasksLabel2=Classic Cart Studio will be in your Start menu. You can also put it on your desktop. Then click Install.
WizardPreparing=Getting Ready
PreparingDesc=Getting ready to install Classic Cart Studio.
ApplicationsFound=Classic Cart Studio is open. It needs to close so it can be updated.
ApplicationsFound2=Classic Cart Studio is open. It needs to close so it can be updated.
CloseApplications=&Close it for me (recommended)
DontCloseApplications=&Don't close it (restart the computer later to finish)
WizardInstalling=Installing
InstallingLabel=Please wait while Classic Cart Studio is installed. This can take a minute or two.
StatusClosingApplications=Closing Classic Cart Studio...
StatusCreateDirs=Getting ready...
StatusExtractFiles=Copying files...
StatusCreateIcons=Adding shortcuts...
StatusCreateIniEntries=Finishing up...
StatusCreateRegistryEntries=Finishing up...
StatusRegisterFiles=Finishing up...
StatusSavingUninstall=Finishing up...
StatusRunProgram=Finishing up...
StatusRestartingApplications=Starting Classic Cart Studio...
StatusRollback=Undoing changes...
FinishedHeadingLabel=Classic Cart Studio is ready
FinishedLabel=Classic Cart Studio is installed. You will find it in your Start menu.
FinishedLabelNoIcons=Classic Cart Studio is installed. You will find it in your Start menu.
ClickFinish=Click Finish to close this window.
UninstallAppFullTitle=Remove %1
ConfirmUninstall=Remove Classic Cart Studio from this computer?%n%nYour collections, games and backups are kept.
UninstallStatusLabel=Please wait while Classic Cart Studio is removed.
; Inno Setup shows WindowsVersionNotSupported (not OnlyOnTheseArchitectures) when this computer's processor is not one this Setup allows, so
; each edition's two messages say the same whole thing: which PCs it is for and which download fits the other kind
#if Edition == "x64"
  #define WrongPc "This installer is for 64-bit Windows 10 (version 1809 or later) or Windows 11 on Intel or AMD processors (x64). For Windows 11 on an Arm processor, download the Arm64 installer, or the complete offline installer, from classiccartstudio.com/app. Windows 10 on Arm is not supported."
#elif Edition == "arm64"
  #define WrongPc "This installer is for Windows 11 on Arm (Arm64). For a PC with an Intel or AMD processor, download the x64 installer, or the complete offline installer, from classiccartstudio.com/app. Windows 10 on Arm is not supported."
#else
  #define WrongPc "Classic Cart Studio needs 64-bit Windows 10 (version 1809 or later) or Windows 11 on an Intel or AMD processor, or Windows 11 on an Arm processor. Windows 10 on Arm is not supported."
#endif
OnlyOnTheseArchitectures={#WrongPc}
WindowsVersionNotSupported={#WrongPc}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
; checked unless the person unchecked it in an earlier installation
Name: "desktopicon"; Description: "Put Classic Cart Studio on my &desktop"

[Files]
; FIRST, the small files the pages need before anything is installed (extracted for them): with solid compression a file is reached only
; after everything before it is unpacked, so placed after the program they held the first page back for about 20 s.
; the wordmark at every display scale: the page header loads the one drawn for this display's scale (ShowWordmark)
Source: "..\publish\assets\installer\wizard-wordmark-*.png"; Flags: dontcopy
; the Installation Terms (tools/publish/legal_terms.py writes this copy from the one maintained source) and the licenses: shown by the
; Before You Install page (extracted for it, nothing installed yet) and installed beside the program, readable offline
Source: "..\publish\assets\legal\INSTALLATION-TERMS.txt"; DestName: "ccs-terms.txt"; Flags: dontcopy
Source: "..\..\LICENSE"; DestName: "ccs-license.txt"; Flags: dontcopy
Source: "..\..\THIRD_PARTY_NOTICES.md"; DestName: "ccs-notices.txt"; Flags: dontcopy
; what the optional usage reports collect (the setup's "What Is Sent?" and a copy beside the program)
Source: "..\publish\assets\legal\USAGE-REPORTS.txt"; DestName: "ccs-usage.txt"; Flags: dontcopy
Source: "..\publish\assets\legal\INSTALLATION-TERMS.txt"; DestDir: "{app}\legal"; Flags: ignoreversion
Source: "..\..\LICENSE"; DestDir: "{app}\legal"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}\legal"; DestName: "THIRD_PARTY_NOTICES.txt"; Flags: ignoreversion
Source: "..\publish\assets\legal\USAGE-REPORTS.txt"; DestDir: "{app}\legal"; Flags: ignoreversion
; .NET Framework 4.8 and the Microsoft Edge WebView2 Runtime (the Windows Components page): the app itself in its runtime-check mode (these
; few files are extracted for it) and Microsoft's installers this edition carries, stored as they are in their own part of this setup file
; (an ordinary installation never unpacks them). What this Setup carries is recorded in legal\setup-prereqs.json.
Source: "{#SourceDir}\{#AppExe}"; Flags: dontcopy
Source: "{#SourceDir}\{#AppExe}.config"; Flags: dontcopy
Source: "{#SourceDir}\Microsoft.Web.WebView2.Core.dll"; Flags: dontcopy
Source: "{#SourceDir}\Microsoft.Web.WebView2.Wpf.dll"; Flags: dontcopy
Source: "{#SourceDir}\WebView2Loader.dll"; Flags: dontcopy
; the Workbench this computer gets, for its own read-only check of what it needs (--host-info: Windows, .NET Framework, its runtime and its
; own file), before anything is installed; each in its own block so it is reached without unpacking the other (the installed copy below is
; the same stored file)
#if Edition == "offline" || Edition == "x64"
Source: "{#WorkbenchDir}\x64\{#WorkbenchExe}"; DestName: "ccs-workbench-check-x64.exe"; Flags: dontcopy solidbreak
#endif
#if Edition == "offline" || Edition == "arm64"
Source: "{#WorkbenchDir}\arm64\{#WorkbenchExe}"; DestName: "ccs-workbench-check-arm64.exe"; Flags: dontcopy solidbreak
#endif
#if Edition == "arm64" && defined(ArchTest)
Source: "{#WorkbenchDir}\x64\{#WorkbenchExe}"; DestName: "ccs-workbench-check-x64.exe"; Flags: dontcopy solidbreak
#endif
#if Edition == "offline"
Source: "{#PrereqAbs}\{#Wv2X64}"; Flags: dontcopy nocompression solidbreak
Source: "{#PrereqAbs}\{#Wv2Arm64}"; Flags: dontcopy nocompression
Source: "{#PrereqAbs}\{#NetFx}"; Flags: dontcopy nocompression
Source: "{#PrereqAbs}\{#NetFxArm}"; Flags: dontcopy nocompression
#else
Source: "{#PrereqAbs}\{#Wv2Boot}"; Flags: dontcopy solidbreak
  #ifdef NetFx
Source: "{#PrereqAbs}\{#NetFx}"; Flags: dontcopy
  #endif
  #ifdef NetFxArm
Source: "{#PrereqAbs}\{#NetFxArm}"; Flags: dontcopy
  #endif
#endif
Source: "{#PrereqAbs}\setup-prereqs.json"; DestDir: "{app}\legal"; Flags: ignoreversion solidbreak
; the program (SourceDir's workbench\ folder holds the x64 Workbench only for the release build's self-test: the one for this computer comes next)
Source: "{#SourceDir}\*"; Excludes: "\workbench\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; CCS Console Workbench, as its own release publishes it: the Arm64 program on Arm64 Windows, the x64 program everywhere else (the x64 and
; Arm64 Setups carry only their own; the offline Setup carries both)
#if Edition == "offline"
Source: "{#WorkbenchDir}\x64\{#WorkbenchExe}"; DestDir: "{app}\workbench"; Check: not IsArm64; Flags: ignoreversion
Source: "{#WorkbenchDir}\arm64\{#WorkbenchExe}"; DestDir: "{app}\workbench"; Check: IsArm64; Flags: ignoreversion
#elif Edition == "x64"
Source: "{#WorkbenchDir}\x64\{#WorkbenchExe}"; DestDir: "{app}\workbench"; Flags: ignoreversion
#else
Source: "{#WorkbenchDir}\arm64\{#WorkbenchExe}"; DestDir: "{app}\workbench"; Flags: ignoreversion
#endif

[Icons]
; one Start menu entry, no folder and no website shortcut
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\ClassicCartStudio.ico"; Comment: "Build and prepare your NES Classic game collection"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; classiccartstudio:// links (per user), the application's only link type: the website opens the application on a published collection (classiccartstudio://share/<id>), on
; a collection or a .ccs package it handed to this computer (handoff?offer=, package?offer=), or just brings it forward (open). The
; application validates every link and accepts identifiers only, never commands, paths or data.
Root: HKCU; Subkey: "Software\Classes\classiccartstudio"; ValueType: string; ValueName: ""; ValueData: "URL:Classic Cart Studio"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\classiccartstudio"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\classiccartstudio\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\classiccartstudio\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Flags: uninsdeletekey
; .ccs collection packages (per user). The file type shows the application's own icon (the icon resource of ClassicCartStudio.exe).
; The extension's default is set only when none exists, so a default the person chose is never overridden; Classic Cart Studio is
; always offered under Open With.
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection"; ValueType: string; ValueName: ""; ValueData: "Classic Cart Studio Collection"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection"; ValueType: string; ValueName: "FriendlyTypeName"; ValueData: "Classic Cart Studio Collection"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection\shell\open"; ValueType: string; ValueName: ""; ValueData: "Open with Classic Cart Studio"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\.ccs"; ValueType: string; ValueName: ""; ValueData: "ClassicCartStudio.Collection"; Flags: createvalueifdoesntexist
Root: HKCU; Subkey: "Software\Classes\.ccs"; ValueType: string; ValueName: "Content Type"; ValueData: "application/vnd.classiccartstudio.collection+zip"; Flags: createvalueifdoesntexist
Root: HKCU; Subkey: "Software\Classes\.ccs\OpenWithProgids"; ValueType: string; ValueName: "ClassicCartStudio.Collection"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".ccs"; ValueData: ""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start Classic Cart Studio now"; Flags: nowait postinstall skipifsilent
; an update the app started (Update Now): quiet, so it starts the app again itself
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: UpdateRunQuiet

[InstallDelete]
; the Start menu folder of earlier versions (app shortcut + website shortcut): replaced by the single entry above
Type: files; Name: "{userprograms}\Classic Cart Studio\Classic Cart Studio.lnk"
Type: files; Name: "{userprograms}\Classic Cart Studio\Classic Cart Studio website.url"
Type: dirifempty; Name: "{userprograms}\Classic Cart Studio"
; the bundled program files are replaced as a whole (0.5.0: the interface, library and artwork live here; files an earlier version
; carried must not linger). User data is not in {app}: it stays in %LOCALAPPDATA%\ClassicCartStudio.
Type: filesandordirs; Name: "{app}\_internal"
; the Workbench window and its libraries ran inside Classic Cart Studio until 0.11.3: those files beside the program are gone (the Workbench is
; its own program in workbench\ now)
Type: files; Name: "{app}\CcsBackupUi.dll"
Type: files; Name: "{app}\CcsBackup.dll"
Type: files; Name: "{app}\CcsConsole.dll"
Type: files; Name: "{app}\LibUsbDotNet.LibUsbDotNet.dll"
Type: files; Name: "{app}\ccs-par2.dll"

[UninstallDelete]
; program files only — the user's data (%LOCALAPPDATA%\ClassicCartStudio: imported games, personal games, collections, logs) is kept on purpose
Type: filesandordirs; Name: "{app}\_internal"

[Code]
// ---- Before You Install (the terms): after Welcome, before anything is installed. The full Installation Terms, the GNU GPL and the
// third-party notices are readable here (from the setup itself, offline) and can be saved; the agreement box starts unchecked and
// Continue stays unavailable until it is checked. Nothing is recorded or sent: no receipt is kept. A silent setup (/SILENT, /VERYSILENT)
// shows no pages, so no one agrees there: it installs without recording any agreement, and the same terms are installed in legal\
// ---- Optional usage and error reports: a separate page after the terms, its own choice (never part of the agreement). The box starts
// CHECKED, except where an opt-in rule applies ("deselected by default for EU and other nations requiring
// that"): it starts UNCHECKED when this computer's Windows region (its two-letter country) OR its time zone belongs to the EU, the EEA, the
// UK or Switzerland, or when the region cannot be read (UsageStartsChecked). Both are settings, not proof of where the person is; either one
// is enough, so most people there start unchecked even on a computer set up elsewhere. The person can change it on the page and anytime in
// the Studio menu. No network or location lookup, and never the display language. A choice already kept on this computer (usage-reporting.json in the app's data folder: an earlier setup or the
// Studio menu's Usage Reporting) is kept as it is: the page is skipped and nothing is written, so an upgrade, repair or reinstall never
// changes it, and an opt-out stays; any usage-reporting.json already there, even one the app would not accept, is never overwritten (no
// choice there means off, and the Studio menu can set it). The choice is written once the program files are in place, before the app can
// first start; Cancel writes nothing; a silent setup shows no page and writes nothing (no choice means off). The setup itself never sends anything.
// The data folder is %LOCALAPPDATA%\ClassicCartStudio (App.cs DataRoot and common.py _data_root); no other folder is moved or used.
const
  USAGE_SCHEMA = 'ccs-usage-choice/1';
  OBM_CHECKBOXES = 32759;   // TNewCheckListBox: its check width is a quarter of Windows' check-box bitmap
  // the space before every check box (its list's Offset) and between the box and its words, at 100 %: Inno Setup's own is 4 pixels at every
  // display scale, which left the words touching the box (at 200 % the box doubles and the space does not); CheckGap is it at this scale
  CHECK_GAP = 8;
  WORDMARK_W = 100; WORDMARK_H = 26;   // the wordmark's size at 100 % (tools/publish/make_installer_art.py draws it at every scale)
  HORIZON_PCT = 80;   // the background's glowing horizon line, in percent of the window's height (make_installer_art.py back()): no words reach it
  USAGE_LABEL = 'Send optional usage and diagnostic data (recommended)';
  // where the usage box starts unchecked: the EU, the EEA (Iceland, Liechtenstein, Norway), the UK and Switzerland, with their European
  // territories, by Windows region (ISO 3166 code) or by Windows time zone
  OPTIN_REGIONS = ',AT,BE,BG,HR,CY,CZ,DK,EE,FI,FR,DE,GR,HU,IE,IT,LV,LT,LU,MT,NL,PL,PT,RO,SK,SI,ES,SE,IS,LI,NO,GB,CH,GF,GP,MQ,RE,YT,MF,AX,GI,JE,GG,IM,';
  OPTIN_ZONES = ',GMT Standard Time,Greenwich Standard Time,W. Europe Standard Time,Central Europe Standard Time,Romance Standard Time,Central European Standard Time,GTB Standard Time,FLE Standard Time,Azores Standard Time,';
  AGREE_LABEL = 'I agree to the terms and understand the risks.';
var
  TermsPage: TWizardPage; TermsShow: TNewComboBox; TermsText: TNewMemo; TermsAgree: TNewCheckListBox; TermsSave: TNewButton;
  TermsFiles: array[0..2] of String; TermsNames: array[0..2] of String;
  UsagePage: TWizardPage; UsageBox: TNewCheckListBox; UsageStored: String;   // UsageStored: 'on' / 'off' kept on this computer, 'file' another file there, '' none
  LabelIndent: Integer;   // where a check box's own words start at this display's scale: text that belongs to a check box lines up with them
  CheckGap: Integer;      // CHECK_GAP at this display's scale (RoomyChecks)

type
  TWinBitmap = record bmType, bmWidth, bmHeight, bmWidthBytes: Longint; bmPlanes, bmBitsPixel: Word; bmBits: Longint; end;

function LoadBitmapW(Inst: Longint; Name: Longint): Longint; external 'LoadBitmapW@user32.dll stdcall';
function GetObjectW(Obj: Longint; Size: Integer; var Bm: TWinBitmap): Integer; external 'GetObjectW@gdi32.dll stdcall';
function DeleteObject(Obj: Longint): Boolean; external 'DeleteObject@gdi32.dll stdcall';
function GetUserDefaultGeoName(Buf: String; Count: Integer): Integer; external 'GetUserDefaultGeoName@kernel32.dll stdcall delayload';

function UsageStartsChecked: Boolean;   // checked, except by Windows region or time zone in OPTIN_REGIONS / OPTIN_ZONES, or an unreadable region
var Buf, Region, Zone: String; N: Integer;
begin
  Region := '';
  try
    Buf := StringOfChar(' ', 16); N := GetUserDefaultGeoName(Buf, 16);   // the count includes the closing null
    if N > 1 then Region := Uppercase(Copy(Buf, 1, N - 1));
  except
    Region := '';
  end;
  if not RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Control\TimeZoneInformation', 'TimeZoneKeyName', Zone) then Zone := '';
  Result := (Region <> '') and (Pos(',' + Region + ',', OPTIN_REGIONS) = 0) and ((Zone = '') or (Pos(',' + Zone + ',', OPTIN_ZONES) = 0));
end;

function CheckLabelIndent: Integer;   // as TNewCheckListBox places a check box's words in the lists here (WantTabs, Offset = CheckGap): the
var H: Longint; Bm: TWinBitmap;        // space, the box, the space again (29 px at 100 %, 57 at 200 %)
begin
  Result := ScaleX(13) + 2 * CheckGap;   // (only if Windows cannot say)
  H := LoadBitmapW(0, OBM_CHECKBOXES);
  if H <> 0 then begin
    if GetObjectW(H, 24, Bm) > 0 then Result := Bm.bmWidth div 4 + 2 * CheckGap;
    DeleteObject(H);
  end;
end;

procedure RoomyChecks(L: TNewCheckListBox);   // CheckGap before the box and between the box and its words, at this display's scale
begin
  L.Offset := CheckGap;
end;

function ReadUtf8(const Path: String): String;   // the copies are UTF-8 (the terms with a byte-order mark); lines end in CR LF for the box
var A: AnsiString;
begin
  Result := '';
  if LoadStringFromFile(Path, A) then begin
    Result := UTF8Decode(A);
    if (Length(Result) > 0) and (Ord(Result[1]) = $FEFF) then Delete(Result, 1, 1);
    StringChangeEx(Result, #13#10, #10, True); StringChangeEx(Result, #10, #13#10, True);
  end;
end;

procedure TermsShowChange(Sender: TObject);
begin
  TermsText.Text := ReadUtf8(ExpandConstant('{tmp}\') + TermsFiles[TermsShow.ItemIndex]);
  TermsText.SelStart := 0;
end;

procedure TermsSaveClick(Sender: TObject);
var F: String;
begin
  F := TermsNames[TermsShow.ItemIndex];
  if GetSaveFileName('Save a copy of ' + TermsShow.Text, F, ExpandConstant('{userdocs}'), 'Text files (*.txt)|*.txt|All files (*.*)|*.*', 'txt') then
    if not CopyFile(ExpandConstant('{tmp}\') + TermsFiles[TermsShow.ItemIndex], F, False) then
      MsgBox('The copy could not be saved there. Choose another folder.', mbError, MB_OK);
end;

procedure TermsAgreeClick(Sender: TObject);
begin
  WizardForm.NextButton.Enabled := TermsAgree.Checked[0];
end;

function UsageDataDir: String;   // the app's data folder
begin
  Result := ExpandConstant('{localappdata}\ClassicCartStudio');
end;

function UsageChoiceKept: String;   // 'on' or 'off' when usage-reporting.json holds a valid choice (as the app reads it), 'file' when it holds
var A: AnsiString; S: String;        // anything else (kept as it is, never overwritten), '' when there is none
begin
  Result := '';
  if not FileExists(UsageDataDir + '\usage-reporting.json') then Exit;
  Result := 'file';
  if LoadStringFromFile(UsageDataDir + '\usage-reporting.json', A) then begin
    S := UTF8Decode(A); StringChangeEx(S, ' ', '', True); StringChangeEx(S, #9, '', True); StringChangeEx(S, #13, '', True); StringChangeEx(S, #10, '', True);
    if Pos('"schema":"' + USAGE_SCHEMA + '"', S) > 0 then begin
      if (Pos('"choice":"on"', S) > 0) and (Pos('"choice":"off"', S) = 0) then Result := 'on'
      else if (Pos('"choice":"off"', S) > 0) and (Pos('"choice":"on"', S) = 0) then Result := 'off';
    end;
  end;
end;

function WrappedHeight(Parent: TWinControl; const S: String; W: Integer): Integer;   // how tall S is when wrapped to W in Parent's font
var T: TNewStaticText;
begin
  T := TNewStaticText.Create(Parent);
  try
    T.Visible := False; T.Parent := Parent; T.AutoSize := True; T.WordWrap := True; T.Width := W; T.Caption := S; Result := T.Height;
  finally
    T.Free;
  end;
end;

procedure FitCheckRow(L: TNewCheckListBox; const S: String);   // a one-box list exactly as tall as its words wrap at this display's scale
var H: Integer;
begin
  H := WrappedHeight(L.Parent, S, L.ClientWidth - LabelIndent - CheckGap);   // the list's own text width (its MeasureItem)
  L.MinItemHeight := H + ScaleY(6); L.Height := H + ScaleY(10);
end;

function SafeBottom(Surface: TWinControl): Integer;   // the lowest point words may reach on a page: a margin above the background's horizon line
var C: TControl; Y: Integer;
begin
  Y := 0; C := Surface;
  while C.Parent <> nil do begin Y := Y + C.Top; C := C.Parent; end;   // the page's top within the window
  Result := WizardForm.ClientHeight * HORIZON_PCT div 100 - ScaleY(10) - Y;
  if Result > Surface.Height then Result := Surface.Height;
end;

procedure ShowWordmark;   // the wordmark at the top right of every page after Welcome: the picture drawn for this display's scale, at its own size
var Img: TBitmapImage; W, H, Gap, Pct, I: Integer; F: String; Scales: array[0..5] of Integer;
begin
  Img := WizardForm.WizardSmallBitmapImage; W := ScaleX(WORDMARK_W); H := ScaleY(WORDMARK_H);
  Scales[0] := 100; Scales[1] := 125; Scales[2] := 150; Scales[3] := 175; Scales[4] := 200; Scales[5] := 250; Pct := 250;
  for I := 0 to 5 do
    if (WORDMARK_W * Scales[I] + 50) div 100 >= W then begin Pct := Scales[I]; Break; end;   // the smallest drawn at least this wide
  F := 'wizard-wordmark-' + IntToStr(Pct) + '.png'; ExtractTemporaryFile(F);
  Gap := WizardForm.MainPanel.ClientWidth - (Img.Left + Img.Width);   // Setup's own right margin for this picture, kept
  Img.Top := Img.Top + (Img.Height - H) div 2; Img.Width := W; Img.Height := H; Img.Left := WizardForm.MainPanel.ClientWidth - Gap - W;
  Img.Stretch := True; Img.PngImage.LoadFromFile(ExpandConstant('{tmp}\' + F));
  WizardForm.PageNameLabel.Width := Img.Left - WizardForm.PageNameLabel.Left - ScaleX(8);   // the page's title and subtitle end before it
  WizardForm.PageDescriptionLabel.Width := Img.Left - WizardForm.PageDescriptionLabel.Left - ScaleX(8);
end;

procedure UsageDetailsClick(Sender: TObject);   // "View Details": the bundled text, offline
var F: TSetupForm; M: TNewMemo; B: TNewButton;
begin
  F := CreateCustomForm(ScaleX(560), ScaleY(440), False, True);
  try
    F.Caption := 'Usage and Diagnostics: Details';
    F.ClientWidth := WizardForm.ClientWidth; F.ClientHeight := WizardForm.ClientHeight;
    F.Position := poDesigned; F.Left := WizardForm.Left + (WizardForm.Width - F.Width) div 2; F.Top := WizardForm.Top + (WizardForm.Height - F.Height) div 2;   // the setup's own size, over it (at 200% scaling the requested size came out about 2.5 times larger)
    B := TNewButton.Create(F); B.Parent := F; B.Caption := 'Close'; B.Width := ScaleX(90); B.Height := ScaleY(26);
    B.Left := F.ClientWidth - B.Width - ScaleX(12); B.Top := F.ClientHeight - B.Height - ScaleY(12); B.ModalResult := mrOk; B.Cancel := True; B.Default := True;
    M := TNewMemo.Create(F); M.Parent := F; M.Left := ScaleX(12); M.Top := ScaleY(12); M.Width := F.ClientWidth - ScaleX(24); M.Height := B.Top - ScaleY(24);
    M.ReadOnly := True; M.WordWrap := True; M.ScrollBars := ssVertical; M.Text := ReadUtf8(ExpandConstant('{tmp}\ccs-usage.txt'));
    F.ActiveControl := M; F.ShowModal;
  finally
    F.Free;
  end;
end;

procedure CreateUsagePage;
var Desc: TNewStaticText; More: TNewButton;
begin
  ExtractTemporaryFile('ccs-usage.txt'); UsageStored := UsageChoiceKept;
  UsagePage := CreateCustomPage(TermsPage.ID, 'Usage and Diagnostics', 'Choose whether to share usage and diagnostic data.');
  UsageBox := TNewCheckListBox.Create(UsagePage);
  UsageBox.Parent := UsagePage.Surface; UsageBox.Left := 0; UsageBox.Top := 0; UsageBox.Width := UsagePage.SurfaceWidth; UsageBox.Height := ScaleY(22);
  UsageBox.Flat := True; UsageBox.BorderStyle := bsNone; UsageBox.ParentColor := True; RoomyChecks(UsageBox);
  UsageBox.WantTabs := True;   // a plain check box on the page: no list background or selection bar on the dark style (as the terms' agreement)
  UsageBox.AddCheckBox(USAGE_LABEL, '', 0, UsageStartsChecked, True, False, False, nil);   // checked, or unchecked where opt-in applies (see above)
  FitCheckRow(UsageBox, USAGE_LABEL);   // as tall as its words wrap (a one-line row cut them off)
  Desc := TNewStaticText.Create(UsagePage);
  Desc.Parent := UsagePage.Surface; Desc.Left := LabelIndent; Desc.Top := UsageBox.Top + UsageBox.Height + ScaleY(6); Desc.Width := UsagePage.SurfaceWidth - LabelIndent; Desc.WordWrap := True; Desc.AutoSize := True;
  Desc.Caption := 'Help improve Classic Cart Studio''s performance and reliability. Reports contain no personal identifiers and are never used for advertising or marketing. You can change this setting at any time under Studio ' + #$2192 + ' Usage Reporting.';
  More := TNewButton.Create(UsagePage);
  More.Parent := UsagePage.Surface; More.Caption := '&View Details'; More.Width := ScaleX(150); More.Height := ScaleY(26);
  More.Left := LabelIndent; More.Top := Desc.Top + Desc.Height + ScaleY(14); More.OnClick := @UsageDetailsClick;
  UsageBox.TabOrder := 0; More.TabOrder := 1;
end;

// ---- Windows components from Microsoft that Classic Cart Studio needs: .NET Framework (the app's window and the Workbench run on it) and
// the Microsoft Edge WebView2 Runtime (the app shows its interface with it). Both are shared parts of Windows, free from Microsoft;
// removing Classic Cart Studio never removes them. Which .NET Framework depends on the computer:
//   Intel or AMD (x64) Windows 10 version 1809 or later, or Windows 11: .NET Framework 4.8 (release 528040).
//   Windows 11 on Arm: .NET Framework 4.8.1 (release 533320), the first with a native Arm64 runtime, which the Arm64 Workbench installed
//     there needs (tools/console-backup/native-host/src/host_main.c). It is part of Windows from Windows 11 version 22H2; on the first
//     Windows 11 (build 22000) Microsoft's 4.8.1 installer adds it (its Arm64 package, KB5011048, applies to that build only). Windows 10 on
//     Arm cannot run Classic Cart Studio (no x64 emulation, no native 4.8.1): the Setups refuse it before anything else (InitializeSetup).
// The three Setups install the same Classic Cart Studio and differ only in how they add these:
//   offline (one file for x64 and Arm64 Windows): carries Microsoft's WebView2 Evergreen Standalone installers (x64 and ARM64), the .NET
//            Framework 4.8 offline installer (x64) and the .NET Framework 4.8.1 offline installer (Windows 11 on Arm), so it never downloads;
//   x64      carries Microsoft's WebView2 Evergreen Bootstrapper and .NET Framework 4.8 web installer (a few MB together), which download
//            the large part from Microsoft only on a computer that lacks it;
//   arm64    carries the WebView2 Bootstrapper and the .NET Framework 4.8.1 web installer, likewise.
// Each carried file is Microsoft's own, unmodified, recorded in legal\setup-prereqs.json (tools/publish/setup_prereqs.py keeps a file
// only with a valid, timestamped Microsoft signature), and its SHA-256 is fixed into this Setup when it is built: a copy that does not
// match is never started. What a person sees, on the Windows Components page after the usage page, and only when something is missing
// or not working (otherwise the page is skipped): each component's state; Install for Me (Microsoft's installer, silently for WebView2;
// for .NET Windows asks for an administrator's permission and Microsoft's installer shows its own progress); the official Microsoft page
// (or Windows Update, where .NET Framework 4.8.1 is part of Windows) to install it themselves; and Continue, which checks this computer
// again. A problem (no internet, a proxy or secure-connection failure, the answer No at Windows' permission prompt, a copy that does not
// match, an installer that stops) is said in plain words with Try Again. When Microsoft's installer needs Windows to restart, nothing of
// Classic Cart Studio is installed yet: Restart Now restarts Windows after the person agrees, once this installer is set to open again by
// itself afterwards (once, through the current user's RunOnce; when that cannot be set, Windows is not restarted and the page says what
// to do instead).
// .NET Framework is ready only when Windows records the needed release AND the Workbench this computer gets says, in its own read-only
// check (--host-info: Windows, the release, the runtime this process can load, its own file), that it can start. The WebView2 check runs
// the app itself in its runtime-check mode (Runtime.cs: Microsoft's discovery, else a verified Microsoft Runtime folder, and a real start
// of the Runtime). A silent setup shows no page: it adds a missing WebView2 Runtime by itself, and stops (and logs why) when .NET Framework
// is missing or not working or a restart is needed. Every check and Microsoft's exit codes are kept in the data folder's
// logs\setup-prerequisites.json.
// Test hooks (each can only make Setup stricter or stop it; none changes which files are installed or started):
//   CCS_SETUP_SIMULATE_NETFX_RELEASE=<n> takes the lower of n and the real .NET release value;
//   CCS_HOST_SIMULATE_FILE=<file>, the Workbench's own simulation file (host_main.c), read here too: netfx_release=<n> as above,
//     os=<major>.<minor>.<build> takes Windows' build as the lower of that and the real one, rules=arm64 applies Windows on Arm's (higher)
//     requirements (the offline Setup and the Arm64 Setup only); the Workbench started for its check reads the same file;
//   CCS_RUNTIME_CHECK_SIMULATE (Runtime.cs); CCS_SETUP_SIMULATE_PREREQ_MISMATCH=1 treats every carried installer as not matching;
//   CCS_SETUP_SIMULATE_RESTART=1 treats a .NET installer that ran as one that needs a restart;
//   CCS_SETUP_SIMULATE_RUNONCE=write-fails | readback-differs: the resume entry is taken as not written, or as read back different;
//   CCS_SETUP_SIMULATE_SHUTDOWN=fails: Windows is taken to have refused the restart (shutdown.exe is not started).
const
  NETFX48_RELEASE = 528040; NETFX481_RELEASE = 533320;
  NETFX48_PAGE = 'https://dotnet.microsoft.com/download/dotnet-framework/net48';
  NETFX481_PAGE = 'https://dotnet.microsoft.com/download/dotnet-framework/net481';
  WEBVIEW2_PAGE = 'https://developer.microsoft.com/microsoft-edge/webview2/';
  WINDOWS_UPDATE = 'ms-settings:windowsupdate';
  ARM_FIRST_BUILD = 22000;        // Windows 11: x64 emulation on Arm, and the native Arm64 .NET Framework 4.8.1
  ARM_481_INSTALLER_BUILD = 22000; // the one Windows 11 build Microsoft's 4.8.1 installer adds the Arm64 runtime to (later ones include it)
  ST_READY = 0; ST_MISSING = 1; ST_BROKEN = 2; ST_WAITING = 3;
  RUNONCE_KEY = 'Software\Microsoft\Windows\CurrentVersion\RunOnce'; RUNONCE_NAME = 'ClassicCartStudioSetup';
var
  RuntimePage: TOutputMarqueeProgressWizardPage; RuntimeLog: String;
  CompPage: TWizardPage; CompNet, CompWv, CompNote: TNewStaticText; CompInstall, CompManual: TNewButton; CompUrl: TNewEdit; ManualNote: String;
  NetState, WvState: Integer; CompChecked, RestartNeeded, AppExtracted, WbDamaged, ResumeFailed: Boolean; CompProblem, CompEvents: String;
  ClosingForRestart: Boolean;
  SimRead: Boolean; SimRelease, SimBuild: Cardinal; SimArm: Boolean;

procedure ReadSimulation;   // CCS_HOST_SIMULATE_FILE's lines this Setup uses (once)
var Lines: TArrayOfString; I, P, Q: Integer; L, V: String;
begin
  if SimRead then Exit;
  SimRead := True; SimRelease := $FFFFFFFF; SimBuild := $FFFFFFFF; SimArm := False;
  if (GetEnv('CCS_HOST_SIMULATE_FILE') = '') or not LoadStringsFromFile(GetEnv('CCS_HOST_SIMULATE_FILE'), Lines) then Exit;
  for I := 0 to GetArrayLength(Lines) - 1 do begin
    L := Trim(Lines[I]);
    if Pos('netfx_release=', L) = 1 then SimRelease := StrToIntDef(Copy(L, 15, 20), 0)
    else if L = 'rules=arm64' then SimArm := True
    else if Pos('os=', L) = 1 then begin
      V := Copy(L, 4, 40); P := Pos('.', V); if P > 0 then V := Copy(V, P + 1, 40);
      Q := Pos('.', V); if Q > 0 then SimBuild := StrToIntDef(Copy(V, Q + 1, 20), 0);
    end;
  end;
end;

function OsBuild: Cardinal;   // Windows' build number (the lower of the real one and a simulated one)
var V: TWindowsVersion;
begin
  GetWindowsVersionEx(V); Result := V.Build;
  ReadSimulation; if SimBuild < Result then Result := SimBuild;
end;

function ArmRules: Boolean;   // Windows on Arm's requirements apply (the Arm64 Setup always; the offline Setup on an Arm PC)
begin
#if Edition == "arm64"
  Result := True;
#elif Edition == "offline"
  ReadSimulation; Result := IsArm64 or SimArm;
#else
  Result := False;
#endif
end;

function NetName: String;   // the .NET Framework this computer needs, in words
begin
  if ArmRules then Result := '.NET Framework 4.8.1' else Result := '.NET Framework 4.8';
end;

function NetNeeded: Cardinal;
begin
  if ArmRules then Result := NETFX481_RELEASE else Result := NETFX48_RELEASE;
end;

function NetPage: String;
begin
  if ArmRules then Result := NETFX481_PAGE else Result := NETFX48_PAGE;
end;

function NetInstallable: Boolean;   // this Setup carries Microsoft's installer that adds it on this computer
begin
  if ArmRules then Result := (OsBuild = ARM_481_INSTALLER_BUILD)
#if Edition == "arm64"
  ;
#else
  else Result := True;
#endif
end;

function NetFxRelease: Cardinal;
var R, S: Cardinal; Sim: String;
begin
  if not RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', R) then R := 0;
  Sim := GetEnv('CCS_SETUP_SIMULATE_NETFX_RELEASE');
  if Sim <> '' then begin S := StrToIntDef(Sim, 0); if S < R then R := S; end;
  ReadSimulation; if SimRelease < R then R := SimRelease;
  Result := R;
end;

// Windows on Arm before Windows 11 (or simulated so): nothing can be installed (see the top of this part)
function ArmWindowsTooOld: Boolean;
begin
  Result := ArmRules and (OsBuild < ARM_FIRST_BUILD);
end;

function JsonBool(B: Boolean): String;
begin
  if B then Result := 'true' else Result := 'false';
end;

procedure CompLog(const Ev: String);   // one JSON object more in logs\setup-prerequisites.json (the whole file is written each time)
var Dir: String;
begin
  if CompEvents <> '' then CompEvents := CompEvents + ',';
  CompEvents := CompEvents + Ev; Log('Windows components: ' + Ev);
  Dir := UsageDataDir + '\logs';
  if not ForceDirectories(Dir) then Exit;
  RuntimeLog := Dir + '\setup-prerequisites.json';
  SaveStringToFile(RuntimeLog, '{"schema":"ccs-setup-prereqs-log/1","setup":"{#AppVersion}","edition":"{#Edition}","events":[' + CompEvents + ']}', False);
end;

function RuntimeLogNote: String;   // where the details are, in words that wrap on the page
begin
  Result := '';
  if RuntimeLog <> '' then Result := ' The details are saved in setup-prerequisites.json, in the logs folder of %LOCALAPPDATA%\' + ExtractFileName(UsageDataDir) + '.';
end;

function RuntimeCheck(const Tag: String; var Json: String): Integer;
var Code: Integer; OutF: String; A: AnsiString;
begin
  OutF := ExpandConstant('{tmp}\ccs-runtime-' + Tag + '.json'); DeleteFile(OutF);
  if not Exec(ExpandConstant('{tmp}\{#AppExe}'), '--runtime-check "' + OutF + '"', ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
  Json := '';
  if LoadStringFromFile(OutF, A) then Json := UTF8Decode(A);
  Result := Code;
end;

function RuntimeUsable(Code: Integer): Boolean;
begin
  Result := (Code = 0) or (Code = 1);   // 0: Microsoft's discovery; 1: a verified Microsoft Runtime folder (Runtime.cs)
end;

var WbExtracted: Boolean;

// the Workbench this computer gets (the Arm64 one on an Arm PC), started in its own read-only check: it reads Windows, the .NET release and
// the runtime it can load in its own process, and its own file, and starts nothing (host_main.c --host-info); its exit code (91: its file
// is damaged) and the one line of JSON it prints
function WorkbenchCheck(var Json: String): Integer;
var F: String; Code, I: Integer; O: TExecOutput;
begin
  if IsArm64 then F := 'ccs-workbench-check-arm64.exe' else F := 'ccs-workbench-check-x64.exe';
  if not WbExtracted then begin ExtractTemporaryFile(F); WbExtracted := True; end;
  Json := '';
  if not ExecAndCaptureOutput(ExpandConstant('{tmp}\') + F, '--host-info', ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code, O) then Code := -1
  else for I := 0 to GetArrayLength(O.StdOut) - 1 do Json := Json + Trim(O.StdOut[I]);
  if (Copy(Json, 1, 1) <> '{') or (Copy(Json, Length(Json), 1) <> '}') then Json := '';
  Result := Code;
end;

procedure CheckComponents;   // what this computer has now (.NET first: the Workbench's check and the WebView2 check need it)
var R: Cardinal; Code: Integer; J: String;
begin
  CompChecked := True; WbDamaged := False;
  if RestartNeeded then begin NetState := ST_WAITING; WvState := ST_WAITING; Exit; end;
  R := NetFxRelease;
  if R < NetNeeded then begin
    NetState := ST_MISSING; WvState := ST_WAITING;
    CompLog('{"check":"netfx","release":' + IntToStr(R) + ',"needed":' + IntToStr(NetNeeded) + ',"windows_build":' + IntToStr(OsBuild) +
      ',"arm_rules":' + JsonBool(ArmRules) + ',"state":"missing"}'); Exit;
  end;
  // Windows records the release: the Workbench this computer gets must be able to start with it
  Code := WorkbenchCheck(J);
  if J = '' then CompLog('{"check":"workbench","code":' + IntToStr(Code) + ',"result":null}')
  else CompLog('{"check":"workbench","code":' + IntToStr(Code) + ',"result":' + J + '}');
  if (Code = 91) or (Pos('"payload_ok":false', J) > 0) then begin WbDamaged := True; NetState := ST_BROKEN; WvState := ST_WAITING; Exit; end;
  if (Code <> 0) or (Pos('"prerequisite":"ready"', J) = 0) then begin
    if (Pos('"prerequisite":"netfx-missing"', J) > 0) or (Pos('"prerequisite":"netfx-not-found"', J) > 0) then NetState := ST_MISSING
    else NetState := ST_BROKEN;   // the runtime would not load, Windows is not one it supports, or the check could not run
    WvState := ST_WAITING; Exit;
  end;
  NetState := ST_READY;
  if not AppExtracted then begin
    ExtractTemporaryFile('{#AppExe}'); ExtractTemporaryFile('{#AppExe}.config'); ExtractTemporaryFile('Microsoft.Web.WebView2.Core.dll');
    ExtractTemporaryFile('Microsoft.Web.WebView2.Wpf.dll'); ExtractTemporaryFile('WebView2Loader.dll'); AppExtracted := True;
  end;
  Code := RuntimeCheck('check', J); if J = '' then J := 'null';
  CompLog('{"check":"webview2","netfx_release":' + IntToStr(R) + ',"code":' + IntToStr(Code) + ',"result":' + J + '}');
  if RuntimeUsable(Code) then WvState := ST_READY
  else if Code = -1 then begin NetState := ST_BROKEN; WvState := ST_WAITING; end   // the app itself could not start: .NET is recorded but does not work here
  else if (Code = 2) or (Code = 3) then WvState := ST_MISSING   // none found, or too old
  else WvState := ST_BROKEN;   // 4: there but did not start; 8, 9: the check did not finish
end;

function CompReady: Boolean;
begin
  Result := CompChecked and (not RestartNeeded) and (NetState = ST_READY) and (WvState = ST_READY);
end;

procedure Busy(const Line1, Line2: String);   // the progress page over the wizard while a check or Microsoft's installer runs (Line2 is one line: it does not wrap)
begin
  if WizardSilent then Exit;
  RuntimePage.SetText(Line1, Line2); RuntimePage.Show; WizardForm.CancelButton.Enabled := False;
end;

procedure NotBusy;
begin
  if WizardSilent then Exit;
  RuntimePage.Hide; WizardForm.CancelButton.Enabled := True;
end;

procedure CheckShown;
begin
  ManualNote := ''; if CompUrl <> nil then CompUrl.Text := '';   // a page that could not be opened belongs to the check before this one
  Busy('Checking this computer' + #$2026, 'Looking for ' + NetName + ' and the WebView2 Runtime.');
  try CheckComponents; finally NotBusy; end;
end;

function PinnedOk(const F, Sha: String): Boolean;   // the extracted file is exactly the one this Setup was built with
begin
  try
    Result := (CompareText(GetSHA256OfFile(ExpandConstant('{tmp}\') + F), Sha) = 0) and (GetEnv('CCS_SETUP_SIMULATE_PREREQ_MISMATCH') <> '1');
  except
    Result := False;
  end;
end;

function NetError(Code: Integer): Boolean;   // a connection error as Microsoft's installers report it (0x80072EE0-0x80072F8F: no connection,
var H: String; Low: Integer;                  // a name that does not resolve, a proxy, a secure-connection problem or a timeout)
begin
  H := Format('%.8x', [Code]); Low := StrToIntDef('$' + Copy(H, 5, 4), 0);
  Result := (Copy(H, 1, 4) = '8007') and (Low >= $2EE0) and (Low <= $2F8F);
end;

const
  NOT_MATCHING = ' inside this installer is not the one it was built with, so it was not started. Download this installer again from classiccartstudio.com/app.';

function InstallWebView2: Boolean;   // True when Microsoft's installer finished (the check that follows decides)
var F, Sha: String; Code: Integer;
begin
  Result := False;
#if Edition == "offline"
  if IsArm64 then begin F := '{#Wv2Arm64}'; Sha := '{#Wv2Arm64Sha}'; end else begin F := '{#Wv2X64}'; Sha := '{#Wv2X64Sha}'; end;
#else
  F := '{#Wv2Boot}'; Sha := '{#Wv2BootSha}';
#endif
  ExtractTemporaryFile(F);
  if not PinnedOk(F, Sha) then begin
    CompLog('{"install":"webview2","file":"' + F + '","pinned":false}');
    CompProblem := 'Microsoft''s WebView2 installer' + NOT_MATCHING; Exit;
  end;
#if Edition == "offline"
  Busy('Adding the Microsoft Edge WebView2 Runtime' + #$2026, 'This can take a few minutes. Please wait.');
#else
  Busy('Adding the Microsoft Edge WebView2 Runtime' + #$2026, 'Microsoft''s installer downloads it. This can take a few minutes.');
#endif
  try
    if not Exec(ExpandConstant('{tmp}\') + F, '/silent /install', ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
  finally
    NotBusy;
  end;
  CompLog('{"install":"webview2","file":"' + F + '","pinned":true,"exit":' + IntToStr(Code) + '}');
  if Code = 0 then begin Result := True; Exit; end;
  if NetError(Code) then
    CompProblem := 'Microsoft''s installer could not download the WebView2 Runtime. Check that this computer is connected to the internet (a proxy or firewall can also block it), then choose Try Again.'
  else
#if Edition == "offline"
    CompProblem := 'Microsoft''s WebView2 installer stopped before it finished.' + RuntimeLogNote;
#else
    CompProblem := 'Microsoft''s WebView2 installer stopped before it finished. It downloads the Runtime from Microsoft: check that this computer is connected to the internet, then choose Try Again.' + RuntimeLogNote;
#endif
end;

// Microsoft's .NET Framework installer for this computer: 4.8 on x64 (the offline and x64 Setups), 4.8.1 on Windows 11 on Arm (the offline
// and Arm64 Setups; NetInstallable says where it applies)
function InstallNetFx: Boolean;   // True when Microsoft's installer finished (or finished and needs a restart: RestartNeeded)
var F, Sha: String; Code: Integer; Started: Boolean;
begin
  Result := False;
  if ArmRules then begin
#ifdef NetFxArm
    F := '{#NetFxArm}'; Sha := '{#NetFxArmSha}';
#endif
  end else begin
#ifdef NetFx
    F := '{#NetFx}'; Sha := '{#NetFxSha}';
#endif
  end;
  if F = '' then begin CompProblem := 'This installer does not carry Microsoft''s installer for this computer.'; Exit; end;
  ExtractTemporaryFile(F);
  if not PinnedOk(F, Sha) then begin
    CompLog('{"install":"netfx","file":"' + F + '","pinned":false}');
    CompProblem := 'Microsoft''s .NET Framework installer' + NOT_MATCHING; Exit;
  end;
#if Edition == "offline"
  Busy('Adding Microsoft ' + NetName + #$2026, 'Windows asks for permission, then Microsoft''s installer runs.');
#else
  Busy('Adding Microsoft ' + NetName + #$2026, 'Windows asks for permission; Microsoft''s installer downloads it.');
#endif
  try
    Started := ShellExec('', ExpandConstant('{tmp}\') + F, '/passive /norestart', ExpandConstant('{tmp}'), SW_SHOWNORMAL, ewWaitUntilTerminated, Code);
  finally
    NotBusy;
  end;
  CompLog('{"install":"netfx","file":"' + F + '","pinned":true,"started":' + JsonBool(Started) + ',"code":' + IntToStr(Code) + '}');
  if not Started then begin
    if Code = 1223 then CompProblem := 'Nothing was added: Windows asked for permission and the answer was No. Choose Try Again to be asked again.'
    else CompProblem := 'Microsoft''s .NET Framework installer could not be started (' + SysErrorMessage(Code) + ').';
    Exit;
  end;
  if GetEnv('CCS_SETUP_SIMULATE_RESTART') = '1' then begin RestartNeeded := True; Result := True; CompLog('{"simulated":"restart"}'); Exit; end;
  case Code of
    0: Result := True;
    1641, 3010: begin RestartNeeded := True; Result := True; end;
    1602: CompProblem := 'Microsoft''s .NET Framework installer was stopped before it finished.';
    5100: CompProblem := 'Microsoft''s installer says this computer does not meet the requirements of ' + NetName + '.' + RuntimeLogNote;
  else
    if NetError(Code) then
      CompProblem := 'Microsoft''s installer could not download ' + NetName + '. Check that this computer is connected to the internet (a proxy or firewall can also block it), then choose Try Again.'
    else
#if Edition == "offline"
      CompProblem := 'Microsoft''s .NET Framework installer stopped before it finished.' + RuntimeLogNote;
#else
      CompProblem := 'Microsoft''s .NET Framework installer stopped before it finished. It downloads .NET Framework from Microsoft: check that this computer is connected to the internet, then choose Try Again.' + RuntimeLogNote;
#endif
  end;
end;

function StateWords(S: Integer): String;
begin
  case S of
    ST_READY: Result := 'Ready';
    ST_MISSING: Result := 'Missing';
    ST_BROKEN: Result := 'On this computer, but not working';
  else
    if RestartNeeded then Result := 'Waiting for Windows to restart' else Result := 'Checked once ' + NetName + ' is ready';
  end;
end;

const
  WORKBENCH_DAMAGED = 'CCS Console Workbench inside this installer is not the one it was built with, so nothing was installed. Download this installer again from classiccartstudio.com/app.';

procedure ShowComponents;   // the page's words and buttons for what is there now
var Note: String; CanInstall: Boolean;
begin
  CompNet.Caption := 'Microsoft ' + NetName + ':  ' + StateWords(NetState);
  if RestartNeeded then CompNet.Caption := 'Microsoft ' + NetName + ':  Added; Windows needs to restart to finish';
  CompWv.Caption := 'Microsoft Edge WebView2 Runtime:  ' + StateWords(WvState);
  CanInstall := False; CompManual.Visible := True; CompManual.Caption := '&Microsoft''s Download Page';
  WizardForm.NextButton.Caption := '&Continue';
  if RestartNeeded then begin
    if ResumeFailed then
      Note := 'Windows needs to restart to finish adding ' + NetName + '. Classic Cart Studio itself is not installed or updated yet.' + #13#10#13#10 +
        'Choose Restart Now to try again. Or save your work in other programs, restart Windows from the Start menu, then run this installer again.'
    else
      Note := 'Windows needs to restart to finish adding ' + NetName + '. Classic Cart Studio itself is not installed or updated yet.' + #13#10#13#10 +
        'Choose Restart Now and save your work in other programs first: after the restart, this installer opens again by itself. Or choose Cancel and run this installer again after you restart.';
    CompManual.Visible := False; WizardForm.NextButton.Caption := '&Restart Now';
  end else if WbDamaged then begin
    Note := WORKBENCH_DAMAGED; CompManual.Visible := False;
  end else if NetState = ST_MISSING then begin
    if NetInstallable then begin
      CanInstall := True;
      Note := 'Choose Install for Me to add it; Windows asks for an administrator''s permission. Or install it yourself from Microsoft''s download page (choose the Runtime), then choose Continue.';
    end else begin
      Note := 'On this version of Windows 11, ' + NetName + ' comes with Windows, but Setup did not find it. Update Windows with Windows Update, then choose Continue.';
      CompManual.Caption := '&Open Windows Update';
    end;
  end else if NetState = ST_BROKEN then
    Note := 'Windows reports ' + NetName + ', but Classic Cart Studio could not start with it. Restart the computer, then choose Continue. If that does not help, repair or install ' + NetName + ' from Microsoft''s download page, then choose Continue.'
  else if WvState = ST_MISSING then begin
    CanInstall := True;
#if Edition == "offline"
    Note := 'Choose Install for Me to add it from this installer (no internet needed). Or install it yourself from Microsoft''s download page, then choose Continue.';
#else
    Note := 'Choose Install for Me to download it from Microsoft and add it. Or install it yourself from Microsoft''s download page, then choose Continue.';
#endif
  end else if WvState = ST_BROKEN then
    Note := 'The WebView2 Runtime is on this computer, but it did not start. Restart the computer, then choose Continue. If that does not help, install it again from Microsoft''s download page, then choose Continue.'
  else begin
    Note := 'Everything Classic Cart Studio needs is on this computer. Choose Continue.'; CompManual.Visible := False;
  end;
  if CompProblem <> '' then Note := CompProblem + #13#10#13#10 + Note;
  if ManualNote <> '' then Note := Note + #13#10#13#10 + ManualNote;   // last, right above the address box
  CompNote.Caption := Note;
  CompInstall.Visible := CanInstall;
  if CompProblem <> '' then CompInstall.Caption := '&Try Again' else CompInstall.Caption := '&Install for Me';
  if CanInstall then CompManual.Left := CompInstall.Left + CompInstall.Width + ScaleX(10) else CompManual.Left := 0;
  // the address a page could not be opened at, in a box the person can select and copy (a long address does not wrap in words)
  CompUrl.Visible := CompUrl.Text <> '';
  if CompUrl.Visible then begin
    CompUrl.Top := CompNote.Top + CompNote.Height + ScaleY(8); CompInstall.Top := CompUrl.Top + CompUrl.Height + ScaleY(12);
  end else CompInstall.Top := CompNote.Top + CompNote.Height + ScaleY(14);
  CompManual.Top := CompInstall.Top;
end;

procedure CompInstallClick(Sender: TObject);
begin
  CompProblem := '';
  if (NetState = ST_MISSING) and NetInstallable then begin
    if InstallNetFx and not RestartNeeded then begin
      CheckShown;
      if (CompProblem = '') and (NetState <> ST_READY) then
        CompProblem := 'Microsoft''s installer finished, but ' + NetName + ' is still not ready. Restart the computer, then choose Continue.' + RuntimeLogNote;
    end;
  end;
  if (not RestartNeeded) and (NetState = ST_READY) and (WvState = ST_MISSING) and (CompProblem = '') then begin
    if InstallWebView2 then CheckShown;
    if (CompProblem = '') and (WvState <> ST_READY) then CompProblem := 'Microsoft''s installer finished, but the WebView2 Runtime is still not ready.' + RuntimeLogNote;
  end;
  ShowComponents;
end;

procedure CompManualClick(Sender: TObject);
var Url: String; Code: Integer;
begin
  if NetState <> ST_READY then Url := NetPage else Url := WEBVIEW2_PAGE;
  if (NetState = ST_MISSING) and not NetInstallable then Url := WINDOWS_UPDATE;
  CompLog('{"manual":"' + Url + '"}');
  ManualNote := ''; CompUrl.Text := '';
  if not ShellExecAsOriginalUser('open', Url, '', '', SW_SHOWNORMAL, ewNoWait, Code) then begin
    CompLog('{"manual_opened":false,"code":' + IntToStr(Code) + '}');
    if Url = WINDOWS_UPDATE then
      ManualNote := 'Setup could not open Windows Update here (' + SysErrorMessage(Code) + '). Open Settings from the Start menu, then choose Windows Update.'
    else begin
      ManualNote := 'Setup could not open Microsoft''s page here (' + SysErrorMessage(Code) + '). Open this address in a web browser yourself (you can copy it from the box below):';
      CompUrl.Text := Url;
    end;
  end;
  ShowComponents;
end;

// Restart Now: True only when this installer is set to open again after the restart AND Windows accepted the restart. The resume entry
// (the current user's RunOnce value ClassicCartStudioSetup, this Setup file in quotes) is written and read back before Windows is asked to
// restart; when it cannot be set, Windows is not asked and the page says what to do instead. When Windows refuses the restart, the entry
// is removed again, but only while it is still the one written here. No other value is touched.
function RestartForComponents: Boolean;
var Code: Integer; Cmd, Back, Sim: String; Written, Registered, Started: Boolean;
begin
  Result := False;
  if MsgBox('Restart Windows now? Save your work in other programs first. This installer opens again after the restart.', mbConfirmation, MB_YESNO) <> IDYES then begin
    CompLog('{"restart":"declined"}'); Exit;
  end;
  Cmd := '"' + ExpandConstant('{srcexe}') + '"'; Sim := GetEnv('CCS_SETUP_SIMULATE_RUNONCE');
  if Sim = 'write-fails' then Written := False else Written := RegWriteStringValue(HKCU, RUNONCE_KEY, RUNONCE_NAME, Cmd);
  Registered := Written and RegQueryStringValue(HKCU, RUNONCE_KEY, RUNONCE_NAME, Back) and (Back = Cmd) and (Sim <> 'readback-differs');
  if not Registered then begin
    // a value written here that did not read back as intended is removed again (only while it still is this Setup's own)
    if Written and RegQueryStringValue(HKCU, RUNONCE_KEY, RUNONCE_NAME, Back) and (Back = Cmd) then RegDeleteValue(HKCU, RUNONCE_KEY, RUNONCE_NAME);
    if Written then CompLog('{"restart":"not-requested","resume":"read-back-differs"}') else CompLog('{"restart":"not-requested","resume":"not-written"}');
    ResumeFailed := True;
    CompProblem := 'Setup could not arrange to open again by itself after a restart, so Windows was not restarted.';
    ShowComponents; Exit;
  end;
  CompLog('{"restart":"requested","resume":"registered"}');
  if GetEnv('CCS_SETUP_SIMULATE_SHUTDOWN') = 'fails' then begin Started := True; Code := 1; CompLog('{"simulated":"shutdown-fails"}'); end
  else Started := Exec(ExpandConstant('{sys}\shutdown.exe'), '/r /t 5', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if Started and (Code = 0) then begin
    ResumeFailed := False; CompLog('{"restart":"accepted"}'); Result := True; Exit;
  end;
  if RegQueryStringValue(HKCU, RUNONCE_KEY, RUNONCE_NAME, Back) and (Back = Cmd) then RegDeleteValue(HKCU, RUNONCE_KEY, RUNONCE_NAME);
  CompLog('{"restart":"refused","code":' + IntToStr(Code) + ',"resume":"removed"}');
  ResumeFailed := True;
  CompProblem := 'Windows did not restart.';
  ShowComponents;
end;

procedure CreateComponentsPage;
var Intro: TNewStaticText; W: Integer;
begin
  CompPage := CreateCustomPage(UsagePage.ID, 'Windows Components', 'Classic Cart Studio needs these free parts of Windows from Microsoft.');
  W := CompPage.SurfaceWidth;
  Intro := TNewStaticText.Create(CompPage); Intro.Parent := CompPage.Surface; Intro.Left := 0; Intro.Top := 0; Intro.Width := W; Intro.WordWrap := True; Intro.AutoSize := True;
  Intro.Caption := 'Setup checked this computer. Something is missing or not working:';
  CompNet := TNewStaticText.Create(CompPage); CompNet.Parent := CompPage.Surface; CompNet.Left := ScaleX(12); CompNet.Top := Intro.Top + Intro.Height + ScaleY(10); CompNet.AutoSize := True;
  CompNet.Font.Style := [fsBold];
  CompWv := TNewStaticText.Create(CompPage); CompWv.Parent := CompPage.Surface; CompWv.Left := ScaleX(12); CompWv.Top := CompNet.Top + ScaleY(22); CompWv.AutoSize := True;
  CompWv.Font.Style := [fsBold];
  CompNote := TNewStaticText.Create(CompPage); CompNote.Parent := CompPage.Surface; CompNote.Left := 0; CompNote.Top := CompWv.Top + ScaleY(32); CompNote.Width := W;
  CompNote.WordWrap := True; CompNote.AutoSize := True;
  CompInstall := TNewButton.Create(CompPage); CompInstall.Parent := CompPage.Surface; CompInstall.Left := 0; CompInstall.Width := ScaleX(140); CompInstall.Height := ScaleY(26);
  CompInstall.OnClick := @CompInstallClick;
  CompManual := TNewButton.Create(CompPage); CompManual.Parent := CompPage.Surface; CompManual.Width := ScaleX(210); CompManual.Height := ScaleY(26);
  CompManual.OnClick := @CompManualClick;
  CompUrl := TNewEdit.Create(CompPage); CompUrl.Parent := CompPage.Surface; CompUrl.Left := 0; CompUrl.Width := W; CompUrl.ReadOnly := True; CompUrl.Visible := False;
  CompUrl.TabOrder := 2;
  CompInstall.TabOrder := 0; CompManual.TabOrder := 1;
  RuntimePage := CreateOutputMarqueeProgressPage('Windows Components', 'Classic Cart Studio needs these free parts of Windows from Microsoft.');
end;

// a silent setup (and a last check before anything is installed): no page, no question
function ComponentsSilent: String;
begin
  Result := '';
  if not CompChecked then CheckComponents;
  if (not RestartNeeded) and (NetState = ST_READY) and (WvState = ST_MISSING) then begin InstallWebView2; CheckComponents; end;
  if CompReady then Exit;
  if RestartNeeded then Result := 'Classic Cart Studio was not installed yet. Windows needs to restart to finish adding ' + NetName + '. Restart the computer, then run this installer again.'
  else if WbDamaged then Result := WORKBENCH_DAMAGED
  else if (NetState = ST_MISSING) and NetInstallable then Result := 'Classic Cart Studio was not installed. It needs Microsoft ' + NetName + '. Run this installer without silent options to add it, or install it from ' + NetPage + '.'
  else if NetState = ST_MISSING then Result := 'Classic Cart Studio was not installed. It needs Microsoft ' + NetName + ', which comes with this version of Windows 11, but Setup did not find it. Update Windows with Windows Update, then run this installer again.'
  else if NetState = ST_BROKEN then Result := 'Classic Cart Studio was not installed. Windows reports ' + NetName + ', but Classic Cart Studio could not start with it. Restart the computer, then run this installer again.'
  else Result := 'Classic Cart Studio was not installed. It needs the Microsoft Edge WebView2 Runtime, a free part of Windows from Microsoft, and it is missing or not working. Restart the computer, then run this installer again.';
  Result := Result + RuntimeLogNote;
end;

// ---- CCS Console Workbench (installed with Classic Cart Studio, its own program): while its installed window is open or any console task
// runs (WorkbenchMutexes), Setup and the uninstaller change nothing and end nothing. They ask the person to close Workbench once its task has
// finished (OK checks again, Cancel stops without changes); a silent setup stops without changes. An update the app started (Studio has
// already closed itself) starts Studio again when it stops, so the person is not left without it.
const
  WORKBENCH_OPEN = 'CCS Console Workbench is open, or a console task is running. Wait for the task to finish and close CCS Console Workbench, then click OK. Nothing has been changed yet.';

function WorkbenchOpen: Boolean;
begin
  Result := CheckForMutexes('{#WorkbenchMutexes}');
end;

function WorkbenchClosed(Silent: Boolean): Boolean;   // True once nothing of the Workbench runs; False: the person (or a silent run) stopped
begin
  Result := True;
  while WorkbenchOpen do begin
    if Silent or (MsgBox(WORKBENCH_OPEN, mbInformation, MB_OKCANCEL) <> IDOK) then begin Result := False; Exit; end;
  end;
end;

procedure StartStudioAgain;   // an update the app started could not go ahead: the app the person was using comes back, as it was
var Code: Integer;
begin
  Exec(ExpandConstant('{localappdata}\Programs\ClassicCartStudio\{#AppExe}'), '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

// ---- "Close it for me" (Getting Ready, while Classic Cart Studio is open). Windows' own way of closing programs for Setup cannot close the
// app's background program, which has no window, so on its own it closed nothing and Setup reported that it could not close the app. Setup
// therefore closes the app itself, the way the window's close button does: each visible window of a program in this installation's folder
// (the app's window, a game window it opened) is asked to close. The app ends its background program as it closes, and asks first when a
// game is open. Setup waits for that, so this works whichever version of the app is open. Nothing is ended by force.
const
  WM_CLOSE = $0010; GW_OWNER = 4; PROCESS_QUERY_LIMITED_INFORMATION = $1000;
  CLOSE_WAIT_MS = 120000;   // time to answer the app's own question when a game is open
  STILL_OPEN = 'Classic Cart Studio is still open. Close it, then click Next again.';
var
  ClosePage: TOutputMarqueeProgressWizardPage; AppPrefix: String; AppWindowsFound: Integer; AskToClose: Boolean;

function EnumWindows(Callback: Longword; Param: Longint): Boolean; external 'EnumWindows@user32.dll stdcall';
function GetWindowThreadProcessId(Wnd: HWND; var Pid: DWORD): DWORD; external 'GetWindowThreadProcessId@user32.dll stdcall';
function IsWindowVisible(Wnd: HWND): Boolean; external 'IsWindowVisible@user32.dll stdcall';
function GetWindow(Wnd: HWND; Cmd: Cardinal): HWND; external 'GetWindow@user32.dll stdcall';
function OpenProcess(Access: DWORD; Inherit: Boolean; Pid: DWORD): THandle; external 'OpenProcess@kernel32.dll stdcall';
function QueryFullProcessImageNameW(Process: THandle; Flags: DWORD; Name: String; var Size: DWORD): Boolean; external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean; external 'CloseHandle@kernel32.dll stdcall';

function ProgramOf(Wnd: HWND): String;   // the full path of the program that owns a window ('' when Windows does not say)
var Pid, N: DWORD; P: THandle; S: String;
begin
  Result := ''; Pid := 0;
  GetWindowThreadProcessId(Wnd, Pid);
  if Pid = 0 then Exit;
  P := OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, Pid);
  if P = 0 then Exit;
  N := 1024; S := StringOfChar(#0, N);
  if QueryFullProcessImageNameW(P, 0, S, N) then Result := Copy(S, 1, N);
  CloseHandle(P);
end;

function AppWindow(Wnd: HWND; Param: Longint): Boolean;   // each visible window of its own (not a dialog) of a program in this installation
begin
  Result := True;
  if (not IsWindowVisible(Wnd)) or (GetWindow(Wnd, GW_OWNER) <> 0) then Exit;
  if Pos(AppPrefix, Lowercase(ProgramOf(Wnd))) <> 1 then Exit;
  AppWindowsFound := AppWindowsFound + 1;
  if AskToClose then PostMessage(Wnd, WM_CLOSE, 0, 0);
end;

function AppWindows(Close: Boolean): Integer;   // how many there are; Close: ask each one to close
begin
  AppPrefix := Lowercase(AddBackslash(ExpandConstant('{app}'))); AppWindowsFound := 0; AskToClose := Close;
  if Length(AppPrefix) > 4 then EnumWindows(CreateCallback(@AppWindow), 0);
  Result := AppWindowsFound;
end;

function StudioOpen: Boolean;
begin
  Result := (AppWindows(False) > 0) or CheckForMutexes('{#StudioMutex}');
end;

function CloseStudioForUpdate(ShowPage: Boolean): Boolean;   // True once nothing of this installation shows a window and the app has ended
var Waited: Integer;
begin
  Result := not StudioOpen;
  if Result then Exit;
  Log('Closing Classic Cart Studio: ' + IntToStr(AppWindows(True)) + ' window(s) asked to close');
  if ShowPage then ClosePage.Show;
  try
    Waited := 0;
    while (AppWindows(False) > 0) and (Waited < CLOSE_WAIT_MS) do begin
      if ShowPage then ClosePage.Animate;
      Sleep(100); Waited := Waited + 100;
    end;
    // the app's own end follows its window (its background program has stopped by then); a few seconds more at most
    while CheckForMutexes('{#StudioMutex}') and (AppWindows(False) = 0) and (Waited < CLOSE_WAIT_MS + 15000) do begin
      if ShowPage then ClosePage.Animate;
      Sleep(100); Waited := Waited + 100;
    end;
  finally
    if ShowPage then ClosePage.Hide;
  end;
  Result := AppWindows(False) = 0;
  Log('Classic Cart Studio closed for the update: ' + IntToStr(Ord(Result)) + ' after ' + IntToStr(Waited) + ' ms (another app window still holding the app''s lock: ' + IntToStr(Ord(CheckForMutexes('{#StudioMutex}'))) + ')');
end;

function NoCloseApplications: Boolean;   // /NOCLOSEAPPLICATIONS: the person asked Setup not to close programs
var I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do if CompareText(ParamStr(I), '/NOCLOSEAPPLICATIONS') = 0 then Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if WorkbenchOpen then begin   // started since Setup began: still nothing is changed or ended
    if ExpandConstant('{param:CCSUPDATE|0}') = '1' then StartStudioAgain;
    Result := 'Classic Cart Studio was not changed. CCS Console Workbench is open, or a console task is running. Wait for the task to finish and close CCS Console Workbench, then run this installer again.';
    Exit;
  end;
  if WizardSilent and (ExpandConstant('{param:CCSUPDATE|0}') <> '1') and (not NoCloseApplications) and (not CloseStudioForUpdate(False)) then begin
    Result := 'Classic Cart Studio was not changed. ' + STILL_OPEN;
    Exit;
  end;
  Result := ComponentsSilent;   // the page already made sure in a shown setup; a silent setup adds a missing WebView2 Runtime here
  NeedsRestart := RestartNeeded and (Result <> '');
end;

// ---- An update the app started (Update Now: /CCSUPDATE=1): the app closes itself after starting this setup. Setup waits up to a minute for
// it to close (its single-instance mutex), and stops without changing anything if it is still open. A quiet update starts the app again.
function UpdateRun: Boolean;
begin
  Result := ExpandConstant('{param:CCSUPDATE|0}') = '1';
end;

function UpdateRunQuiet: Boolean;
begin
  Result := UpdateRun and WizardSilent;
end;

function InitializeSetup: Boolean;
var
  I: Integer;
begin
  Result := True;
  // Windows on Arm before Windows 11: Classic Cart Studio cannot run there (no x64 emulation, no native .NET Framework 4.8.1), and no
  // update or download changes that; said before anything else, and nothing is installed
  if ArmWindowsTooOld then begin
    Log('Windows on Arm, build ' + IntToStr(OsBuild) + ': Classic Cart Studio needs Windows 11 (build 22000 or later) on an Arm PC');
    SuppressibleMsgBox('Classic Cart Studio needs Windows 11 on a PC with an Arm processor. This PC has an earlier version of Windows, so nothing was installed.', mbInformation, MB_OK, IDOK);
    Result := False;
    Exit;
  end;
  if UpdateRun then begin
    I := 0;
    while CheckForMutexes('Local\ClassicCartStudio.Main') and (I < 120) do begin Sleep(500); I := I + 1; end;
    if CheckForMutexes('Local\ClassicCartStudio.Main') then begin
      if not WizardSilent then MsgBox('Close Classic Cart Studio, then run this installer again to update it.', mbInformation, MB_OK);
      Result := False;
      Exit;
    end;
  end;
  if not WorkbenchClosed(WizardSilent) then begin
    if UpdateRun then StartStudioAgain;
    Result := False;
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := WorkbenchClosed(UninstallSilent);
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = UsagePage.ID) and (UsageStored <> '');   // a choice already kept here stays as it is
  if PageID = CompPage.ID then Result := WizardSilent or (CompChecked and CompReady);   // shown only when something is missing or not working (a silent setup: PrepareToInstall)
end;

procedure CurStepChanged(CurStep: TSetupStep);   // after the program files, before the app can first start ([Run] comes later)
var Dir: String;
begin
  // (Getting Ready's Next closes the app; this only catches one opened again since then, before Windows' own closing step)
  if (CurStep = ssInstall) and (not WizardSilent) and WizardForm.PreparingYesRadio.Visible and WizardForm.PreparingYesRadio.Checked and StudioOpen then
    CloseStudioForUpdate(False);
  if (CurStep = ssPostInstall) and (not WizardSilent) and (UsageStored = '') then begin
    Dir := UsageDataDir;
    if FileExists(Dir + '\usage-reporting.json') then Exit;   // never overwrite a choice made meanwhile
    if not DirExists(Dir) then ForceDirectories(Dir);
    if UsageBox.Checked[0] then SaveStringToFile(Dir + '\usage-reporting.json', '{"schema":"' + USAGE_SCHEMA + '","choice":"on","source":"installer"}', False)
    else SaveStringToFile(Dir + '\usage-reporting.json', '{"schema":"' + USAGE_SCHEMA + '","choice":"off","source":"installer"}', False);
  end;
end;

procedure InitializeWizard;
var Intro, Note: TNewStaticText; Top: Integer;
begin
  CheckGap := ScaleX(CHECK_GAP); ShowWordmark; LabelIndent := CheckLabelIndent;
  RoomyChecks(WizardForm.TasksList); RoomyChecks(WizardForm.RunList);   // Setup's own lists: the Shortcuts page and Start Classic Cart Studio now
  TermsFiles[0] := 'ccs-terms.txt'; TermsFiles[1] := 'ccs-license.txt'; TermsFiles[2] := 'ccs-notices.txt';
  TermsNames[0] := 'Classic Cart Studio Installation Terms 1.3.txt'; TermsNames[1] := 'GNU General Public License v3.txt'; TermsNames[2] := 'Classic Cart Studio Third-Party Notices.txt';
  ExtractTemporaryFile(TermsFiles[0]); ExtractTemporaryFile(TermsFiles[1]); ExtractTemporaryFile(TermsFiles[2]);
  TermsPage := CreateCustomPage(wpWelcome, 'Before You Install', 'Please read the terms, then check the box to agree.');
  Intro := TNewStaticText.Create(TermsPage);
  Intro.Parent := TermsPage.Surface; Intro.Left := 0; Intro.Top := 0; Intro.Width := TermsPage.SurfaceWidth; Intro.WordWrap := True; Intro.AutoSize := True;
  Intro.Caption := 'Classic Cart Studio is free, independent software. The terms below explain the risks of using it, of relying on backups and of changing your NES Classic.';
  Top := Intro.Top + Intro.Height + ScaleY(10);
  TermsShow := TNewComboBox.Create(TermsPage);
  TermsShow.Parent := TermsPage.Surface; TermsShow.Style := csDropDownList; TermsShow.Left := 0; TermsShow.Top := Top; TermsShow.Width := TermsPage.SurfaceWidth - ScaleX(120);
  TermsShow.Items.Add('Terms of Use'); TermsShow.Items.Add('Free Software License (GNU GPL)'); TermsShow.Items.Add('Credits for Other Software');
  TermsShow.ItemIndex := 0; TermsShow.OnChange := @TermsShowChange;
  TermsSave := TNewButton.Create(TermsPage);
  TermsSave.Parent := TermsPage.Surface; TermsSave.Caption := '&Save a Copy...'; TermsSave.Width := ScaleX(110); TermsSave.Height := TermsShow.Height + ScaleY(2);
  TermsSave.Left := TermsPage.SurfaceWidth - TermsSave.Width; TermsSave.Top := Top - ScaleY(1); TermsSave.OnClick := @TermsSaveClick;
  Top := Top + TermsShow.Height + ScaleY(8);
  Note := TNewStaticText.Create(TermsPage);   // under the agreement's own words (its left edge is theirs)
  Note.Parent := TermsPage.Surface; Note.Left := LabelIndent; Note.Width := TermsPage.SurfaceWidth - LabelIndent; Note.WordWrap := True; Note.AutoSize := True;
  Note.Caption := 'Your open-source rights and rights protected by law are preserved. Installing Classic Cart Studio does not, by itself, authorize console changes. Any console modification requires a separate review and your explicit approval.';
  TermsAgree := TNewCheckListBox.Create(TermsPage);
  TermsAgree.Parent := TermsPage.Surface; TermsAgree.Left := 0; TermsAgree.Width := TermsPage.SurfaceWidth; TermsAgree.Flat := True; TermsAgree.BorderStyle := bsNone;
  TermsAgree.ParentColor := True; RoomyChecks(TermsAgree);
  TermsAgree.WantTabs := True;   // checkbox-like (Inno's own pattern): no list background or selection bar on the dark style, Space toggles
  TermsAgree.AddCheckBox(AGREE_LABEL, '', 0, False, True, False, False, nil); FitCheckRow(TermsAgree, AGREE_LABEL); TermsAgree.OnClickCheck := @TermsAgreeClick;
  // from the bottom up, above the background's horizon line: the note (always visible), the agreement above it, the text filling what is left
  Note.Top := SafeBottom(TermsPage.Surface) - Note.Height;
  TermsAgree.Top := Note.Top - TermsAgree.Height - ScaleY(2);
  TermsText := TNewMemo.Create(TermsPage);
  TermsText.Parent := TermsPage.Surface; TermsText.Left := 0; TermsText.Top := Top; TermsText.Width := TermsPage.SurfaceWidth;
  TermsText.Height := TermsAgree.Top - Top - ScaleY(10); TermsText.ReadOnly := True; TermsText.WordWrap := True; TermsText.ScrollBars := ssVertical; TermsText.TabStop := True;
  TermsShowChange(nil);
  // keyboard order: the document choice, Save a Copy, the text, the agreement
  TermsShow.TabOrder := 0; TermsSave.TabOrder := 1; TermsText.TabOrder := 2; TermsAgree.TabOrder := 3;
  CreateUsagePage;
  CreateComponentsPage;
  ClosePage := CreateOutputMarqueeProgressPage('Getting Ready', 'Closing Classic Cart Studio' + #$2026);
  ClosePage.SetText('Classic Cart Studio closes as it does when you close its window. If a game is open, answer its question.', '');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = TermsPage.ID then begin   // (Setup sets every other page's buttons itself)
    WizardForm.NextButton.Caption := '&Continue';
    WizardForm.NextButton.Enabled := TermsAgree.Checked[0] or WizardSilent;   // a silent setup goes on by itself (it stops at a disabled Next: "Failed to proceed")
    WizardForm.ActiveControl := TermsText;   // the page opens on the text itself (not a highlighted document choice)
  end;
  if CurPageID = CompPage.ID then ShowComponents;
  if CurPageID = wpSelectTasks then WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);   // the last page before installing (the Ready page is off): its button installs
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpPreparing) and WizardForm.PreparingYesRadio.Visible and WizardForm.PreparingYesRadio.Checked then begin
    Log('Getting Ready: Close it for me');
    if not CloseStudioForUpdate(True) then begin
      MsgBox(STILL_OPEN, mbInformation, MB_OK);
      Result := False;
    end;
    Exit;
  end;
  if (CurPageID = TermsPage.ID) and not TermsAgree.Checked[0] then begin
    if WizardSilent then Exit;   // silent setup: no page was shown and nothing is recorded as agreed (see above)
    MsgBox('To keep going, check the box that says you agree. You can also go Back or Cancel.', mbInformation, MB_OK);
    Result := False;
    Exit;
  end;
  // the Windows Components check, once, on the way from the terms or the usage page (the components page is then shown only when needed)
  if ((CurPageID = TermsPage.ID) or (CurPageID = UsagePage.ID)) and (not CompChecked) and (not WizardSilent) then CheckShown;
  if (CurPageID = CompPage.ID) and WizardSilent then Exit;   // (never shown in a silent setup: PrepareToInstall checks)
  if CurPageID = CompPage.ID then begin
    if RestartNeeded then begin
      Result := False;
      if RestartForComponents then begin ClosingForRestart := True; WizardForm.Close; end;
      Exit;
    end;
    CompProblem := ''; CheckShown;
    Result := CompReady;
    if not Result then begin CompProblem := 'Still not ready.'; ShowComponents; end;
  end;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if ClosingForRestart then Confirm := False;   // Windows is restarting at the person's request: this installer opens again afterwards
end;

// the .ccs default and content type are removed only when they are still Classic Cart Studio's (a choice the person made stays)
procedure RemoveOwnValue(const Name, Ours: String);
var V: String;
begin
  if RegQueryStringValue(HKCU, 'Software\Classes\.ccs', Name, V) and (V = Ours) then RegDeleteValue(HKCU, 'Software\Classes\.ccs', Name);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var DataDir: String; ErrorCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    RemoveOwnValue('', 'ClassicCartStudio.Collection');
    RemoveOwnValue('Content Type', 'application/vnd.classiccartstudio.collection+zip');
  end;
  // after the uninstaller removed its own values and keys: the .ccs keys, and the parents of the Open With registration under
  // Applications\{#AppExe} (its SupportedTypes and shell\open\command keys are removed above), go only when nothing else is left in
  // them, deepest first; a key that still holds anything (another program's or the person's own values) is kept as it is
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\.ccs\OpenWithProgids');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\.ccs');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Applications\{#AppExe}\shell\open');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Applications\{#AppExe}\shell');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Applications\{#AppExe}');
  end;
  // the data folder is kept on purpose: say where it is, and offer to open it (nothing is deleted or uploaded)
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
  begin
    DataDir := ExpandConstant('{localappdata}') + '\ClassicCartStudio';
    if DirExists(DataDir) then
    begin
      if MsgBox('Classic Cart Studio was removed from this computer. Your collections, settings and games were not deleted.' + #13#10#13#10 +
                'They are still saved here:' + #13#10 + DataDir + #13#10#13#10 +
                'You can delete that folder yourself if you no longer need them. Open it now?', mbInformation, MB_YESNO) = IDYES then
        ShellExec('open', DataDir, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    end
    else
      MsgBox('Classic Cart Studio was removed from this computer.', mbInformation, MB_OK);
  end;
end;
