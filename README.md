# FernSperre

Lock, unlock, wake up, shut down and remote-control a Windows PC from an Android phone.

I wanted to unlock my PC from the couch without walking over to it, and it grew from there. It's two pieces: a program that runs as a service on the PC (Windows 10/11) and an Android app (Android 11+). You pair them once and the phone talks to the PC directly over your network, encrypted. There's no cloud server, no account and nothing to pay for.

The UI of both the app and the PC program is in German. Where this README mentions a button, it uses the German label so you can find it.

<p align="center">
  <img src="docs/bilder/handy-entsperrt.png" width="230" alt="App: PC is unlocked">
  <img src="docs/bilder/handy-gesperrt.png" width="230" alt="App: PC is locked">
  <img src="docs/bilder/handy-countdown.png" width="230" alt="App: PC shuts down in 20 seconds">
</p>

## Download

Grab `FernSperre.exe` and the APK from the [latest release](https://github.com/notnixxus/FernSperre/releases/latest). Since 1.15 both of them can be updated from inside the app, so you only download them by hand once.

Current version: PC 1.17.0, app 1.16. The app is currently published as the Alpha build (package `de.notnixxus.fernsperre.alpha`).

It passes the automated tests and a full protocol test against the built-in test server. I haven't run this exact version on real hardware yet, so expect rough edges.

## What it does

- Lock the PC (same as Win+L).
- Unlock it through the real Windows lock screen. The app asks for a separate unlock password first.
- Restart or shut down with a 30 second countdown you can cancel.
- Wake the PC with Wake-on-LAN when it's off (needs a LAN cable).
- Start programs from the Start menu, with favorites.
- List open windows and bring them to front, minimize, close or control them.
- Remote control: see the screen on the phone and use it with touch and keyboard, roughly like AnyDesk.
- Timer: shut down or sleep after X minutes, when the network goes quiet (download done) or when a certain program exits.
- Per-phone rights and time-limited guest access.
- Emergency stop that cuts all remote access at once.
- A history of when the PC was switched on, off, restarted or put to sleep, and of everything done from a phone.
- Update the PC program and the app from the phone.

On the PC side there's a management window (`Verwaltung`) for pairing phones, setting rights and passwords, pausing access, ending a remote session and reading the access log.

Older versions (1.10.1 and 1.13 Alpha) also had file sharing, media/volume control, a system monitor and some tools. I removed all of that to keep the attack surface small. The old rights for those features get dropped automatically when you install the current version.

## Setup

### On the PC

Run `FernSperre.exe` and click `Installieren`. Windows asks for admin rights once. This installs:

- a Windows service that only accepts encrypted commands from paired phones,
- a credential provider for the lock screen (only used for unlocking),
- a firewall rule for TCP 47811, limited to local networks and Tailscale,
- a small lock icon in the tray that shows a notice whenever a phone does something.

Afterwards the management window opens. You'll find it later in the Start menu or by double-clicking the tray icon.

### Passwords for unlocking

Unlocking needs two passwords, both set in the management window:

1. Your Windows password. For a Microsoft account that's the account password, not the PIN. It's checked right away and stored encrypted so only the service can read it. It never leaves the PC.
2. A separate unlock password (6+ characters, not the same as the Windows one). The app asks for it each time you unlock. The PC only stores a PBKDF2 hash.

Then flip `Entsperren per Handy` to allowed.

### On the phone

Copy the APK to the phone and install it. Android will ask you to allow installs from your file manager, and Play Protect may complain because it isn't from the Play Store. The phone needs a screen lock, otherwise the app won't pair since it can't protect its keys.

### Pairing

Click `Handy koppeln` on the PC. It shows the PC's address and a 16-character code. Type both into the app and confirm with your fingerprint or PIN. The code works once and expires after 3 minutes, and a wrong code cancels the pairing.

That's it. Tap `Sperren` to lock, then `Entsperren` plus your unlock password to unlock.

## Using it

### The app

The app has four tabs:

- `PC` shows whether the PC is locked and gives you the matching main button (`Sperren` or `Entsperren`), plus `Fernsteuern`, restart, shutdown and the timer. If the PC is off you get `PC starten` instead. Update notices show up here too.
- `Programme` lists everything from the Start menu.
- `Fenster` lists open windows. `Steuern` on a window brings it to the front and starts remote control on it.
- `Optionen` has the PC profiles and addresses, Wake-on-LAN status, this phone's rights, the paired devices, the emergency stop, the PC version with its update button, and unpairing.

Anything the phone isn't allowed to do is hidden. The app locks itself and asks for fingerprint/PIN when opened and at least every 2 minutes.

### Remote control

Remote control is off by default. Turn on `Fernsteuerung` in the management window first (requires an unlock password). Then, while the PC is unlocked, tap `Fernsteuern` and enter the unlock password. The PC shows a red banner with the phone's name and a button to end the session.

| Gesture | On the PC |
|---|---|
| Tap | Left click (double tap = double click) |
| Long press | Right click |
| Long press and drag | Drag with the left button held |
| One-finger swipe | Scroll |
| Two fingers | Zoom and pan the picture |

The top bar has the keyboard, a row of special keys (Ctrl, Alt, Shift, Win, Esc, arrows, F1–F12 and so on), a monitor switch and a quality setting. Use `Schnell` on slow connections. A hardware keyboard on the phone works too.

The session ends when the app goes to the background, the PC gets locked, access is revoked, the connection drops for 30 seconds or nobody touches anything for 10 minutes. Held keys and mouse buttons are always released.

Remote control runs with normal user rights, never as SYSTEM. That's intentional, but it means you can't click into elevated (admin) windows, UAC prompts, Ctrl+Alt+Del or the lock screen. The app tells you when a UAC prompt is in the way.

### Wake-on-LAN

When the PC is off, the app offers `PC starten` and sends a magic packet. For this to work:

- the PC has to be on a LAN cable (Wi-Fi wake almost never works),
- Wake on LAN has to be on in the BIOS, and ErP/EuP off,
- "Wake on Magic Packet" has to be enabled on the network adapter in Device Manager,
- the app must have seen the PC once while it was on (that's how it learns the MAC),
- the phone has to be on the same Wi-Fi.

`Optionen → PC starten` tells you whether it's ready. Easy way to test without FernSperre: shut the PC down and use "start computer" in your router's web UI. If that works, the app will too.

This doesn't work from outside your network, because Tailscale isn't running while the PC is off. Use your router's app for that (e.g. MyFRITZ!App on a FRITZ!Box). After any restart or cold start somebody has to sign in on the PC once before unlocking from the phone works again.

### Management window

The parts worth knowing:

- `Fernzugriff` (top right) is the master switch for remote access.
- `Alle pausieren` and `Notfall-Stopp` do the same thing: access off, running remote session ended, timers and scheduled shutdowns cancelled. Turn it back on with `Fernzugriff`.
- `Rechte…` (or double-click a phone) sets what a phone may do: lock, unlock, power and timer, programs, windows, remote control. You can also limit how long access lasts and pause it after a period of inactivity.
- `Gast koppeln…` pairs a guest with chosen rights and a time limit. Guests can never unlock, need someone at the PC to approve remote control, and are removed when they expire.
- `Jede Sitzung hier am PC bestätigen` makes the PC ask before every remote session. No answer within 20 seconds counts as no.
- Remove a lost phone and it's locked out immediately.
- `Verlauf…` opens the history: when the PC was turned on, shut down, restarted, went to sleep or wasn't shut down cleanly, plus every action from a phone (lock, unlock, rejected passwords, programs, windows, shutdown requests, timers, remote sessions, updates). You can filter by on/off or phone and look back 7, 30 or 90 days.

The on/off part comes from the Windows event log, so it also covers the time before FernSperre was installed and doesn't care whether the PC was shut down from the phone or the start menu. Phone actions are kept in `C:\ProgramData\FernSperre\verlauf.txt`. With Fast Startup turned on, Windows logs a shutdown as hibernation, which the history tries to sort out; a pressed power button or power cut shows up as "Nicht sauber aus" at the next start.

The tray icon also has an emergency stop. It doesn't need admin rights, so anyone sitting at the PC can kill remote access. Turning it back on needs the management window.

## Updates

Since 1.15 the app can update the PC and itself.

When you open the app, the PC checks GitHub for the latest release of this repo (cached for 30 minutes, the `Nach Updates suchen` button checks again but at most once a minute). If there's a newer version you get a `PC aktualisieren` button. You confirm with your unlock password. The service then downloads `FernSperre.exe` and `SHA256SUMS.txt`, checks size, hash and version number, and starts the new exe, which reinstalls itself. If that fails, the old exe is put back and the app shows the error. Expect the app to lose the connection for about a minute.

Only phones with the unlock right can do this, guests can't see it at all, and wrong passwords count toward the same lockout as unlocking.

The app update comes from the PC: every `FernSperre.exe` has the matching APK inside. After the PC is updated the app notices the newer APK and offers to install it. Android only accepts it if it's signed with the same key as the installed app.

If you run the 1.13 Alpha app, it won't update itself (that version skipped updates for Alpha builds). Install the new APK over it by hand once. It's the same package and key, so your pairing stays.

To publish an update, create a GitHub release with the tag `vX.Y.Z` matching `AssemblyFileVersion` in `pc/Program.cs`, and attach `FernSperre.exe` and `SHA256SUMS.txt`. Don't mark it as a pre-release. Attach the APK too, so new users can do the first install. The PC fetches releases without logging in, so this only works while the repo is public.

A word on trust: the PC trusts whatever is in the latest release of this repo. The hash check catches broken downloads but not someone who takes over the GitHub account, and an update runs as SYSTEM. So turn on 2FA for the account. Signing releases with a separate key would be the proper fix and is on the list.

## Using it away from home

Nothing is exposed to the internet. For remote access I use [Tailscale](https://tailscale.com): install it on the PC and the phone with the same account, then put the PC's `100.x.x.x` address into the app under `Optionen`. The app tries the last working address first. It's worth disabling key expiry for the PC in the Tailscale console.

## Security

Since this thing can unlock a PC, I tried to make sure no single bug is enough to get in.

Network:

- Pairing uses ECDH P-256 plus an 80-bit one-time code (single use, 3 minutes).
- Every request and response is AES-256 encrypted and HMAC-SHA256 signed, with a timestamp (±60 s) and a nonce against replays.
- The service only accepts private address ranges and Tailscale, and so does the firewall rule.
- 5 failed attempts in 10 minutes block an address for 30 minutes. 30 failures from anywhere close everything for 15 minutes.

Unlocking:

- The phone never sees the Windows password, only its own unlock password.
- 3 wrong unlock passwords give a 5 minute pause, 6 turn off unlocking and remote control until re-enabled on the PC. Remote control and PC updates share the same counter.
- Storing the Windows password allows 3 tries per 10 minutes, to stay well below Windows' account lockout.
- If Windows rejects the stored password while unlocking (e.g. you changed it), unlocking is switched off right away so it can't lock your account.
- The credential provider only takes orders from the real service, only acts when its session is actually locked and belongs to the stored account, and the service checks that it's talking to the real `LogonUI.exe` of that session.

PC:

- Secrets are DPAPI-encrypted as SYSTEM in `C:\ProgramData\FernSperre`, which only SYSTEM and admins can read.
- Anything that changes rights (pairing, passwords, removing phones) needs admin rights.
- The service, tray program, management window and credential provider talk over named pipes and check who's on the other end.
- "Open program" only means Start menu entries, no arbitrary commands.
- Remote control needs fingerprint/PIN on the phone plus the unlock password every time. Each session has its own ECDH keys bound to the pairing, messages are AES-256-CTR + HMAC with sequence numbers, and anything forged or replayed kills the session. One phone at a time, always with a visible banner on the PC, logged at start and end.
- Wake-on-LAN packets carry no secret. Anyone on your LAN could wake the PC, but that's all they get.

Phone:

- Keys live in the Android Keystore (StrongBox if the phone has it) and need fingerprint/PIN to use.
- No screenshots, no cloud backup.

Lost your phone? Remove it in the management window and it's out.

## How it fits together

```mermaid
flowchart LR
    subgraph Phone["Android phone"]
        APP["FernSperre app<br/>(WebView UI + Java)<br/>keys in Keystore"]
    end
    subgraph PC["Windows PC"]
        SVC["Service<br/>FernSperre.exe /dienst<br/>(SYSTEM, port 47811)"]
        AGT["Tray program<br/>FernSperre.exe /agent<br/>(user session)"]
        CP["Credential provider<br/>FernSperreCP.dll"]
        ADM["Management window<br/>FernSperre.exe /verwaltung"]
    end
    GH["GitHub release"]
    APP -- "AES-256 + HMAC, TCP 47811" --> SVC
    APP -. "remote control, own session keys" .-> SVC
    SVC -- "pipe" --> AGT
    SVC -- "pipe" --> CP
    ADM -- "pipe" --> SVC
    SVC -. "updates, HTTPS" .-> GH
```

- The service (`pc/Service.cs`, `pc/Core.cs`) runs as SYSTEM, holds the secrets and checks every request. Rights are decided in one place, `pc/Access.cs`, and checked before and after each command.
- The tray program (`pc/Agent.cs`) runs in the user's session and only does what the service tells it: start programs, handle windows, show notices.
- Remote control (`pc/Remote*.cs`) starts with an encrypted `remote-open` request. The service hands out a one-time ticket, opens a randomly named pipe that only the real tray program may connect to, and passes through only input and picture messages. The tray program sends changed 64×64 tiles as JPEG and replays input with `SendInput`.
- The credential provider (`cp/FernSperreCP.cpp`) gets user, SID and password from the service when unlocking and hands them to Windows.
- `pc/Setup.cs` and `pc/SelfUpdate.cs` handle install, uninstall and self-update. Everything, including the DLL and the APK, ships as one exe.
- The app (`android/`) is a WebView UI (`assets/index.html`) with Java underneath: `Proto` for the protocol, `KeyVault` for keys, `RemoteActivity`/`RemoteChannel` for remote control, `Updater` and `Wake`.

## Troubleshooting

- **PC not reachable:** same Wi-Fi? Same address as shown in the management window? On the go, is Tailscale running on both? On Android 17+ the app needs the local network permission.
- **Clock differs:** turn on automatic time on phone and PC.
- **Windows password rejected (1326) even though it's right:** if you only ever sign in with a PIN, Windows may not know your current Microsoft password. Turn off "only allow Windows Hello sign-in" in the sign-in options, lock the PC, sign in once with the password, then store it again.
- **Account locked (1909):** wait 10 minutes.
- **"Unlocking from the phone is now off":** you probably changed the Windows password. Store it again and turn `Entsperren per Handy` back on.
- **Unlock does nothing:** restart the PC once, turn off "only Windows Hello", check the Event Viewer.
- **Wake-on-LAN does nothing:** check cable, same Wi-Fi and "start computer" in the router. Disabling Windows Fast Startup helps on some PCs.
- **Can't close a window / clicks don't arrive:** the program runs as admin, and normal-rights programs can't touch it.
- **No `Fernsteuern` button:** the PC must be unlocked, remote control allowed and an unlock password set.
- **Remote control says the tray program is missing:** sign out and back in, or restart.
- **Remote control is laggy:** switch to `Schnell`.
- **Access denied:** the phone was removed on the PC. Unpair and pair again.
- **No PC update offered:** the PC needs 1.15+, and the release must be the latest non-pre-release with both files and a higher tag.
- **No app update offered:** the app needs 1.15+ (see the 1.13 note above), and the PC only offers its own variant (regular or Alpha).

The credential provider logs to the Event Viewer under *Windows Logs → Application*, source `FernSperre`:

| ID | Meaning |
|---|---|
| 1 | Loaded in the lock screen |
| 2 | Couldn't open the pipe to the service |
| 3 | Unlock request received or rejected (with reason) |
| 4 | Credentials handed to Windows |
| 5 | Sign-in result (0x0 = success) |

The service log is `C:\ProgramData\FernSperre\protokoll.txt`, also visible in the management window.

## Building

You need Windows 10/11 with PowerShell 5.1 and:

- clang for mingw ([llvm-mingw](https://github.com/mstorsjo/llvm-mingw) works) for the DLL, path via `FS_CLANG`
- Roslyn `csc.exe` (Visual Studio 2022 or Build Tools), `FS_CSC`
- .NET Framework 4.7.1 reference assemblies, `FS_NETFX_REF`
- JDK 21, `FS_JDK`
- Android SDK with platform 37, `FS_ANDROID_SDK`
- Node.js for a syntax check of the app script, `FS_NODE`

The defaults for these paths are at the top of `build.ps1`.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1        # PC program, embeds the last built APK
powershell -ExecutionPolicy Bypass -File build.ps1 -Apk   # app + PC program
```

Output goes into a `FernSperre` folder next to the source folder.

When you bump the version, change `AssemblyFileVersion`/`AssemblyInformationalVersion` in `pc/Program.cs` and `versionCode`/`versionName` in `android/app/build.gradle`, or the update won't be offered.

About signing: the regular app (`release` build type) needs your own keystore configured in `android/signing.properties` (see `signing.properties.example`). The Alpha app (`alpha` build type) uses the Android debug key from `%USERPROFILE%\.android\debug.keystore`. Either way, updates only install if every version is signed with the same key, so back up your keystore and never commit it. Lose it and everyone has to uninstall and pair again.

## Tests

- `test/TestClient.java` runs the real app protocol code against the built-in test server: pairing, encryption, forged responses, lock, unlock password and lockout, programs, windows, shutdown and cancel, Wake-on-LAN, app update and PC update.
- `test/AccessTests.cs`, `test/UpdateTests.cs`, `test/VerlaufTests.cs` and `test/CoreTests.cs` cover rights, guests, the update checks and the history. Run them with `powershell -File test\alpha.ps1`.
- `test/cp_harness.cpp` loads the credential provider the same way Windows does.
- `test/make-preview.ps1` builds `test/ui-vorschau.html`, the real app UI with a fake PC behind it. Use anchors like `#gesperrt`, `#fenster` or `#pcupdate` to jump to a state.

Protocol test (loopback only, port 47812, never actually locks anything):

```powershell
$exe = "..\FernSperre\FernSperre.exe"
Start-Process $exe "/testserver $env:TEMP\fstest Geheim-42"
javac -encoding UTF-8 -d $env:TEMP\fsjava android\app\src\main\java\de\notnixxus\fernsperre\Proto.java android\app\src\main\java\de\notnixxus\fernsperre\Wake.java test\TestClient.java
java -cp $env:TEMP\fsjava TestClient (Get-Content $env:TEMP\fstest\code.txt)
```

## Repo layout

```
build.ps1      build script
pc/            PC program (C#, .NET Framework 4.7.1, WinForms)
cp/            credential provider (C++)
android/       app (Java + WebView, no third-party libraries)
test/          tests and UI preview
docs/bilder/   screenshots
```

## Known limitations

- Windows 10/11 x64 and Android 11+ only.
- After a reboot someone has to sign in at the PC once before phone unlock works.
- Wake-on-LAN needs a cable and only works from the same network.
- No control over admin windows, UAC, Ctrl+Alt+Del or the lock screen during remote control. No sound or file transfer either.
- Sleep via the timer can be flaky on laptops with Modern Standby.
- No push notifications while the app is closed. That would need a server, and I didn't want one.
- "Only allow Windows Hello sign-in" has to be off.
- Not on the Play Store.
- Self-update only from 1.15 on, and only while the repo is public.
- UI is German only.
- Some screenshots are from older versions.
