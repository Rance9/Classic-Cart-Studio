# Security policy

## Reporting a vulnerability

Please open a private security advisory on GitHub (Security → Report a vulnerability) or, if that is not possible, an issue that says only "security — please contact me" without details. Reports are read by the maintainer. There is no bug bounty.

## What Classic Cart Studio for Windows does and does not do

- The application is a WebView2 window that shows the interface installed with it and a backend (the Background Helper) that listens **only on 127.0.0.1** (loopback). Neither opens a port on your network. A console is contacted only over its own USB connection to this computer, and only for a console task the user starts.
- Only the application's own interface may load inside its window; any other link opens in your normal browser. Web content never gets a general bridge to Windows. The only message channels are: the bundled recovery screen's four buttons; from the application's own interface, the Preview's game player commands, the status bar's text and focus, opening CCS Console Workbench and its request to close the window for an update the backend has started; and, in the game window that **Play on PC** opens, the player's save requests of a fixed list of kinds (passed to the backend, which checks every path) and its ready, close and end messages.
- The backend accepts privileged requests from exactly one caller: the application window (a random session token created at startup, handed to the backend through its environment, given only to the application's own interface served by that backend on 127.0.0.1, and discarded at exit). The public website never pairs with the backend (there are no pairing endpoints); the only requests it may send are a collection handoff and a `.ccs` package handoff (below).
- The only website origin allowed is `https://classiccartstudio.com`. Loopback development origins can be added in `companion.json` (`allowed_origins`); non-loopback `http://` origins are never accepted.
- Every cross-origin request goes through CORS with an exact-origin allow list, a preflight (including Chrome/Edge Private Network Access), a `Host` check against DNS rebinding and a bearer token sent in a header (never in a URL).
- The website-to-application collection handoff accepts a collection only from an allowed origin, validates its schema, limits its size (32 MB) and rate, keeps at most 8 pending offers for 20 minutes, deduplicates by offer id and content, and never changes the application's current collection without the user's confirmation. A `.ccs` package handed over by the website is only staged on this computer and checked; the window shows it before anything is imported. The `classiccartstudio://` link, the application's only link type, carries only an identifier (letters, digits and dashes); any other form is ignored. No command, path or data is accepted from a link.
- A request whose body stops arriving for 120 seconds is abandoned: the connection is closed and anything partly received is deleted. This is an inactivity limit, not a time or size limit; a transfer that keeps arriving is never cut off.
- Game files and `.ccs` packages never leave your computer through Classic Cart Studio, except that **Install on Console** copies a collection's games to the console connected to this computer by USB, after you check and confirm the change. Packages are made and checked on the device, and nothing is uploaded to a Classic Cart Studio service.
- The backend downloads only updates of Classic Cart Studio itself: it reads the website's release streams (`release-streams.json` on classiccartstudio.com) and is offered only a newer release of its own product and channel; only after the person chooses Update Now does it download that release's installer from GitHub, which runs only when its size and SHA-256 match the release's SHA256SUMS.txt and build-info.json (checked again when it starts; `tools/companion/app_update.py`, enforced by `test_offline_runtime.py`). Hakchi2 CE 3.9.3 is included in the installer, and the backend refuses it unless its size and SHA-256 match the values pinned in `tools/companion/hakchi_bridge.py`.
- Optional usage counts, sent only while the device's Usage Reporting choice is on (no valid saved choice means nothing is sent), go only to `https://metrics.classiccartstudio.com`. The Windows setup only saves the person's answer to its optional question; it sends nothing. The backend re-checks the device's choice and the exact allow-listed fields before sending, sends at most two at a time with a short timeout, keeps no queue, and holds no credential: the collector accepts only fixed fields and values, rejects anything else, and stores no IP address, user agent or request body. Counts can be spoofed and are treated as approximate.
- The backend changes a console's storage only for a change the user reviewed and confirmed, after a verified backup of that console, and reads every file back afterwards. To make that backup, it may restart the console into a small backup program that runs from the console's memory and only reads the console's storage. The installer's agreement does not enable or authorize any console operation.

## Verifying a download

Each release lists `SHA256SUMS.txt`. On Windows:

```powershell
Get-FileHash -Algorithm SHA256 "$env:USERPROFILE\Downloads\ClassicCartStudio-Setup-<version>-x64.exe"
```

The printed hash must equal the line for that file in `SHA256SUMS.txt`. Releases are built by GitHub Actions from the tagged source; the workflow run is linked from the release notes and a build-provenance attestation is attached (`gh attestation verify <file> --owner Rance9`). A matching hash shows the file is the one the workflow built; the attestation and the public workflow are what tie it to this repository. From 0.13.0 the installers and programs are signed by Rance9 LLC with a timestamp; right-click a file, Properties, Digital Signatures shows it. Earlier previews were not signed. A signature does not stop Windows SmartScreen from warning about a new download.

## Supported versions

Only the newest release is supported.
