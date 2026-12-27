; Inno Setup script — Classic Cart Studio for Windows (per-user install, no administrator rights).
;   ISCC.exe /DAppVersion=0.15.10 /DEdition=offline|x64|arm64 /DSourceDir=..\..\build\dist\ClassicCartStudioBackend /DOutDir=..\..\build\release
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
; The record of the program files this Setup installs from SourceDir, written here while the script is compiled, from the very files the
; [Files] entries below pack (after the release workflow signed them): one UTF-8 line per file, "<SHA-256> <bytes> <path under the program
; folder>". The Setup carries it (ccs-setup-index.txt), and an update compares the installed files with it (PayloadCompare in the code).
; SourceDir's workbench\ folder (the release build's self-test copy) is not part of it: the Workbench this computer gets is installed on its own.
#define SourceAbs (Pos(":", SourceDir) > 0 ? SourceDir : AddBackslash(SourcePath) + SourceDir)
#ifndef PayloadIndexDir
  #define PayloadIndexDir "..\..\build\setup-payload"
#endif
#define PayloadIndexAbs (Pos(":", PayloadIndexDir) > 0 ? PayloadIndexDir : AddBackslash(SourcePath) + PayloadIndexDir)
#define PayloadIndex AddBackslash(PayloadIndexAbs) + "setup-index-" + Edition + ArchTestSuffix + ".txt"
#expr ForceDirectories(PayloadIndexAbs)
#if FileExists(PayloadIndex)
  #expr DeleteFileNow(PayloadIndex)
#endif
; the folders still to list (breadth first) and what was found; in a #sub, #expr changes these (a #define there would make its own)
#dim PayDirs[1024]
#define PayDirs[0] ""
#define PayDirCount 1
#define PayDirAt 0
#define PayFiles 0
#define PayBytes 0
#define PayFind 0
#define PayFound 0
#define PayName ""
#define PayRel ""
#define PaySize 0
#sub PayEntry
  #expr PayName = FindGetFileName(PayFind)
  #if PayName != "." && PayName != ".."
    #expr PayRel = PayDirs[PayDirAt] + PayName
    #if DirExists(AddBackslash(SourceAbs) + PayRel)
      #if PayDirAt > 0 || LowerCase(PayName) == "_internal"
        #if PayDirCount >= DimOf(PayDirs)
          #error SourceDir has more folders than the program files record allows (PayDirs)
        #endif
        #expr PayDirs[PayDirCount] = PayRel + "\"
        #expr PayDirCount = PayDirCount + 1
      #elif LowerCase(PayName) != "workbench"
        #expr Error("SourceDir has a folder the [Files] entries below do not install: " + PayName)
      #endif
    #else
      #expr PaySize = FileSize(AddBackslash(SourceAbs) + PayRel)
      #expr SaveStringToFile(PayloadIndex, GetSHA256OfFile(AddBackslash(SourceAbs) + PayRel) + " " + Str(PaySize) + " " + PayRel + NewLine, 1, 1)
      #expr PayFiles = PayFiles + 1
      #expr PayBytes = PayBytes + PaySize
    #endif
  #endif
#endsub
#sub PayFolder
  #for {PayFind = PayFound = FindFirst(AddBackslash(SourceAbs) + PayDirs[PayDirAt] + "*", faAnyFile); PayFound; PayFound = FindNext(PayFind)} PayEntry
  #if PayFind
    #expr FindClose(PayFind)
  #endif
#endsub
#for {PayDirAt = 0; PayDirAt < PayDirCount; PayDirAt++} PayFolder
#if PayFiles == 0
  #error SourceDir holds no program files
