# The iPhone shell (unbuilt source)

`GameViewController.swift`, `Bridge.swift` and `NativeStore.swift` are the whole shell: the shared web bundle in WKWebView at
`ccs-app://player`, with the bridge described in `../BRIDGE.md`. They have not been compiled: an iPhone app can only be built on a Mac with
Xcode, which this project's Windows build machine is not. Nothing here is a verified iPhone app until a Mac with Xcode builds it and a real
iPhone runs it. The same contract is checked as Java for the Android shell (`../android/run_checks.py`); that does not check this Swift code.

## What a build needs (each step done on the Mac by the person building it)

- A Mac running a current macOS with a current Xcode and its iOS SDK (Apple's Xcode and Apple SDKs Agreement).
- An Apple Developer account sign-in in Xcode, a signing certificate and a provisioning profile for the game's bundle ID
  (`platforms.ios.bundle_id` in the game package). Installing on a phone and TestFlight are separate steps, done by the publisher.
- The game's bundle from `build_game_web.py --mode ios`, added to the app as a folder reference named `www` (Copy Bundle Resources). The shell
  reads the game's storage key from its own `www/game/manifest.json` and keeps that game's saves only.

## Making the Xcode project (on the Mac)

1. New project: iOS App, UIKit (Storyboard none or deleted), Swift; Bundle Identifier = the package's `platforms.ios.bundle_id`;
   minimum iOS 15 (WKScriptMessageHandlerWithReply, the content-world API and the document picker for exporting and opening files).
2. Add `GameViewController.swift`, `Bridge.swift` and `NativeStore.swift`; make the scene's window root view controller `GameViewController()`.
3. Add the `www` folder (a blue folder reference, not a group).
   Add `../l10n/ios-Localizable.strings` as the app's `Localizable.strings` (in `en.lproj`, English as the development language): the
   shell's own words, written by `tools/l10n/generate.py` from the message contract; the code reads each by its key (`NSLocalizedString`).
4. Info.plist: `UIRequiresFullScreen` = YES; all four orientations allowed; `UIStatusBarHidden` = YES. No `NSAppTransportSecurity` exception
   and no network entitlement: the app makes no network request. No file-sharing keys are needed: saved progress goes in and out through the
   system document picker, one file the person chooses.
5. Build for a device with the publisher's signing identity.

## What only a Mac and an iPhone can show (not shown here)

- That the three files compile (Swift, the iOS SDK) and the app starts.
- The bridge on WebKit's real reply handler: the main-frame and origin checks, the strict request check, the storage rules.
- The document picker: an export written where the person chooses, an import of the chosen file, both when cancelled.
- The lifecycle: a call, the lock screen, another app: the game pauses and its cartridge save finishes in the background time asked for.
- Safe areas on a phone with a notch or Dynamic Island, touch, external controllers, sound after an interruption.

## Open before any App Store distribution

The iPhone App Store GPL/distribution question is OPEN (the player is GPL-3.0-or-later; FCEUmm is GPL-2.0-or-later; Apple's terms apply to
App Store distribution). No App Store submission or distribution happens before it is resolved; other emulators in the store do not settle it.