#endif
#pragma message "Program files record: " + Str(PayFiles) + " files, " + Str(PayBytes) + " bytes, " + PayloadIndex
; files of these kinds each get their own blocks in [Files] (pictures and music stored as they are, packages and sound compressed apart)
#define PayApart "*.jpg,*.jpeg,*.png,*.gif,*.webp,*.m4a,*.mp3,*.wav,*.zip"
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
; Every word a person reads comes from the one message source (locales/contract; tools/l10n/generate.py writes installer-l10n.iss, included
; below): {cm:...} in the sections and CustomMessage() in the code. The Setup directives and Setup's own message overrides take no {cm:...},
; so they read the same generated file while this script is compiled (Msg below; Windows' INI reader, so those messages are plain ASCII); a
; missing one stops the build.
#define L10nFile AddBackslash(SourcePath) + "installer-l10n.iss"
#define Msg(str Name) Local[0] = ReadIni(L10nFile, "CustomMessages", "english." + Name, ""), Local[0] == "" ? Error("installer-l10n.iss has no message " + Name) : Local[0]
; this release's channel, "preview" or "production": the repository's CHANNEL file, the one the app is built with (App.Channel), unless the
; build passes /DChannel. The window's title names it as the app's title does (SetupCaption in the code); anything else stops the build.
#ifndef Channel
  #define ChannelFile AddBackslash(SourcePath) + "..\..\CHANNEL"
  #if !FileExists(ChannelFile)
    #error the repository's CHANNEL file is missing
  #endif
  #define ChannelHandle FileOpen(ChannelFile)
  #define Channel Trim(FileRead(ChannelHandle))
  #expr FileClose(ChannelHandle)
#endif
; (ISPP's == ignores case; Pos does not: exactly "preview" or "production", as the app reads it)
#if !(Channel == "preview" && Pos("preview", Channel) == 1) && !(Channel == "production" && Pos("production", Channel) == 1)
  #error CHANNEL must be preview or production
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
; this edition's own description (the Setup file's properties and Task Manager)
VersionInfoDescription={#Msg("setup_installer_file_description_" + Edition)}
VersionInfoProductName={#AppName}

[Messages]
; every page in plain words (no technical terms anywhere in the installer)
; the window's title is set in the code before the wizard shows (SetupCaption: the app's own title form, with its dash and the channel);
; this is only the program's name
SetupWindowTitle=%1
WelcomeLabel1={#Msg("setup_installer_welcome_title")}
WelcomeLabel2={#Msg("setup_installer_welcome_text")}
ClickNext={#Msg("setup_installer_welcome_click_next")}
ExitSetupTitle={#Msg("setup_installer_exit_title")}
ExitSetupMessage={#Msg("setup_installer_exit_text")}
WizardSelectTasks={#Msg("setup_installer_shortcuts_title")}
SelectTasksDesc={#Msg("setup_installer_shortcuts_subtitle")}
SelectTasksLabel2={#Msg("setup_installer_shortcuts_text")}
WizardPreparing={#Msg("setup_installer_preparing_title")}
PreparingDesc={#Msg("setup_installer_preparing_subtitle")}
ApplicationsFound={#Msg("setup_installer_app_open")}
ApplicationsFound2={#Msg("setup_installer_app_open")}
CloseApplications={#Msg("setup_installer_close_for_me")}
DontCloseApplications={#Msg("setup_installer_dont_close")}
WizardInstalling={#Msg("setup_installer_installing_title")}
InstallingLabel={#Msg("setup_installer_installing_text")}
StatusClosingApplications={#Msg("setup_installer_status_closing")}
StatusCreateDirs={#Msg("setup_installer_status_getting_ready")}
StatusExtractFiles={#Msg("setup_installer_status_copying")}
StatusCreateIcons={#Msg("setup_installer_status_shortcuts")}
StatusCreateIniEntries={#Msg("setup_installer_status_finishing")}
StatusCreateRegistryEntries={#Msg("setup_installer_status_finishing")}
StatusRegisterFiles={#Msg("setup_installer_status_finishing")}
StatusSavingUninstall={#Msg("setup_installer_status_finishing")}
StatusRunProgram={#Msg("setup_installer_status_finishing")}
StatusRestartingApplications={#Msg("setup_installer_status_starting")}
StatusRollback={#Msg("setup_installer_status_undoing")}
FinishedHeadingLabel={#Msg("setup_installer_finished_title")}
FinishedLabel={#Msg("setup_installer_finished_text")}
FinishedLabelNoIcons={#Msg("setup_installer_finished_text")}
ClickFinish={#Msg("setup_installer_finished_click_finish")}
UninstallAppFullTitle={#Msg("setup_installer_uninstall_window_title")}
ConfirmUninstall={#Msg("setup_installer_uninstall_confirm")}
UninstallStatusLabel={#Msg("setup_installer_uninstall_status")}
; Inno Setup shows WindowsVersionNotSupported (not OnlyOnTheseArchitectures) when this computer's processor is not one this Setup allows, so
; each edition's two messages say the same whole thing: which PCs it is for and which download fits the other kind
OnlyOnTheseArchitectures={#Msg("setup_installer_wrong_pc_" + Edition)}
WindowsVersionNotSupported={#Msg("setup_installer_wrong_pc_" + Edition)}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

#include "installer-l10n.iss"

[Tasks]
; checked unless the person unchecked it in an earlier installation
Name: "desktopicon"; Description: "{cm:setup_installer_desktop_task}"

[Files]
; FIRST, the small files the pages need before anything is installed (extracted for them): with solid compression a file is reached only
; after everything before it is unpacked, so placed after the program they held the first page back for about 20 s.
; the wordmark at every display scale: the page header loads the one drawn for this display's scale (ShowWordmark)
Source: "..\publish\assets\installer\wizard-wordmark-*.png"; Flags: dontcopy
; the Rance9 wordmark at every display scale (tools/publish/make_setup_logo.py): the lower left of every page loads the one for this display (ShowRanceLogo)
Source: "..\publish\assets\installer\rance9-logo-*.png"; Flags: dontcopy
; the CCS cart (the same app.ico as the program and this Setup file): Setup's own window takes it at this display's sizes (ShowWindowIcons)
Source: "..\publish\assets\app.ico"; DestName: "ccs-setup.ico"; Flags: dontcopy
; the record of the program files (PayloadIndex above): an update reads it before anything is installed (PayloadCompare)
Source: "{#PayloadIndex}"; DestName: "ccs-setup-index.txt"; Flags: dontcopy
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
; the program: the files beside ClassicCartStudio.exe and its _internal folder (SourceDir's workbench\ folder holds the x64 Workbench only
; for the release build's self-test: the one for this computer comes next). Every file is installed unless an update found its very bytes
; already in place (PayloadNeeded). Each part below starts its own compressed block (solidbreak), so reaching a file never means unpacking a
; part that has nothing to install; pictures and recorded music are already compressed and stored as they are (nocompression), so
; passing over them only reads them. The packages still shrink by about a tenth, so they keep their own compressed block. The record above
; lists exactly these files (an unexpected folder in SourceDir stops the build).
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion solidbreak; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*"; Excludes: "\site\*,{#PayApart}"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\site\*"; Excludes: "{#PayApart}"; DestDir: "{app}\_internal\site"; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.wav"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs solidbreak skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.jpg"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs nocompression solidbreak skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.png"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs nocompression solidbreak skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.jpeg"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs nocompression skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.gif"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs nocompression skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.webp"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs nocompression skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.m4a"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs nocompression solidbreak skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.mp3"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs nocompression skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
Source: "{#SourceDir}\_internal\*.zip"; DestDir: "{app}\_internal"; Flags: ignoreversion recursesubdirs solidbreak skipifsourcedoesntexist; Check: PayloadNeeded; AfterInstall: PayloadCopied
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
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\ClassicCartStudio.ico"; Comment: "{cm:setup_installer_shortcut_comment}"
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
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection"; ValueType: string; ValueName: ""; ValueData: "{cm:setup_installer_file_type}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection"; ValueType: string; ValueName: "FriendlyTypeName"; ValueData: "{cm:setup_installer_file_type}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection\shell\open"; ValueType: string; ValueName: ""; ValueData: "{cm:setup_installer_open_with}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\ClassicCartStudio.Collection\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\.ccs"; ValueType: string; ValueName: ""; ValueData: "ClassicCartStudio.Collection"; Flags: createvalueifdoesntexist
Root: HKCU; Subkey: "Software\Classes\.ccs"; ValueType: string; ValueName: "Content Type"; ValueData: "application/vnd.classiccartstudio.collection+zip"; Flags: createvalueifdoesntexist
Root: HKCU; Subkey: "Software\Classes\.ccs\OpenWithProgids"; ValueType: string; ValueName: "ClassicCartStudio.Collection"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".ccs"; ValueData: ""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:setup_installer_start_now}"; Flags: nowait postinstall skipifsilent
; an update the app started (Update Now): quiet, so it starts the app again itself
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: UpdateRunQuiet

[InstallDelete]
; the Start menu folder of earlier versions (app shortcut + website shortcut): replaced by the single entry above
Type: files; Name: "{userprograms}\Classic Cart Studio\Classic Cart Studio.lnk"
Type: files; Name: "{userprograms}\Classic Cart Studio\Classic Cart Studio website.url"
Type: dirifempty; Name: "{userprograms}\Classic Cart Studio"
; (the bundled program files in {app}\_internal, the interface, library and artwork, are no longer removed as a whole here: an update keeps
; each file whose bytes already match this version, installs the rest, and then removes the files this version does not have, so no
; file an earlier version carried lingers; PayloadCompare and PayloadSweep in the code. User data is not in {app}: it stays in
; %LOCALAPPDATA%\ClassicCartStudio.)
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
  LOGO_W = 60; LOGO_H = 30;   // the Rance9 wordmark's picture at 100 % (tools/publish/make_setup_logo.py LOGO_W, LOGO_H draws it at every scale)
  RANCE9_SITE = 'https://rance9.com';
  HORIZON_PCT = 80;   // the background's glowing horizon line, in percent of the window's height (make_installer_art.py back()): no words reach it
  // where the usage box starts unchecked: the EU, the EEA (Iceland, Liechtenstein, Norway), the UK and Switzerland, with their European
  // territories, by Windows region (ISO 3166 code) or by Windows time zone
  OPTIN_REGIONS = ',AT,BE,BG,HR,CY,CZ,DK,EE,FI,FR,DE,GR,HU,IE,IT,LV,LT,LU,MT,NL,PL,PT,RO,SK,SI,ES,SE,IS,LI,NO,GB,CH,GF,GP,MQ,RE,YT,MF,AX,GI,JE,GG,IM,';
  OPTIN_ZONES = ',GMT Standard Time,Greenwich Standard Time,W. Europe Standard Time,Central Europe Standard Time,Romance Standard Time,Central European Standard Time,GTB Standard Time,FLE Standard Time,Azores Standard Time,';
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
function LoadImageW(Inst: Longint; Name: String; ImgType: Longint; CX, CY: Integer; Flags: Longint): Longint; external 'LoadImageW@user32.dll stdcall';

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
  if GetSaveFileName(FmtMessage(CustomMessage('setup_installer_terms_save_title'), [TermsShow.Text]), F, ExpandConstant('{userdocs}'),
      CustomMessage('setup_installer_save_filter_text') + '|*.txt|' + CustomMessage('setup_installer_save_filter_all') + '|*.*', 'txt') then
    if not CopyFile(ExpandConstant('{tmp}\') + TermsFiles[TermsShow.ItemIndex], F, False) then
      MsgBox(CustomMessage('setup_installer_terms_save_failed'), mbError, MB_OK);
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

var RanceLogo: TBitmapButton;

procedure RanceLogoClick(Sender: TObject);   // the Rance9 wordmark: rance9.com in the person's default browser (as the person, never elevated)
var Code: Integer;
begin
  ShellExecAsOriginalUser('open', RANCE9_SITE, '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

// the logo has the keyboard focus: Enter opens rance9.com, as Space and a click do (NextButtonClick), and the page stays as it is. Without
// this, Enter there would press the page's own forward button (Install, on the Shortcuts page).
function RanceLogoEnter: Boolean;
begin
  Result := (not WizardSilent) and (RanceLogo <> nil) and (WizardForm.ActiveControl = RanceLogo);
  if Result then RanceLogoClick(RanceLogo);
end;

procedure ShowRanceLogo;   // the Rance9 wordmark at the lower left of every page, level with Cancel: the picture drawn for this display's scale,
var Logo: TBitmapButton; W, H, Pct, I, Margin: Integer; F: String; Scales: array[0..5] of Integer;   // at its own proportions, from the setup's own files
begin
  W := ScaleX(LOGO_W); H := ScaleY(LOGO_H);
  Scales[0] := 100; Scales[1] := 125; Scales[2] := 150; Scales[3] := 175; Scales[4] := 200; Scales[5] := 250; Pct := 250;
  for I := 0 to 5 do
    if (LOGO_W * Scales[I] + 50) div 100 >= W then begin Pct := Scales[I]; Break; end;   // the smallest drawn at least this wide
  F := 'rance9-logo-' + IntToStr(Pct) + '.png'; ExtractTemporaryFile(F);
  Logo := TBitmapButton.Create(WizardForm);
  Logo.Parent := WizardForm; Logo.Stretch := True; Logo.Center := True; Logo.PngImage.LoadFromFile(ExpandConstant('{tmp}\' + F));
  Logo.Width := W + 4; Logo.Height := H + 4;   // the button keeps a 2-pixel margin around its picture for the keyboard focus frame
  Margin := WizardForm.ClientWidth - (WizardForm.CancelButton.Left + WizardForm.CancelButton.Width);   // Setup's own margin at the right, mirrored
  Logo.Left := Margin - 2; Logo.Top := WizardForm.CancelButton.Top + (WizardForm.CancelButton.Height - Logo.Height) div 2;
  if Logo.Top + Logo.Height > WizardForm.ClientHeight then Logo.Top := WizardForm.ClientHeight - Logo.Height;   // never cut at the window's bottom
  Logo.Anchors := [akLeft, akBottom];
  Logo.Caption := CustomMessage('setup_installer_logo_link'); Logo.Hint := Logo.Caption; Logo.ShowHint := True; Logo.Cursor := crHand;
  Logo.OnClick := @RanceLogoClick;
  RanceLogo := Logo;
end;

procedure UsageDetailsClick(Sender: TObject);   // "View Details": the bundled text, offline
var F: TSetupForm; M: TNewMemo; B: TNewButton;
begin
  F := CreateCustomForm(ScaleX(560), ScaleY(440), False, True);
  try
    F.Caption := CustomMessage('setup_installer_usage_details_title');
    F.ClientWidth := WizardForm.ClientWidth; F.ClientHeight := WizardForm.ClientHeight;
    F.Position := poDesigned; F.Left := WizardForm.Left + (WizardForm.Width - F.Width) div 2; F.Top := WizardForm.Top + (WizardForm.Height - F.Height) div 2;   // the setup's own size, over it (at 200% scaling the requested size came out about 2.5 times larger)
    B := TNewButton.Create(F); B.Parent := F; B.Caption := CustomMessage('setup_installer_usage_details_close'); B.Width := ScaleX(90); B.Height := ScaleY(26);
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
  UsagePage := CreateCustomPage(TermsPage.ID, CustomMessage('setup_installer_usage_title'), CustomMessage('setup_installer_usage_subtitle'));
  UsageBox := TNewCheckListBox.Create(UsagePage);
  UsageBox.Parent := UsagePage.Surface; UsageBox.Left := 0; UsageBox.Top := 0; UsageBox.Width := UsagePage.SurfaceWidth; UsageBox.Height := ScaleY(22);
  UsageBox.Flat := True; UsageBox.BorderStyle := bsNone; UsageBox.ParentColor := True; RoomyChecks(UsageBox);
  UsageBox.WantTabs := True;   // a plain check box on the page: no list background or selection bar on the dark style (as the terms' agreement)
  UsageBox.AddCheckBox(CustomMessage('setup_installer_usage_choice'), '', 0, UsageStartsChecked, True, False, False, nil);   // checked, or unchecked where opt-in applies (see above)
  FitCheckRow(UsageBox, CustomMessage('setup_installer_usage_choice'));   // as tall as its words wrap (a one-line row cut them off)
  Desc := TNewStaticText.Create(UsagePage);
  Desc.Parent := UsagePage.Surface; Desc.Left := LabelIndent; Desc.Top := UsageBox.Top + UsageBox.Height + ScaleY(6); Desc.Width := UsagePage.SurfaceWidth - LabelIndent; Desc.WordWrap := True; Desc.AutoSize := True;
  Desc.Caption := CustomMessage('setup_installer_usage_text');
  More := TNewButton.Create(UsagePage);
  More.Parent := UsagePage.Surface; More.Caption := CustomMessage('setup_installer_usage_view_details'); More.Width := ScaleX(150); More.Height := ScaleY(26);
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
  CompPage: TWizardPage; CompIntro, CompNet, CompWv, CompNote: TNewStaticText; CompInstall, CompManual: TNewButton; CompUrl: TNewEdit; ManualNote: String;
  CompNoteTop: Integer;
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
  if RuntimeLog <> '' then Result := ' ' + FmtMessage(CustomMessage('setup_installer_log_note'), [ExtractFileName(UsageDataDir)]);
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
  Busy(CustomMessage('setup_installer_checking_title'), FmtMessage(CustomMessage('setup_installer_checking_text'), [NetName]));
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
    CompProblem := CustomMessage('setup_installer_webview2_not_matching'); Exit;
  end;
#if Edition == "offline"
  Busy(CustomMessage('setup_installer_adding_webview2_title'), CustomMessage('setup_installer_adding_webview2_text_offline'));
#else
  Busy(CustomMessage('setup_installer_adding_webview2_title'), CustomMessage('setup_installer_adding_webview2_text_download'));
#endif
  try
    if not Exec(ExpandConstant('{tmp}\') + F, '/silent /install', ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
  finally
    NotBusy;
  end;
  CompLog('{"install":"webview2","file":"' + F + '","pinned":true,"exit":' + IntToStr(Code) + '}');
  if Code = 0 then begin Result := True; Exit; end;
  if NetError(Code) then
    CompProblem := CustomMessage('setup_installer_webview2_download_failed')
  else
#if Edition == "offline"
    CompProblem := CustomMessage('setup_installer_webview2_stopped') + RuntimeLogNote;
#else
    CompProblem := CustomMessage('setup_installer_webview2_stopped_download') + RuntimeLogNote;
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
  if F = '' then begin CompProblem := CustomMessage('setup_installer_netfx_not_carried'); Exit; end;
  ExtractTemporaryFile(F);
  if not PinnedOk(F, Sha) then begin
    CompLog('{"install":"netfx","file":"' + F + '","pinned":false}');
    CompProblem := CustomMessage('setup_installer_netfx_not_matching'); Exit;
  end;
#if Edition == "offline"
  Busy(FmtMessage(CustomMessage('setup_installer_adding_netfx_title'), [NetName]), CustomMessage('setup_installer_adding_netfx_text_offline'));
#else
  Busy(FmtMessage(CustomMessage('setup_installer_adding_netfx_title'), [NetName]), CustomMessage('setup_installer_adding_netfx_text_download'));
#endif
  try
    Started := ShellExec('', ExpandConstant('{tmp}\') + F, '/passive /norestart', ExpandConstant('{tmp}'), SW_SHOWNORMAL, ewWaitUntilTerminated, Code);
  finally
    NotBusy;
  end;
  CompLog('{"install":"netfx","file":"' + F + '","pinned":true,"started":' + JsonBool(Started) + ',"code":' + IntToStr(Code) + '}');
  if not Started then begin
    if Code = 1223 then CompProblem := CustomMessage('setup_installer_netfx_permission_declined')
    else CompProblem := FmtMessage(CustomMessage('setup_installer_netfx_not_started'), [SysErrorMessage(Code)]);
    Exit;
  end;
  if GetEnv('CCS_SETUP_SIMULATE_RESTART') = '1' then begin RestartNeeded := True; Result := True; CompLog('{"simulated":"restart"}'); Exit; end;
  case Code of
    0: Result := True;
    1641, 3010: begin RestartNeeded := True; Result := True; end;
    1602: CompProblem := CustomMessage('setup_installer_netfx_cancelled');
    5100: CompProblem := FmtMessage(CustomMessage('setup_installer_netfx_requirements'), [NetName]) + RuntimeLogNote;
  else
    if NetError(Code) then
      CompProblem := FmtMessage(CustomMessage('setup_installer_netfx_download_failed'), [NetName])
    else
#if Edition == "offline"
      CompProblem := CustomMessage('setup_installer_netfx_stopped') + RuntimeLogNote;
#else
      CompProblem := CustomMessage('setup_installer_netfx_stopped_download') + RuntimeLogNote;
#endif
  end;
end;

function StateWords(S: Integer): String;
begin
  case S of
    ST_READY: Result := CustomMessage('setup_installer_state_ready');
    ST_MISSING: Result := CustomMessage('setup_installer_state_missing');
    ST_BROKEN: Result := CustomMessage('setup_installer_state_broken');
  else
    if RestartNeeded then Result := CustomMessage('setup_installer_state_waiting_restart') else Result := FmtMessage(CustomMessage('setup_installer_state_waiting_netfx'), [NetName]);
  end;
end;

procedure ShowComponents;   // the page's words and buttons for what is there now
var Note: String; CanInstall: Boolean;
begin
  // a damaged Workbench in this Setup is told alone: Setup then checks neither component, so their rows (and the subtitle about them)
  // would not describe this computer
  CompIntro.Visible := not WbDamaged; CompNet.Visible := not WbDamaged; CompWv.Visible := not WbDamaged;
  if WbDamaged then CompNote.Top := 0 else CompNote.Top := CompNoteTop;
  if WbDamaged then WizardForm.PageDescriptionLabel.Caption := '' else WizardForm.PageDescriptionLabel.Caption := CompPage.Description;
  CompNet.Caption := FmtMessage(CustomMessage('setup_installer_component_netfx'), [NetName, StateWords(NetState)]);
  if RestartNeeded then CompNet.Caption := FmtMessage(CustomMessage('setup_installer_component_netfx_restart'), [NetName]);
  CompWv.Caption := FmtMessage(CustomMessage('setup_installer_component_webview2'), [StateWords(WvState)]);
  CanInstall := False; CompManual.Visible := True; CompManual.Caption := CustomMessage('setup_installer_button_download_page');
  WizardForm.NextButton.Caption := CustomMessage('setup_installer_button_continue');
  if RestartNeeded then begin
    if ResumeFailed then
      Note := FmtMessage(CustomMessage('setup_installer_restart_needed'), [NetName]) + #13#10#13#10 + CustomMessage('setup_installer_restart_retry')
    else
      Note := FmtMessage(CustomMessage('setup_installer_restart_needed'), [NetName]) + #13#10#13#10 + CustomMessage('setup_installer_restart_hint');
    CompManual.Visible := False; WizardForm.NextButton.Caption := CustomMessage('setup_installer_button_restart_now');
  end else if WbDamaged then begin
    Note := CustomMessage('setup_installer_workbench_damaged'); CompManual.Visible := False;
  end else if NetState = ST_MISSING then begin
    if NetInstallable then begin
      CanInstall := True;
      Note := CustomMessage('setup_installer_netfx_missing_hint');
    end else begin
      Note := FmtMessage(CustomMessage('setup_installer_netfx_missing_windows_update'), [NetName]);
      CompManual.Caption := CustomMessage('setup_installer_button_windows_update');
    end;
  end else if NetState = ST_BROKEN then
    Note := FmtMessage(CustomMessage('setup_installer_netfx_broken_hint'), [NetName])
  else if WvState = ST_MISSING then begin
    CanInstall := True;
#if Edition == "offline"
    Note := CustomMessage('setup_installer_webview2_missing_hint_offline');
#else
    Note := CustomMessage('setup_installer_webview2_missing_hint_download');
#endif
  end else if WvState = ST_BROKEN then
    Note := CustomMessage('setup_installer_webview2_broken_hint')
  else begin
    Note := CustomMessage('setup_installer_components_ready'); CompManual.Visible := False;
  end;
  if CompProblem <> '' then Note := CompProblem + #13#10#13#10 + Note;
  if ManualNote <> '' then Note := Note + #13#10#13#10 + ManualNote;   // last, right above the address box
  CompNote.Caption := Note;
  CompInstall.Visible := CanInstall;
  if CompProblem <> '' then CompInstall.Caption := CustomMessage('setup_installer_button_try_again') else CompInstall.Caption := CustomMessage('setup_installer_button_install_for_me');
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
        CompProblem := FmtMessage(CustomMessage('setup_installer_netfx_still_not_ready'), [NetName]) + RuntimeLogNote;
    end;
  end;
  if (not RestartNeeded) and (NetState = ST_READY) and (WvState = ST_MISSING) and (CompProblem = '') then begin
    if InstallWebView2 then CheckShown;
    if (CompProblem = '') and (WvState <> ST_READY) then CompProblem := CustomMessage('setup_installer_webview2_still_not_ready') + RuntimeLogNote;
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
      ManualNote := FmtMessage(CustomMessage('setup_installer_windows_update_not_opened'), [SysErrorMessage(Code)])
    else begin
      ManualNote := FmtMessage(CustomMessage('setup_installer_page_not_opened'), [SysErrorMessage(Code)]);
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
  if MsgBox(CustomMessage('setup_installer_restart_confirm'), mbConfirmation, MB_YESNO) <> IDYES then begin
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
    CompProblem := CustomMessage('setup_installer_restart_not_arranged');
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
  CompProblem := CustomMessage('setup_installer_restart_refused');
  ShowComponents;
end;

procedure CreateComponentsPage;
var W: Integer;
begin
  CompPage := CreateCustomPage(UsagePage.ID, CustomMessage('setup_installer_components_title'), CustomMessage('setup_installer_components_subtitle'));
  W := CompPage.SurfaceWidth;
  CompIntro := TNewStaticText.Create(CompPage); CompIntro.Parent := CompPage.Surface; CompIntro.Left := 0; CompIntro.Top := 0; CompIntro.Width := W; CompIntro.WordWrap := True; CompIntro.AutoSize := True;
  CompIntro.Caption := CustomMessage('setup_installer_components_intro');
  CompNet := TNewStaticText.Create(CompPage); CompNet.Parent := CompPage.Surface; CompNet.Left := ScaleX(12); CompNet.Top := CompIntro.Top + CompIntro.Height + ScaleY(10); CompNet.AutoSize := True;
  CompNet.Font.Style := [fsBold];
  CompWv := TNewStaticText.Create(CompPage); CompWv.Parent := CompPage.Surface; CompWv.Left := ScaleX(12); CompWv.Top := CompNet.Top + ScaleY(22); CompWv.AutoSize := True;
  CompWv.Font.Style := [fsBold];
  CompNote := TNewStaticText.Create(CompPage); CompNote.Parent := CompPage.Surface; CompNote.Left := 0; CompNoteTop := CompWv.Top + ScaleY(32); CompNote.Top := CompNoteTop; CompNote.Width := W;
  CompNote.WordWrap := True; CompNote.AutoSize := True;
  CompInstall := TNewButton.Create(CompPage); CompInstall.Parent := CompPage.Surface; CompInstall.Left := 0; CompInstall.Width := ScaleX(140); CompInstall.Height := ScaleY(26);
  CompInstall.OnClick := @CompInstallClick;
  CompManual := TNewButton.Create(CompPage); CompManual.Parent := CompPage.Surface; CompManual.Width := ScaleX(210); CompManual.Height := ScaleY(26);
  CompManual.OnClick := @CompManualClick;
  CompUrl := TNewEdit.Create(CompPage); CompUrl.Parent := CompPage.Surface; CompUrl.Left := 0; CompUrl.Width := W; CompUrl.ReadOnly := True; CompUrl.Visible := False;
  CompUrl.TabOrder := 2;
  CompInstall.TabOrder := 0; CompManual.TabOrder := 1;
  RuntimePage := CreateOutputMarqueeProgressPage(CustomMessage('setup_installer_components_title'), CustomMessage('setup_installer_components_subtitle'));
end;

// a silent setup (and a last check before anything is installed): no page, no question
function ComponentsSilent: String;
begin
  Result := '';
  if not CompChecked then CheckComponents;
  if (not RestartNeeded) and (NetState = ST_READY) and (WvState = ST_MISSING) then begin InstallWebView2; CheckComponents; end;
  if CompReady then Exit;
  if RestartNeeded then Result := FmtMessage(CustomMessage('setup_installer_silent_restart_needed'), [NetName])
  else if WbDamaged then Result := CustomMessage('setup_installer_workbench_damaged')
  else if (NetState = ST_MISSING) and NetInstallable then Result := FmtMessage(CustomMessage('setup_installer_silent_netfx_missing'), [NetName, NetPage])
  else if NetState = ST_MISSING then Result := FmtMessage(CustomMessage('setup_installer_silent_netfx_windows_update'), [NetName])
  else if NetState = ST_BROKEN then Result := FmtMessage(CustomMessage('setup_installer_silent_netfx_broken'), [NetName])
  else Result := CustomMessage('setup_installer_silent_webview2');
  Result := Result + RuntimeLogNote;
end;

// ---- CCS Console Workbench (installed with Classic Cart Studio, its own program): while its installed window is open or any console task
// runs (WorkbenchMutexes), Setup and the uninstaller change nothing and end nothing. They ask the person to close Workbench once its task has
// finished (OK checks again, Cancel stops without changes); a silent setup stops without changes. An update the app started (Studio has
// already closed itself) starts Studio again when it stops, so the person is not left without it.
function WorkbenchOpen: Boolean;
begin
  Result := CheckForMutexes('{#WorkbenchMutexes}');
end;

function WorkbenchClosed(Silent: Boolean): Boolean;   // True once nothing of the Workbench runs; False: the person (or a silent run) stopped
begin
  Result := True;
  while WorkbenchOpen do begin
    if Silent or (MsgBox(CustomMessage('setup_installer_workbench_open'), mbInformation, MB_OKCANCEL) <> IDOK) then begin Result := False; Exit; end;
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
    Result := CustomMessage('setup_installer_not_changed_workbench_open');
    Exit;
  end;
  if WizardSilent and (ExpandConstant('{param:CCSUPDATE|0}') <> '1') and (not NoCloseApplications) and (not CloseStudioForUpdate(False)) then begin
    Result := CustomMessage('setup_installer_not_changed_still_open');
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
    SuppressibleMsgBox(CustomMessage('setup_installer_arm_windows_too_old'), mbInformation, MB_OK, IDOK);
    Result := False;
    Exit;
  end;
  if UpdateRun then begin
    I := 0;
    while CheckForMutexes('Local\ClassicCartStudio.Main') and (I < 120) do begin Sleep(500); I := I + 1; end;
    if CheckForMutexes('Local\ClassicCartStudio.Main') then begin
      if not WizardSilent then MsgBox(CustomMessage('setup_installer_update_close_studio'), mbInformation, MB_OK);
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

// ---- The program files on an update: only what is new or changed is copied. The Setup carries the record of its program files
// (ccs-setup-index.txt: each file's path, size and SHA-256, written from SourceDir while the Setup was built). Just before anything is
// installed (ssInstall), each of them is compared with the file in the program folder: one of the same size whose SHA-256 matches stays
// exactly as it is (not copied; its date unchanged); one that is missing, of another size, with other bytes or that cannot be read is
// installed (PayloadNeeded, the program's [Files] entries' Check). Only the bytes decide: never a name, a date, a version or an earlier
// record. A first installation finds nothing in place and copies everything. Once everything is installed (ssPostInstall), each file in
// {app}\_internal that this version's record does not name is removed (PayloadSweep): Setup owns that whole folder (earlier Setups removed it
// before every installation, and the uninstaller removes it as a whole), so an installation from before the record is handled the
// same way. Nothing outside {app}\_internal is removed, nothing is followed through a link, and nothing is compared or removed when the
// record cannot be read (everything is then installed, as before). The log says how many files were kept and copied, and their sizes, the
// pictures among them, the files removed, and how long checking and installing took.
const
  PAY_BUCKETS = 65521;   // the record's lookup table (paths are looked up for every program file several times)
  PAY_UI_MS = 100;       // the status line and the progress bar change at most this often
var
  PayPath, PayLow, PaySha: array of String; PaySize: array of Int64; PayNeed: array of Boolean; PayNext, PayHead: array of Integer;
  PayCount: Integer; PayLoaded, PayCompared: Boolean; PayApp: String; PayUiAt, PayCheckMs, PayCopyAt: Cardinal;
  PayKept, PayNeeded, PayCopied, PayPicKept, PayPicNeeded, PayPicCopied, PayGone, PayGoneFailed: Integer;
  PayTotalBytes, PayKeptBytes, PayNeededBytes, PayCopiedBytes, PayPicKeptBytes, PayPicNeededBytes, PayPicCopiedBytes, PayGoneBytes: Int64;

type
  TPayMsg = record Wnd: HWND; Message: Cardinal; WParam, LParam: Longint; Time: Cardinal; X, Y: Longint; Priv: Cardinal; end;

function GetTickCount: Cardinal; external 'GetTickCount@kernel32.dll stdcall';
function PeekMessageW(var Msg: TPayMsg; Wnd: HWND; First, Last, Remove: Cardinal): Boolean; external 'PeekMessageW@user32.dll stdcall';
function TranslateMessage(var Msg: TPayMsg): Boolean; external 'TranslateMessage@user32.dll stdcall';
function DispatchMessageW(var Msg: TPayMsg): Longint; external 'DispatchMessageW@user32.dll stdcall';

function PayNum(N: Int64): String;   // 4,566
begin
  Result := IntToStr(N);
  if Length(Result) > 3 then Result := PayNum(N div 1000) + ',' + Copy(IntToStr(1000 + (N mod 1000)), 2, 3);
end;

function PayMB(Bytes: Int64): String;   // decimal megabytes (1 MB = 1,000,000 bytes), one decimal: 370.5
var Tenths: Int64;
begin
  Tenths := (Bytes + 50000) div 100000;
  Result := PayNum(Tenths div 10) + '.' + IntToStr(Tenths mod 10);
end;

function PayPicture(const Rel: String): Boolean;   // the pictures (the catalog's covers and screens, the artwork)
var E: String;
begin
  E := Lowercase(ExtractFileExt(Rel));
  Result := (E = '.jpg') or (E = '.jpeg') or (E = '.png') or (E = '.gif') or (E = '.webp');
end;

function PayHash(const Low: String): Integer;
var I: Integer;
begin
  Result := 0;
  for I := 1 to Length(Low) do Result := (Result * 31 + Ord(Low[I])) mod PAY_BUCKETS;
end;

function PayFind(const Rel: String): Integer;   // the record's entry for a path under the program folder (any case, as Windows), -1 when none
var I: Integer; Low: String;
begin
  Result := -1;
  if (not PayLoaded) or (Rel = '') then Exit;
  Low := AnsiLowercase(Rel);
  I := PayHead[PayHash(Low)] - 1;
  while I >= 0 do begin
    if PayLow[I] = Low then begin Result := I; Exit; end;
    I := PayNext[I] - 1;
  end;
end;

function PayRelOf(const Dest: String): String;   // a path in the program folder as the record names it ('' when it is not in that folder)
begin
  Result := '';
  if (PayApp <> '') and (Length(Dest) > Length(PayApp)) and (CompareText(Copy(Dest, 1, Length(PayApp)), PayApp) = 0) then
    Result := Copy(Dest, Length(PayApp) + 1, Length(Dest));
end;

procedure PayloadLoad;   // the record this Setup carries; on any doubt nothing is loaded (everything is then installed and nothing removed)
var Lines: TArrayOfString; I, N, P, H: Integer; L, Rest: String; Size: Int64;
begin
  PayLoaded := False; PayCount := 0; PayTotalBytes := 0;
  try
    ExtractTemporaryFile('ccs-setup-index.txt');
    if not LoadStringsFromFile(ExpandConstant('{tmp}\ccs-setup-index.txt'), Lines) then RaiseException('it could not be read');
    N := GetArrayLength(Lines);
    SetArrayLength(PayPath, N); SetArrayLength(PayLow, N); SetArrayLength(PaySha, N); SetArrayLength(PaySize, N);
    SetArrayLength(PayNeed, N); SetArrayLength(PayNext, N); SetArrayLength(PayHead, PAY_BUCKETS);
    for I := 0 to N - 1 do begin
      L := Lines[I];
      if (Length(L) > 0) and (L[1] = #$FEFF) then Delete(L, 1, 1);
      if L = '' then Continue;
      // "<SHA-256> <bytes> <path>"
      Rest := Copy(L, 66, Length(L)); P := Pos(' ', Rest);
      if (Length(L) < 68) or (L[65] <> ' ') or (P < 2) then RaiseException('line ' + IntToStr(I + 1) + ' is damaged');
      Size := StrToInt64Def(Copy(Rest, 1, P - 1), -1);
      if Size < 0 then RaiseException('line ' + IntToStr(I + 1) + ' is damaged');
      PaySha[PayCount] := Copy(L, 1, 64); PaySize[PayCount] := Size; PayNeed[PayCount] := True;
      PayPath[PayCount] := Copy(Rest, P + 1, Length(Rest)); PayLow[PayCount] := AnsiLowercase(PayPath[PayCount]);
      if PayFind(PayPath[PayCount]) >= 0 then RaiseException('it names ' + PayPath[PayCount] + ' twice');
      H := PayHash(PayLow[PayCount]); PayNext[PayCount] := PayHead[H]; PayHead[H] := PayCount + 1;
      PayTotalBytes := PayTotalBytes + Size;
      PayCount := PayCount + 1;
      PayLoaded := True;   // (PayFind looks only at the entries already in)
    end;
  except
    Log('Program files: this Setup''s record cannot be used (' + GetExceptionMessage + '): every file is installed and nothing is removed');
    PayLoaded := False; PayCount := 0;
    Exit;
  end;
  PayLoaded := PayCount > 0;
  Log('Program files: this version has ' + PayNum(PayCount) + ' files, ' + IntToStr(PayTotalBytes) + ' bytes');
end;

procedure PayloadPump;   // the window keeps answering and drawing while files are checked (Cancel is unavailable meanwhile)
var M: TPayMsg;
begin
  while PeekMessageW(M, 0, 0, 0, 1) do begin   // PM_REMOVE
    TranslateMessage(M);
    DispatchMessageW(M);
  end;
end;

// a file standing where this version has a folder, or a folder where it has a file, is not part of this version: it is removed (it
// would stop that file from being installed)
function PayloadSweepDir(const Rel: String): Boolean; forward;

procedure PayloadMakeRoom(const Rel: String);
var I: Integer; Parent: String; F: TFindRec;
begin
  if FindFirst(PayApp + Rel, F) then begin   // a folder of that name (a file of that name is compared, not removed)
    FindClose(F);
    if (F.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and (F.Attributes and FILE_ATTRIBUTE_REPARSE_POINT = 0) then begin
      Log('Program files: a folder stands where this version has a file; its files are removed: ' + Rel);
      PayloadSweepDir(Rel); RemoveDir(PayApp + Rel);
    end;
    Exit;
  end;
  for I := 1 to Length(Rel) do
    if Rel[I] = '\' then begin
      Parent := Copy(Rel, 1, I - 1);
      if FileExists(PayApp + Parent) and (PayFind(Parent) < 0) then begin
        if DeleteFile(PayApp + Parent) then Log('Program files: removed (a file where this version has a folder): ' + Parent)
        else Log('Program files: could not remove a file where this version has a folder: ' + Parent);
      end;
    end;
end;

procedure PayloadShowCheck(Done: Integer; DoneBytes: Int64; Started: Cardinal);
begin
  WizardForm.FilenameLabel.Caption := FmtMessage(CustomMessage('setup_installer_checking_files_progress'), [PayNum(Done),
    PayMB(DoneBytes), IntToStr((GetTickCount - Started) div 1000), PayNum(PayCount), PayMB(PayTotalBytes)]);
  if PayTotalBytes > 0 then WizardForm.ProgressGauge.Position := (DoneBytes * 1000) div PayTotalBytes;
  WizardForm.StatusLabel.Update; WizardForm.FilenameLabel.Update; WizardForm.ProgressGauge.Update;
  PayloadPump;
end;

procedure PayloadCompare;   // ssInstall: which program files must be installed
var I: Integer; Size, DoneBytes: Int64; Need, CancelWas, Fresh: Boolean; Started: Cardinal;
begin
  PayApp := AddBackslash(ExpandConstant('{app}'));
  PayloadLoad;
  if not PayLoaded then Exit;
  Started := GetTickCount; PayUiAt := Started; DoneBytes := 0;
  Fresh := not DirExists(RemoveBackslash(PayApp));
  CancelWas := WizardForm.CancelButton.Enabled;
  WizardForm.CancelButton.Enabled := False;
  WizardForm.StatusLabel.Caption := CustomMessage('setup_installer_status_checking_files');
  WizardForm.FilenameLabel.Caption := '';
  WizardForm.ProgressGauge.Min := 0; WizardForm.ProgressGauge.Max := 1000; WizardForm.ProgressGauge.Position := 0;
  try
    for I := 0 to PayCount - 1 do begin
      Need := True;
      if not Fresh then begin
        if FileSize64(PayApp + PayPath[I], Size) and (Size = PaySize[I]) then begin
          try
            Need := CompareText(GetSHA256OfFile(PayApp + PayPath[I]), PaySha[I]) <> 0;
          except
            Log('Program files: could not read ' + PayPath[I] + ' (' + GetExceptionMessage + '): it is installed again');
          end;
        end else if not FileExists(PayApp + PayPath[I]) then PayloadMakeRoom(PayPath[I]);
      end;
      PayNeed[I] := Need;
      if Need then begin
        PayNeeded := PayNeeded + 1; PayNeededBytes := PayNeededBytes + PaySize[I];
        if PayPicture(PayPath[I]) then begin PayPicNeeded := PayPicNeeded + 1; PayPicNeededBytes := PayPicNeededBytes + PaySize[I]; end;
      end else begin
        PayKept := PayKept + 1; PayKeptBytes := PayKeptBytes + PaySize[I];
        if PayPicture(PayPath[I]) then begin PayPicKept := PayPicKept + 1; PayPicKeptBytes := PayPicKeptBytes + PaySize[I]; end;
      end;
      DoneBytes := DoneBytes + PaySize[I];
      if (not Fresh) and (GetTickCount - PayUiAt >= PAY_UI_MS) then begin PayUiAt := GetTickCount; PayloadShowCheck(I + 1, DoneBytes, Started); end;
    end;
    if not Fresh then PayloadShowCheck(PayCount, DoneBytes, Started);
    PayCompared := True;
  finally
    WizardForm.CancelButton.Enabled := CancelWas;
    WizardForm.FilenameLabel.Caption := '';
  end;
  PayCheckMs := GetTickCount - Started; PayCopyAt := GetTickCount;
  Log('Program files checked in ' + IntToStr(PayCheckMs) + ' ms: ' + PayNum(PayKept) + ' already match this version and stay (' + IntToStr(PayKeptBytes) + ' bytes; pictures ' + PayNum(PayPicKept) + ', ' + IntToStr(PayPicKeptBytes) + ' bytes); ' + PayNum(PayNeeded) + ' to install (' + IntToStr(PayNeededBytes) + ' bytes; pictures ' + PayNum(PayPicNeeded) + ', ' + IntToStr(PayPicNeededBytes) + ' bytes)');
end;

function PayloadNeeded: Boolean;   // [Files] Check: install this program file? Yes, unless the comparison found its very bytes in place
var I: Integer;
begin
  Result := True;
  if not PayCompared then Exit;
  I := PayFind(PayRelOf(ExpandConstant(CurrentFilename)));
  if I >= 0 then Result := PayNeed[I];
end;

procedure PayloadCopied;   // [Files] AfterInstall: what was copied; on an update the status line says how far it is
var I: Integer;
begin
  I := PayFind(PayRelOf(ExpandConstant(CurrentFilename)));
  if I < 0 then Exit;
  PayCopied := PayCopied + 1; PayCopiedBytes := PayCopiedBytes + PaySize[I];
  if PayPicture(PayPath[I]) then begin PayPicCopied := PayPicCopied + 1; PayPicCopiedBytes := PayPicCopiedBytes + PaySize[I]; end;
  if (PayKept > 0) and ((GetTickCount - PayUiAt >= PAY_UI_MS) or (PayCopied = PayNeeded)) then begin
    PayUiAt := GetTickCount;
    WizardForm.StatusLabel.Caption := FmtMessage(CustomMessage('setup_installer_copying_progress'), [PayNum(PayCopied),
      PayMB(PayCopiedBytes), PayNum(PayKept), PayNum(PayNeeded), PayMB(PayNeededBytes)]);
  end;
end;

function PayloadSweepDir(const Rel: String): Boolean;   // removes, under {app}\<Rel>, each file the record does not name; True if any went
var F: TFindRec; Sub: String; Size: Int64;
begin
  Result := False;
  if not FindFirst(PayApp + Rel + '\*', F) then Exit;
  try
    repeat
      if (F.Name = '.') or (F.Name = '..') then Continue;
      Sub := Rel + '\' + F.Name;
      if F.Attributes and FILE_ATTRIBUTE_REPARSE_POINT <> 0 then begin
        Log('Program files: left as it is (a link, not followed): ' + Sub);
        Continue;
      end;
      if F.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then begin
        if PayloadSweepDir(Sub) then begin
          Result := True;
          RemoveDir(PayApp + Sub);   // only when nothing is left in it
        end;
      end else if PayFind(Sub) < 0 then begin
        if not FileSize64(PayApp + Sub, Size) then Size := 0;
        if DeleteFile(PayApp + Sub) then begin
          Result := True; PayGone := PayGone + 1; PayGoneBytes := PayGoneBytes + Size;
          Log('Program files: removed (not part of this version): ' + Sub);
        end else begin
          PayGoneFailed := PayGoneFailed + 1;
          Log('Program files: could not remove (not part of this version): ' + Sub);
        end;
      end;
    until not FindNext(F);
  finally
    FindClose(F);
  end;
end;

procedure PayloadSweep;   // ssPostInstall: the files in {app}\_internal this version does not have go
var F: TFindRec; Ok: Boolean;
begin
  if not PayCompared then Exit;
  Log('Program files installed in ' + IntToStr(GetTickCount - PayCopyAt) + ' ms: ' + PayNum(PayCopied) + ' copied (' + IntToStr(PayCopiedBytes) + ' bytes; pictures ' + PayNum(PayPicCopied) + ', ' + IntToStr(PayPicCopiedBytes) + ' bytes); ' + PayNum(PayKept) + ' kept as they were (' + IntToStr(PayKeptBytes) + ' bytes; pictures ' + PayNum(PayPicKept) + ', ' + IntToStr(PayPicKeptBytes) + ' bytes)');
  // only this program's own folder: not a drive's top, holding the program just installed, its _internal a real folder (not a link)
  Ok := (Length(PayApp) > 4) and FileExists(PayApp + '{#AppExe}') and FindFirst(PayApp + '_internal', F);
  if Ok then begin
    FindClose(F);
    Ok := (F.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and (F.Attributes and FILE_ATTRIBUTE_REPARSE_POINT = 0);
  end;
  if not Ok then begin
    Log('Program files: ' + PayApp + '_internal is not this program''s own folder; nothing is removed from it');
    Exit;
  end;
  PayloadSweepDir('_internal');
  Log('Program files not part of this version: ' + PayNum(PayGone) + ' removed (' + IntToStr(PayGoneBytes) + ' bytes), ' + PayNum(PayGoneFailed) + ' could not be removed');
end;

procedure CurStepChanged(CurStep: TSetupStep);   // after the program files, before the app can first start ([Run] comes later)
var Dir: String;
begin
  // (Getting Ready's Next closes the app; this only catches one opened again since then, before Windows' own closing step)
  if (CurStep = ssInstall) and (not WizardSilent) and WizardForm.PreparingYesRadio.Visible and WizardForm.PreparingYesRadio.Checked and StudioOpen then
    CloseStudioForUpdate(False);
  if CurStep = ssInstall then PayloadCompare;
  if CurStep = ssPostInstall then PayloadSweep;
  if (CurStep = ssPostInstall) and (not WizardSilent) and (UsageStored = '') then begin
    Dir := UsageDataDir;
    if FileExists(Dir + '\usage-reporting.json') then Exit;   // never overwrite a choice made meanwhile
    if not DirExists(Dir) then ForceDirectories(Dir);
    if UsageBox.Checked[0] then SaveStringToFile(Dir + '\usage-reporting.json', '{"schema":"' + USAGE_SCHEMA + '","choice":"on","source":"installer"}', False)
    else SaveStringToFile(Dir + '\usage-reporting.json', '{"schema":"' + USAGE_SCHEMA + '","choice":"off","source":"installer"}', False);
  end;
end;

// the window's title, in the app's own form: "Classic Cart Studio — v<version>", with " (Preview)" after the version in a preview release. The
// version is this Setup's AppVersion and the channel the repository's CHANNEL file (both from the build), the same the app is built with;
// every edition and every page (and a Setup started again after a restart) shows the same title
function SetupCaption(): String;
begin
#if Channel == "preview"
  Result := FmtMessage(CustomMessage('studio_app_classic_cart_studio_v'), [FmtMessage(CustomMessage('studio_app_version_preview'), ['{#AppVersion}'])]);
#else
  Result := FmtMessage(CustomMessage('studio_app_classic_cart_studio_v'), ['{#AppVersion}']);
#endif
end;

var
  WinIconSmall, WinIconBig: Longint;   // the CCS cart for Setup's windows, at this display's sizes (ShowWindowIcons)
  IconTimer: Longword;                 // SetupWindowIcons' timer: started by ShowWindowIcons, ended by DeinitializeSetup
  WizardIconWnd: HWND;                 // Setup's own window as ShowWindowIcons last saw it (the timer uses only this handle)
  WizardIconShown: Boolean;            // that window was given the cart again when it first became visible
  WaitIconLogged: Boolean;

const
  ICON_SET_MSG = $0080; ICON_GET_MSG = $007F;   // WM_SETICON, WM_GETICON
  CLASS_ICON_BIG = -14; CLASS_ICON_SMALL = -34;  // GCL_HICON, GCL_HICONSM
  WAIT_WINDOW_CLASS = 'TWindowDisabler-Window';
  ICON_TIMER_MS = 50;

function FindWindowExW(Parent, After: HWND; ClassName: String; WindowName: Longint): HWND; external 'FindWindowExW@user32.dll stdcall';
function GetClassLongW(Wnd: HWND; Index: Integer): Longint; external 'GetClassLongW@user32.dll stdcall';
function SetClassLongW(Wnd: HWND; Index: Integer; Value: Longint): Longint; external 'SetClassLongW@user32.dll stdcall';
function GetCurrentProcessId: DWORD; external 'GetCurrentProcessId@kernel32.dll stdcall';
function SetTimer(Wnd: HWND; Id, Elapse, Proc: Longword): Longword; external 'SetTimer@user32.dll stdcall';
function KillTimer(Wnd: HWND; Id: Longword): Boolean; external 'KillTimer@user32.dll stdcall';

// the CCS cart for one of Setup's windows: the window's own two icons (small and large), and its window class's two. Windows uses the
// class's icons for the window whenever it does not get the window's own: the taskbar does that for a button it makes while Setup is busy
// (the window then answers too late), and every later window of that class starts with them
procedure GiveWindowCart(W: HWND);
begin
  if (WinIconBig <> 0) and (GetClassLongW(W, CLASS_ICON_BIG) <> WinIconBig) then SetClassLongW(W, CLASS_ICON_BIG, WinIconBig);
  if (WinIconSmall <> 0) and (GetClassLongW(W, CLASS_ICON_SMALL) <> WinIconSmall) then SetClassLongW(W, CLASS_ICON_SMALL, WinIconSmall);
  if WinIconSmall <> 0 then SendMessage(W, ICON_SET_MSG, 0, WinIconSmall);   // ICON_SMALL
  if WinIconBig <> 0 then SendMessage(W, ICON_SET_MSG, 1, WinIconBig);       // ICON_BIG
end;

// a window that does not show the cart yet (each of its icons that loaded)
function LacksCart(W: HWND): Boolean;
begin
  Result := ((WinIconSmall <> 0) and (SendMessage(W, ICON_GET_MSG, 0, 0) <> WinIconSmall)) or
            ((WinIconBig <> 0) and (SendMessage(W, ICON_GET_MSG, 1, 0) <> WinIconBig));
end;

// runs every few hundredths of a second, also while Setup waits for a program it started (it handles messages while it waits):
// - Setup's own window, the first time it is visible: its taskbar button is made as it appears, so the window is given the cart again
//   then and the taskbar draws the button again with it (a quiet update shows the window only once Setup is already at work);
// - while Setup waits for a program (the Windows components check on the Terms page and on Getting Ready, a component's installer),
//   Inno Setup disables its own windows and shows a small window of its own named "Setup" that has no picture, which Alt+Tab selects:
//   it gets the cart as soon as it appears, and its class too, so every later one starts with it.
// Only window handles are used here (never the wizard object, which Setup frees before it ends)
procedure SetupWindowIcons(Wnd, Msg, Id, Time: Longword);
var W: HWND; Pid: DWORD;
begin
  if (WinIconSmall = 0) and (WinIconBig = 0) then Exit;
  if (not WizardIconShown) and (WizardIconWnd <> 0) and IsWindowVisible(WizardIconWnd) then begin
    GiveWindowCart(WizardIconWnd); WizardIconShown := True;
    Log('Setup window picture: the CCS cart was given to Setup''s window again as it appeared');
  end;
  W := FindWindowExW(0, 0, WAIT_WINDOW_CLASS, 0);
  while W <> 0 do begin
    Pid := 0; GetWindowThreadProcessId(W, Pid);
    if (Pid = GetCurrentProcessId) and LacksCart(W) then begin
      GiveWindowCart(W);
      if not WaitIconLogged then begin Log('Setup window picture: the CCS cart was given to the window Setup shows while it waits'); WaitIconLogged := True; end;
    end;
    W := FindWindowExW(0, W, WAIT_WINDOW_CLASS, 0);
  end;
end;

// the CCS cart on Setup's own window (its title bar, its taskbar button, Alt+Tab), from app.ico at the sizes this display's scale asks for,
// each loaded on its own (a picture that does not load is named in Setup's log and tried again on the next page). Without them the window
// has only the 32-pixel picture it was created with and no class picture. Run when the wizard is made and on every page: the window
// handle the timer watches stays the wizard's current one (a window Windows made again is given the cart and watched again)
procedure ShowWindowIcons;
var F: String;
begin
  try
    if (WinIconSmall = 0) or (WinIconBig = 0) then begin
      F := ExpandConstant('{tmp}\ccs-setup.ico');
      if not FileExists(F) then ExtractTemporaryFile('ccs-setup.ico');
      if WinIconSmall = 0 then begin
        WinIconSmall := LoadImageW(0, F, 1, ScaleX(16), ScaleY(16), $10);   // IMAGE_ICON, LR_LOADFROMFILE
        if WinIconSmall = 0 then Log('Setup window picture: the small CCS cart did not load (Windows error ' + IntToStr(DLLGetLastError) + ')');
      end;
      if WinIconBig = 0 then begin
        WinIconBig := LoadImageW(0, F, 1, ScaleX(32), ScaleY(32), $10);
        if WinIconBig = 0 then Log('Setup window picture: the large CCS cart did not load (Windows error ' + IntToStr(DLLGetLastError) + ')');
      end;
    end;
    if (WinIconSmall = 0) and (WinIconBig = 0) then Exit;
    if WizardForm.Handle <> WizardIconWnd then begin WizardIconWnd := WizardForm.Handle; WizardIconShown := False; end;
    GiveWindowCart(WizardIconWnd);
    if IconTimer = 0 then IconTimer := SetTimer(0, 0, ICON_TIMER_MS, CreateCallback(@SetupWindowIcons));
  except
    Log('Setup window picture: ' + GetExceptionMessage);
  end;
end;

procedure DeinitializeSetup;
begin
  if IconTimer <> 0 then KillTimer(0, IconTimer);
  IconTimer := 0;
end;

procedure InitializeWizard;
var Intro, Note, Binding: TNewStaticText; Top: Integer;
begin
  WizardForm.Caption := SetupCaption();
  ShowWindowIcons;
  CheckGap := ScaleX(CHECK_GAP); ShowWordmark; ShowRanceLogo; LabelIndent := CheckLabelIndent;
  RoomyChecks(WizardForm.TasksList); RoomyChecks(WizardForm.RunList);   // Setup's own lists: the Shortcuts page and Start Classic Cart Studio now
  TermsFiles[0] := 'ccs-terms.txt'; TermsFiles[1] := 'ccs-license.txt'; TermsFiles[2] := 'ccs-notices.txt';
  TermsNames[0] := CustomMessage('setup_installer_terms_file_terms'); TermsNames[1] := CustomMessage('setup_installer_terms_file_license'); TermsNames[2] := CustomMessage('setup_installer_terms_file_notices');
  ExtractTemporaryFile(TermsFiles[0]); ExtractTemporaryFile(TermsFiles[1]); ExtractTemporaryFile(TermsFiles[2]);
  TermsPage := CreateCustomPage(wpWelcome, CustomMessage('setup_installer_terms_title'), CustomMessage('setup_installer_terms_subtitle'));
  Intro := TNewStaticText.Create(TermsPage);
  Intro.Parent := TermsPage.Surface; Intro.Left := 0; Intro.Top := 0; Intro.Width := TermsPage.SurfaceWidth; Intro.WordWrap := True; Intro.AutoSize := True;
  Intro.Caption := CustomMessage('setup_installer_terms_intro');
  Top := Intro.Top + Intro.Height + ScaleY(10);
  // in any language other than English, before the terms: the terms, the privacy information and the licenses are provided in English, and
  // the English versions are the binding ones (English pages show no such line)
  if ActiveLanguage <> 'english' then begin
    Binding := TNewStaticText.Create(TermsPage);
    Binding.Parent := TermsPage.Surface; Binding.Left := 0; Binding.Top := Top; Binding.Width := TermsPage.SurfaceWidth; Binding.WordWrap := True; Binding.AutoSize := True;
    Binding.Caption := CustomMessage('common_legal_english_binding');
    Top := Binding.Top + Binding.Height + ScaleY(10);
  end;
  TermsShow := TNewComboBox.Create(TermsPage);
  TermsShow.Parent := TermsPage.Surface; TermsShow.Style := csDropDownList; TermsShow.Left := 0; TermsShow.Top := Top; TermsShow.Width := TermsPage.SurfaceWidth - ScaleX(120);
  TermsShow.Items.Add(CustomMessage('setup_installer_terms_show_terms')); TermsShow.Items.Add(CustomMessage('setup_installer_terms_show_license')); TermsShow.Items.Add(CustomMessage('setup_installer_terms_show_notices'));
  TermsShow.ItemIndex := 0; TermsShow.OnChange := @TermsShowChange;
  TermsSave := TNewButton.Create(TermsPage);
  TermsSave.Parent := TermsPage.Surface; TermsSave.Caption := CustomMessage('setup_installer_terms_save_copy'); TermsSave.Width := ScaleX(110); TermsSave.Height := TermsShow.Height + ScaleY(2);
  TermsSave.Left := TermsPage.SurfaceWidth - TermsSave.Width; TermsSave.Top := Top - ScaleY(1); TermsSave.OnClick := @TermsSaveClick;
  Top := Top + TermsShow.Height + ScaleY(8);
  Note := TNewStaticText.Create(TermsPage);   // under the agreement's own words (its left edge is theirs)
  Note.Parent := TermsPage.Surface; Note.Left := LabelIndent; Note.Width := TermsPage.SurfaceWidth - LabelIndent; Note.WordWrap := True; Note.AutoSize := True;
  Note.Caption := CustomMessage('setup_installer_terms_note');
  TermsAgree := TNewCheckListBox.Create(TermsPage);
  TermsAgree.Parent := TermsPage.Surface; TermsAgree.Left := 0; TermsAgree.Width := TermsPage.SurfaceWidth; TermsAgree.Flat := True; TermsAgree.BorderStyle := bsNone;
  TermsAgree.ParentColor := True; RoomyChecks(TermsAgree);
  TermsAgree.WantTabs := True;   // checkbox-like (Inno's own pattern): no list background or selection bar on the dark style, Space toggles
  TermsAgree.AddCheckBox(CustomMessage('setup_installer_terms_agree'), '', 0, False, True, False, False, nil); FitCheckRow(TermsAgree, CustomMessage('setup_installer_terms_agree')); TermsAgree.OnClickCheck := @TermsAgreeClick;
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
  ClosePage := CreateOutputMarqueeProgressPage(CustomMessage('setup_installer_preparing_title'), CustomMessage('setup_installer_closing_subtitle'));
  ClosePage.SetText(CustomMessage('setup_installer_closing_text'), '');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  ShowWindowIcons;
  if CurPageID = TermsPage.ID then begin   // (Setup sets every other page's buttons itself)
    WizardForm.NextButton.Caption := CustomMessage('setup_installer_button_continue');
    WizardForm.NextButton.Enabled := TermsAgree.Checked[0] or WizardSilent;   // a silent setup goes on by itself (it stops at a disabled Next: "Failed to proceed")
    WizardForm.ActiveControl := TermsText;   // the page opens on the text itself (not a highlighted document choice)
  end;
  if CurPageID = CompPage.ID then ShowComponents;
  if CurPageID = wpSelectTasks then WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);   // the last page before installing (the Ready page is off): its button installs
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if RanceLogoEnter then begin Result := False; Exit; end;   // Enter on the focused Rance9 logo: rance9.com, not this page's button
  if (CurPageID = wpPreparing) and WizardForm.PreparingYesRadio.Visible and WizardForm.PreparingYesRadio.Checked then begin
    Log('Getting Ready: Close it for me');
    if not CloseStudioForUpdate(True) then begin
      MsgBox(CustomMessage('setup_installer_still_open'), mbInformation, MB_OK);
      Result := False;
    end;
    Exit;
  end;
  if (CurPageID = TermsPage.ID) and not TermsAgree.Checked[0] then begin
    if WizardSilent then Exit;   // silent setup: no page was shown and nothing is recorded as agreed (see above)
    MsgBox(CustomMessage('setup_installer_terms_agree_needed'), mbInformation, MB_OK);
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
    if not Result then begin CompProblem := CustomMessage('setup_installer_components_still_not_ready'); ShowComponents; end;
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
      if MsgBox(CustomMessage('setup_installer_uninstall_removed_kept') + #13#10#13#10 +
                CustomMessage('setup_installer_uninstall_saved_here') + #13#10 + DataDir + #13#10#13#10 +
                CustomMessage('setup_installer_uninstall_open_folder'), mbInformation, MB_YESNO) = IDYES then
        ShellExec('open', DataDir, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    end
    else
      MsgBox(CustomMessage('setup_installer_uninstall_removed'), mbInformation, MB_OK);
  end;
end;
