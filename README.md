# FernSperre

**Lock, unlock, start, shut down and remote-control your Windows PC from your Android phone – at home and on the go.**

FernSperre has two parts: a program for the PC (Windows 10/11) and an app for the phone (Android 11 or newer). After a one-time pairing, the phone controls the PC over an encrypted connection. No internet server, no account, no subscription.

> The user interface of the app and the PC program is in **German**. This README is in English.

<p align="center">
  <img src="docs/bilder/handy-entsperrt.png" width="230" alt="App: PC is unlocked">
  <img src="docs/bilder/handy-gesperrt.png" width="230" alt="App: PC is locked">
  <img src="docs/bilder/handy-countdown.png" width="230" alt="App: PC shuts down in 20 seconds">
</p>

---

## Contents

- [Downloads](#downloads)
- [Current version](#current-version)
- [Older versions](#older-versions)
- [Features](#features)
- [Screenshots](#screenshots)
- [Setup in 5 steps](#setup-in-5-steps)
- [Usage](#usage)
- [Updates from the app](#updates-from-the-app)
- [On the go with Tailscale](#on-the-go-with-tailscale)
- [Security](#security)
- [How it works](#how-it-works)
- [Troubleshooting](#troubleshooting)
- [Building it yourself](#building-it-yourself)
- [Tests](#tests)
- [Project structure](#project-structure)
- [Limitations](#limitations)

---

## Downloads

**[Latest release](https://github.com/notnixxus/FernSperre/releases/latest)**: `FernSperre.exe` for the PC and the APK for the phone. From version 1.15 on, both update themselves from within the app (see [Updates from the app](#updates-from-the-app)).

[All releases](https://github.com/notnixxus/FernSperre/releases)

**Windows 10/11 (x64) · Android 11 or newer**

## Current version

**PC program 1.16.0 · app 1.16** (published as the **Alpha** app, package `de.notnixxus.fernsperre.alpha`).

- **New in 1.15/1.16:** the PC program and the app can be updated from within the app. No more downloading a new EXE by hand.
- **Remote control** (see the screen and operate it with touch and keyboard, similar to AnyDesk) replaces the old live view. It is also available directly in the **Windows** tab.
- **Removed:** file sharing (shared folders), media and volume control, system monitor, task manager and the tools (slides, diagnostics, Windows Update status). Fewer features mean less to attack.
- Rights per phone: **Lock, Unlock, Power & timer, Programs, Windows, Remote control**. Phones paired before rights existed keep all six.
- **Guests** are removed automatically when their access expires. Other phones with an expiry date stay paired but can do nothing until you extend their access on the PC.
- **Emergency stop** turns everything off at once.

**Testing status:** automated tests and a full protocol test against the built-in test server pass. It has **not yet been tested on real hardware**.

## Older versions

The 1.10.1 Alpha and the 1.13 Alpha still had file sharing, media and volume control, system diagnostics and tools. **These features have been removed.** If you still run one of these versions, install the current EXE and APK once by hand. The old rights "Dateifreigabe", "Medien", "System" and "Werkzeuge" are deleted on first start.

Versions before 1.15 cannot update themselves, and the 1.13 Alpha app never offers updates for itself. Install the current APK once by hand. It installs over the old app because it has the same package name and signing key, so your pairing and settings are kept.

---

## Features

| Feature | What happens on the PC |
|---|---|
| **Lock** | The PC shows the lock screen immediately (like Windows key + L). |
| **Unlock** | A real unlock through the Windows lock screen. Before that, the app asks for a separate unlock password. |
| **Restart / shut down** | The PC restarts or shuts down after 30 seconds. Until then it can be cancelled in the app. |
| **Start PC** | If the PC is off, the app sends a start signal (Wake-on-LAN) and the PC turns on. Requires a LAN cable on the PC. |
| **Open programs** | Everything in the Start menu. Favorites can be pinned to the top with a star. |
| **Control windows** | Bring open windows to the front, minimize them, close them or remote-control them directly. |
| **Remote control** | See the PC screen on the phone and operate it with touch and keyboard, similar to AnyDesk. A banner on the PC shows which phone is in control. |
| **Timer** | Shut down or sleep after a set time, once a download has finished (network quiet), or once a specific program has exited. |
| **Rights and guests** | Set per phone what it may do. Guest access with an expiry date, e.g. for family. |
| **Emergency stop** | One tap in the app, in the tray icon or in the management window: remote access off, remote control ended, timer gone. |
| **Status** | Locked, unlocked, nobody logged in, remote access paused or unreachable. |
| **Updates** | Update the PC program from GitHub and the app from the PC, both with one tap in the app. |

On the PC there is also a management window (**Verwaltung**): pair and remove phones and guests, set rights and passwords, pause remote access, end a running remote session and view a log of every access.

---

## Screenshots

The screenshots show the German interface. Some are from an earlier version and differ in details.

### Phone

<p>
  <img src="docs/bilder/handy-programme.png" width="200" alt="Open programs">
  <img src="docs/bilder/handy-fenster.png" width="200" alt="Open windows">
  <img src="docs/bilder/handy-pin.png" width="200" alt="Enter the unlock password">
  <img src="docs/bilder/handy-fernsteuern.png" width="200" alt="Start remote control">
  <img src="docs/bilder/handy-frage.png" width="200" alt="Confirmation before restarting">
</p>
<p>
  <img src="docs/bilder/handy-aus.png" width="200" alt="PC is off: start PC">
  <img src="docs/bilder/handy-koppeln.png" width="200" alt="Pair with the PC">
  <img src="docs/bilder/handy-einstellungen.png" width="200" alt="Settings">
</p>

The app is black. Red appears only when it means something: the PC is locked, an action has consequences (shutting down, unpairing), or something went wrong.

### PC

<p>
  <img src="docs/bilder/pc-verwaltung.png" width="440" alt="Management window on the PC">
  <img src="docs/bilder/pc-koppeln.png" width="380" alt="Pair a phone">
</p>
<p>
  <img src="docs/bilder/pc-einrichten.png" width="440" alt="Install and update">
  <img src="docs/bilder/pc-rueckfrage.png" width="320" alt="Confirmation before removal">
</p>

---

## Setup in 5 steps

The files are under [Downloads](#downloads).

### 1. Install on the PC

1. Run `FernSperre.exe` and click **Installieren** (Install). Windows asks for administrator rights once.
2. The management window opens. Later you find it in the Start menu under "FernSperre" or by double-clicking the lock icon in the notification area (bottom right).

What gets installed:

- a **system service** "FernSperre" that starts with Windows and only accepts encrypted commands from paired phones,
- a **sign-in component** for the lock screen (credential provider), used only for unlocking from the phone,
- a **firewall rule** for port 47811, limited to the home network and Tailscale,
- the **lock icon** in the notification area, which shows a notice whenever the phone does something.

### 2. The two passwords for unlocking

To unlock from the phone, FernSperre needs two things. Both are set up in the management window.

- **Store the Windows password.** Windows needs it to unlock. With a Microsoft account this is the account password, not the Windows PIN. FernSperre checks it immediately and stores it encrypted so that only the system service can read it. It never goes to the phone or over the network.
- **Set an unlock password.** A separate password of at least 6 characters that must not be the Windows password. The app asks for it before every unlock, and it is checked on the PC. Only a hash (PBKDF2) is stored, not the password itself.

Then turn on the switch **Entsperren per Handy → Erlaubt** (unlock from phone → allowed).

### 3. Install the app on the phone

1. Copy the APK to the phone (cable, cloud, mail) and tap it.
2. Android asks whether your files app may install apps. Allow it and install. Play Protect may warn you because the app is not from the Play Store.
3. The phone needs a screen lock (PIN or fingerprint). Without it, the app refuses to pair because it cannot protect its keys otherwise.

### 4. Pair the phone

1. In the management window on the PC, click **Handy koppeln** (pair phone). The PC address and a 16-character code appear.
2. In the app, enter the address and the code, tap **Koppeln** (pair) and confirm with fingerprint or PIN.

The code is valid once and for 3 minutes. A wrong attempt ends the pairing. Start it again on the PC.

### 5. Try it out

Tap **Sperren** (lock) on the phone: the PC locks. Then tap **Entsperren** (unlock) and enter the unlock password: the PC unlocks.

---

## Usage

### The app

There are four tabs at the bottom. Anything the phone is not allowed to do is hidden.

- **PC** shows the state as a large lock. Below it is a main button that always offers the right action: **Sperren** (lock) when the PC is unlocked and **Entsperren** (unlock) when it is locked. If the PC is unlocked and remote control is allowed on the PC, there is also **Fernsteuern** (remote control). Below that are **Neustart** (restart), **Aus** (shut down) and **Timer**. If the PC is off, it shows **PC starten** (start PC). Update notices for the PC and the app also appear on this tab.
- **Programme** (programs) lists all programs from the Start menu, with search and favorites.
- **Fenster** (windows) has **Bildschirm fernsteuern** (remote-control the screen) at the top. Below are the open windows with **Steuern** (control), bring to front, minimize and close. **Steuern** brings the window to the front and starts remote control right away. When closing, the program on the PC asks itself if anything is unsaved.
- **Optionen** (options) contains the PC profiles, the PC addresses, whether **PC starten** is ready, where the keys are stored, the rights of this phone, the paired devices, the **emergency stop**, the **PC program** section with version and update button, the app version and **Entkoppeln** (unpair).

The app asks for fingerprint or PIN when opened, and again at least every 2 minutes.

### Remote control

1. Allow **Fernsteuerung** (remote control) once in the management window on the PC. An unlock password must be set for this.
2. In the app, with the PC unlocked, tap **Fernsteuern** and enter the unlock password.
3. The app shows the PC screen. On the PC, a red banner appears at the top: "'phone name' is controlling this PC" with **Beenden** (end). The banner is only visible on the PC, not in the picture on the phone.

| Gesture | Effect on the PC |
|---|---|
| Tap | Left click at this spot (tap twice quickly = double click) |
| Long press | Right click |
| Long press, then drag | Hold the left mouse button and drag (move windows, select text) |
| Swipe with one finger | Scroll (up/down or sideways) |
| Two fingers | Zoom and pan the picture, like in a photo viewer |

In the top bar:

- **Beenden** ends the session. Pressing **Back** twice also ends it.
- **Tastatur** opens the phone keyboard. Typed text arrives on the PC, including umlauts. The keyboard learns nothing and makes no suggestions, because you may type passwords this way.
- **Tasten** shows a bar with **Strg** (Ctrl), **Alt**, **Shift**, **Win** (they apply to the next key, click or letter, e.g. **Strg** then **c** = copy), **Esc**, **Tab**, **Start**, arrows, **⌫**, **Entf** (Delete), **Enter**, **Pos1** (Home), **Ende** (End), **Bild ↑/↓** (Page Up/Down), **Einfg** (Insert), **Druck** (Print Screen) and **F1** to **F12**.
- **Bildschirm 1/2** switches the shown screen when there are several monitors.
- **Bild: Schnell / Normal / Scharf** sets the picture quality. **Schnell** (fast) for slow networks or on the go, **Scharf** (sharp) shows the screen at full resolution.

A hardware keyboard on the phone works too, including Ctrl, Alt and the Windows key.

The session ends by itself as soon as the app is no longer in the foreground (home button, screen off, phone call), the PC is locked, remote control or remote access is turned off on the PC, the phone is removed on the PC, there is no connection for 30 seconds, or there has been no input for 10 minutes. On the PC you can click **Beenden** at any time. Pressed keys and mouse buttons are always released at the end.

What does not work (on purpose, for security): windows of programs running **with administrator rights** can be seen but not operated. **User Account Control prompts**, **Ctrl+Alt+Del** and the **lock screen** only work directly on the PC. Remote control would need SYSTEM rights in the user's desktop for that, and that is exactly what it should not have. If such a prompt is open on the PC, the app says so.

### Restart and shut down

1. Tap **Neustart** (restart) or **Aus** (shut down). The app asks before anything happens.
2. The PC announces it and waits 30 seconds. The app shows a countdown with **Abbrechen** (cancel).
3. Then Windows closes open programs. Unsaved work is lost.

After a restart, someone has to sign in on the PC once. Only then does unlocking from the phone work again, because it needs a signed-in, locked session. Locking, programs and the status also only work again once someone is signed in.

### Start PC

If the PC is off, the app shows **Keine Verbindung** (no connection) and the button **PC starten** (start PC). A tap sends the start signal into the Wi-Fi: a "magic packet" (Wake-on-LAN). The network card of the switched-off PC waits for exactly that and turns it on. The app shows **Startet …** (starting) and connects by itself as soon as Windows is running. If the PC does not respond after about 2 minutes, the app says so.

What it needs:

- The PC is connected to the router with a **LAN cable**. Almost no PC wakes up over Wi-Fi.
- In the **BIOS/UEFI**, "Wake on LAN" or "Power On By PCI-E" is on and "ErP"/"EuP" is off.
- In Windows, on the network card (*Device Manager → Network adapters → Properties → Advanced*), "Wake on Magic Packet" is on, on some cards also "Shutdown Wake-On-Lan".
- The app has reached the PC once while it was on. It remembers its network card then.
- The phone is **on the same Wi-Fi** as the PC.

Whether the app can start the PC is shown under **Optionen → PC starten**: **Bereit** (ready, with the MAC address of the LAN card), **Noch nicht bereit** (not ready yet: the app has not reached the PC since the update) or **Nicht möglich** (not possible: the PC reported no LAN card).

To test without FernSperre: shut the PC down and choose "start computer" in your router's interface. On a FRITZ!Box this is under *Home Network → Network → edit PC*. If the PC turns on, it will work with the app too.

**On the go** this does not work: when the PC is off, Tailscale is not running either, and the start signal does not travel over the internet. Use your router's app for that, on a FRITZ!Box the MyFRITZ!App (*Home Network → device → Start*). As soon as the PC is running, FernSperre takes over via Tailscale.

After starting, someone has to sign in on the PC once, just like after a restart.

### The management window on the PC

- **Fernzugriff** (remote access, switch at the top right): off means no phone can do anything right now.
- **Alle pausieren** (pause all, top) and **Notfall-Stopp** (emergency stop, bottom) do the same thing: remote access off, a running remote session ended, timers and scheduled shutdowns cancelled. Turn it back on with the **Fernzugriff** switch.
- **Gekoppelte Handys** (paired phones): pair, see when a phone was last connected, and **remove** lost phones. A removed phone loses access immediately.
- **Entsperren per Handy** (unlock from phone): manage the Windows password and the unlock password, and allow or forbid unlocking.
- **Fernsteuerung** (remote control): allow or forbid. It is off by default. When off, the app does not show the **Fernsteuern** button, and a running session ends immediately.
- **Rechte…** (rights, or double-click a phone): per phone, what it may do: lock, unlock, power and timer, programs, windows, remote control. Also how long the access is valid (1 hour, 1 day, 1 week, unlimited) and whether it pauses after a time without commands (off, 15 minutes, 1 hour, 1 day). A guest is removed automatically when access expires. Another phone stays paired but can do nothing until you extend its access. The list then shows "abgelaufen" (expired). The column **Zuletzt verbunden** (last connected) shows "jetzt" (now) with the address while a phone is connected.
- **Gast koppeln…** (pair guest): like pairing a phone, but you choose rights and duration first. By default a guest may only lock. Guests **never** unlock and always need consent from someone at the PC for remote control.
- **Jede Sitzung hier am PC bestätigen** (confirm every session here on the PC): before every remote session, the PC asks "Erlauben / Ablehnen" (allow / deny). No answer within 20 seconds means no. Enter and Esc also mean no.
- **Gerade steuert …** (currently controlling) with **Beenden**: end a running remote session immediately.
- **Protokoll** (log): every access, every rejection, every pairing, every change of rights.

The **tray icon** also has **Notfall: Fernzugriff sofort stoppen** (emergency: stop remote access now). It works without administrator rights and without confirmation, so whoever sits at the PC can turn everything off at any time. Turning it back on only works in the management window.

### Timer

The **Timer** button sits next to restart and shut down. Windows announces a shutdown 30 seconds in advance, and sleep too. You can cancel in the app. The timer only lives in the service, so a restart of the PC or the service forgets it. For "program closed", the app lists the programs of your Windows account. It cannot end any of them.

### Connection and sessions

- The app shows the **response time** to the PC at the top (e.g. "Verbunden · 23 ms"). During remote control, the top bar shows response time, frames per second and data volume.
- A remote session **ends by itself after 10 minutes without input**, and immediately if the phone loses the right.
- Under **Optionen** in the app: the rights of this phone, all paired devices (who is connected, who is in control) and the **emergency stop**. If a phone you do not know is paired on the PC, the app shows it clearly the next time you open it.

---

## Updates from the app

From version 1.15 on, you update the PC program and the app directly from the phone, without downloading a new EXE. You have to install 1.15 or newer by hand once. Older versions cannot update themselves.

**PC program**

1. When opened, the app asks the PC whether there is a newer release. The PC checks the latest release of `notnixxus/FernSperre` on GitHub, at most every 30 minutes. **Optionen → Nach Updates suchen** (check for updates) checks right away, at most once a minute.
2. If there is one, a notice **"Neue Version … für den PC verfügbar"** (new version available for the PC) appears. Tap **PC aktualisieren** (update PC) and enter the unlock password.
3. The PC service downloads `FernSperre.exe` and `SHA256SUMS.txt` from the release and checks both. The size must match, the SHA-256 must match, and the file must carry exactly the release's version. It never accepts an older or equal version.
4. Then the new EXE installs itself: stop the service, replace the files, start the service. If something goes wrong, the previous EXE is restored automatically and the app shows the error. If Windows can only replace the file at the next restart, the app says so. The app is disconnected for about a minute and then reconnects by itself.

Who may do this: only paired phones with the **Unlock** right, and only with the unlock password. Guests see nothing of it. Wrong passwords count towards the same lockout as for unlocking.

**App**

Every `FernSperre.exe` carries the matching app. If it is newer than the app on the phone, the app shows "Neue App-Version … ist auf dem PC bereit" (new app version is ready on the PC). One tap on **Jetzt aktualisieren** (update now) is enough. After a PC update, the app checks right away. For Android, the regular app and the Alpha app are two different apps. The PC only offers an update to the variant it carries. The current releases carry the Alpha app.

- The app downloads its update only from the paired PC. Version, size and checksum arrive encrypted, and the download link is valid once and for 10 minutes.
- Before installing, the app checks checksum, package name, version and signature. Android only installs updates signed with the same key anyway.
- The first time, Android asks whether FernSperre may install apps. Turn it on, go back and tap again.

**Publishing a release so the updates arrive**

- Tag `vX.Y.Z`, matching the version in `pc/Program.cs` (`AssemblyFileVersion`) exactly, e.g. `v1.16.0`.
- Files: `FernSperre.exe` and `SHA256SUMS.txt` (line `<sha256>  FernSperre.exe`). The app is already inside the EXE. Also attach the APK so new users can install the app the first time.
- Do not mark it as "pre-release" or draft. The PC only takes the release GitHub lists as "Latest".
- The PC asks GitHub without signing in. This only works while this repository is public. If it becomes private, the PC no longer finds updates.

**Security, honestly:** the PC trusts what is in the GitHub release: HTTPS, only this one repository, only GitHub's download servers, checksum and version. The checksum protects against broken downloads, but not against someone who takes over your GitHub account. That person could upload a release that runs as SYSTEM. Protect the GitHub account with two-factor authentication. A separate release signature that only your key can produce would be the next step.

---

## On the go with Tailscale

FernSperre deliberately opens nothing to the internet. For on the go it uses [Tailscale](https://tailscale.com), a private, encrypted network between your own devices only (free for personal use).

1. Install Tailscale on the PC and sign in.
2. Install Tailscale on the phone from the Play Store and sign in with the same account.
3. The FernSperre management window then also shows an address `100.x.x.x`.
4. In the app, enter it under **Optionen → PC-Adresse über Tailscale** (PC address via Tailscale) and save.

The app first tries the address that worked last, then the other one. Tip: in the Tailscale admin console, set "Disable key expiry" for the PC, otherwise you have to sign in again every few months.

---

## Security

FernSperre can unlock a PC. That is why every layer is built so that a single mistake in one place is not enough.

### Connection

- **Pairing:** key exchange with ECDH (P-256) plus an 80-bit one-time code that is valid once and for 3 minutes. One failed attempt ends the pairing. Eavesdropping or guessing is not enough.
- **Every command and every response** is encrypted with AES-256 and signed with HMAC-SHA256. On top come a timestamp (±60 seconds) and a nonce, so old commands cannot be replayed.
- **Private networks only:** the service only accepts connections from private address ranges and from Tailscale (100.64.0.0/10, fd7a:115c:a1e0::/48). The firewall rule is limited the same way.
- **Lockout:** after 5 failed attempts within 10 minutes, an address is blocked for 30 minutes. After 30 failed attempts from anywhere, everything is closed for 15 minutes.

### Unlocking

- **Two passwords:** the phone never knows the Windows password. It only sends its own unlock password, encrypted.
- **Protection against guessing:** after 3 wrong unlock passwords there is a 5-minute pause. After 6, unlocking and remote control from the phone are turned off until they are allowed again on the PC. Both share the counter, so guessing via the other path does not work. The PC update shares it too.
- **Protection of the Windows account:** Windows locks an account after 10 wrong passwords. That is why FernSperre only allows 3 attempts within 10 minutes when storing the password.
- **The sign-in component checks for itself:** it only accepts requests from the real FernSperre service (SYSTEM). It only acts if its session is really locked and belongs to the account whose password is stored.
- **A rejected password turns unlocking off:** if Windows rejects the stored password during an unlock (e.g. because it was changed), FernSperre turns unlocking from the phone off immediately. That way no further attempt can drive the Windows account into lockout. FernSperre tries the second spelling of a Microsoft account (with and without `MicrosoftAccount\`) only until one has worked once.
- **Only its own lock screen:** every Windows session has its own channel to the sign-in component. The service checks that the real `LogonUI.exe` (SYSTEM) of exactly the locked session is at the other end. Otherwise it sends nothing and warns on the PC.

### PC

- **Secrets** are stored encrypted (DPAPI as SYSTEM) in `C:\ProgramData\FernSperre`. Only SYSTEM and administrators can access the folder.
- **The management window** and everything that changes rights (pairing, passwords, removal) requires administrator rights.
- **Processes check each other:** the background program, the management window and the sign-in component only talk through named pipes, and each checks that the real service is at the other end.
- **Open programs** only means entries from the Start menu. Arbitrary commands are not possible.
- **Remote control** is off by default and needs fingerprint or PIN on the phone **and** the unlock password at every start. Every session gets its own fresh keys (ECDH P-256), which are also bound to the pairing. Someone who later steals the phone's keys still cannot decrypt recorded sessions. Every message is encrypted with AES-256-CTR and signed with HMAC-SHA256, with a running number per direction. Forged, repeated or reordered messages end the session immediately and count as a failed attempt. The ticket for the picture connection is valid once, for 30 seconds, only for this phone and the same address. Only one phone is in control at a time. A banner on the PC shows which one, with **Beenden**. Start and end are logged and shown as a notice. Control runs with the normal rights of the signed-in user, never as SYSTEM. The service only passes through mouse, keys, text and picture requests from the phone, and ends the session as soon as the PC is locked, remote control or remote access is turned off, or the phone is removed.
- **Updates** only come from the latest release of this repository, are checked for size, SHA-256 and version, and never go backwards (see [Updates from the app](#updates-from-the-app)).
- **Log:** everything is logged and visible in the management window. Warnings also appear as a notice on the PC.
- **Start PC** is deliberately simple: the start signal is a normal Wake-on-LAN packet without a secret. Anyone on the same home network could turn the PC on with it, but nothing more. Access still requires a pairing, and signing in happens on the PC itself. The app only sends the signal after fingerprint or PIN and only into the local network.

### Phone

- **Keys in the hardware keystore** (in the "StrongBox" security chip if available). They cannot be read out and can only be used after fingerprint or PIN on an unlocked phone.
- **No screenshots** of the app (including the remote-controlled screen), **no cloud backup**.
- **Remote control ends** as soon as the app leaves the foreground. Nobody keeps controlling unnoticed in the background.

**Lost your phone?** Management window → select the phone → **Entfernen** (remove). From then on it has no access.

---

## How it works

```mermaid
flowchart LR
    subgraph Phone["Android phone"]
        APP["FernSperre app<br/>(WebView UI + Java)<br/>keys in Keystore"]
    end
    subgraph PC["Windows PC"]
        SVC["System service<br/>FernSperre.exe /dienst<br/>(SYSTEM, port 47811)"]
        AGT["Background program<br/>FernSperre.exe /agent<br/>(user session)"]
        CP["Sign-in component<br/>FernSperreCP.dll<br/>(lock screen)"]
        ADM["Management window<br/>FernSperre.exe /verwaltung<br/>(administrator)"]
    end
    GH["GitHub release<br/>(updates)"]
    APP -- "AES-256 + HMAC<br/>TCP 47811, home network/Tailscale" --> SVC
    APP -. "Remote control: own connection<br/>AES-256-CTR + HMAC, session keys" .-> SVC
    SVC -- "pipe FernSperre.Agent" --> AGT
    SVC -. "pipe FernSperre.Remote.(random)" .-> AGT
    SVC -- "pipe FernSperre.CP" --> CP
    ADM -- "pipe FernSperre.Admin" --> SVC
    SVC -. "HTTPS, only on request" .-> GH
```

- **System service** (`pc/Service.cs`, `pc/Core.cs`): runs as SYSTEM, holds the secrets, checks every request, locks the PC and shuts it down. It starts the background program in the signed-in user's session.
- **Background program** (`pc/Agent.cs`): the lock in the notification area. It only does what the service asks: start programs, list windows, bring them to the front, minimize, close, show notices.
- **Remote control** (`pc/Remote.cs`, `pc/RemoteSession.cs`, `pc/RemoteAgent.cs`): the app asks with `remote-open` over the normal encrypted connection (unlock password, new ECDH key). The service replies with its key and a one-time ticket. Then the app opens `GET /remote/<device>/<ticket>` and must prove with its first message that it has the session keys. For every session, the service creates a randomly named pipe that only the real background program of the signed-in user may open, and passes through only allowed messages. The background program captures the screen, sends only changed 64×64 tiles as JPEG (at most about 16 frames per second, at most 2 in flight) and performs mouse and keys with `SendInput`.
- **Sign-in component** (`cp/FernSperreCP.cpp`): a credential provider (V2) that Windows loads in the lock screen. When unlocking, it receives user, SID and password from the service, checks session and account and hands the sign-in to Windows. Diagnostics go to the Event Viewer (see below).
- **Management and setup** (`pc/Admin.cs`, `pc/Setup.cs`): a single EXE that installs itself. The DLL of the sign-in component and the phone app are embedded in the EXE.
- **Self-update** (`pc/SelfUpdate.cs`): asks GitHub for the latest release, downloads and checks it, and starts the new EXE with `/update-installieren`, which replaces the installation and restores the old EXE if anything fails.
- **Rights** (`pc/Access.cs`): one place decides what a phone may do. The service checks before every command and again afterwards. Commands to the background program carry the device, the rights version and a deadline, and the background program only executes them if the service still allows them. Every change of rights, every pause and the emergency stop invalidate old commands.
- **App** (`android/`): `MainActivity.java` provides a bridge to the UI `assets/index.html`. `RemoteActivity.java` is the remote-control screen (gestures, keyboard), `RemoteChannel.java` the encrypted picture connection. `Proto.java` speaks the protocol, `KeyVault.java` manages the keys in the Android Keystore (per PC profile), `Updater.java` installs app updates from the PC and `Wake.java` builds and sends the start signal. The service reports which network card to wake with every status request (MAC, address, netmask of the LAN cards).

---

## Troubleshooting

| Message | Solution |
|---|---|
| **PC nicht erreichbar** (PC unreachable) | Same Wi-Fi? Does the address in the app match the one in the management window? On the go: is Tailscale running on both devices? From Android 17 on, the app needs the "nearby devices / local network" permission. |
| **Uhrzeit weicht ab** (clock differs) | Turn on "set time automatically" on both phone and PC. |
| **Windows password rejected (error 1326)** although it is correct | If you only sign in with a PIN, Windows often does not know your current Microsoft password. Under *Settings → Accounts → Sign-in options*, turn off "For improved security, only allow Windows Hello sign-in …". Then press Windows key + L, choose the key icon under "Sign-in options" and unlock once with the Microsoft password. Then store the password again in the management window. |
| **Account temporarily locked (error 1909)** | Wait 10 minutes and try again. |
| **Windows rejected the password … unlocking from the phone is now off** | Did you change your Windows password? Store it again in the management window and turn **Entsperren per Handy** back on. Turning it off protects your account from the Windows account lockout. |
| **Sign-in sent, but the PC still reports locked** | Wait a few seconds and look at the status. Sometimes Windows takes longer. If it stays locked: restart the PC once and check the Event Viewer (below). |
| **Wrong unlock password / pause / turned off** | Wait for the pause to end. Forgotten? Set a new one in the management window and allow "Entsperren per Handy" and "Fernsteuerung" again. |
| **Unlock does nothing** | Restart the PC once. Turn off the "only Windows Hello" switch (see above). Check the Event Viewer (below). |
| **Start PC does nothing** | Is the PC on a LAN cable? Is the phone on the same Wi-Fi? Does "start computer" in the router interface work? If not, check the BIOS setting and the network card (see [Start PC](#start-pc)). On some PCs it helps to turn off Windows Fast Startup (*Control Panel → Power Options → Choose what the power buttons do → Turn on fast startup*). |
| **A window cannot be closed** | The window runs with administrator rights. Windows does not let a normal program touch such windows. |
| **No "Fernsteuern" button** | The PC must be unlocked. Allow **Fernsteuerung** in the management window and set an unlock password. |
| **Remote control: "Das Hintergrundprogramm am PC …"** (background program) | The lock icon in the notification area is missing. Sign out and back in once, or restart the PC. |
| **Remote control: clicks do not reach a window** | The program runs with administrator rights. Windows does not let remote control (normal rights) touch it. Start the program without administrator rights. |
| **Remote control: "Windows-Sicherheitsabfrage offen"** (security prompt open) | A User Account Control prompt is open. It can only be confirmed directly on the PC. |
| **Remote control is choppy** | Choose **Bild: Schnell** at the top. On the go via Tailscale, the network is often slower than at home. |
| **Remote control ends when I briefly switch apps** | That is intentional: the session ends as soon as the app is no longer in the foreground. |
| **Zugriff verweigert** (access denied) | The phone was removed on the PC. Unpair in the app and pair again. |
| **No PC update offered** | The PC program must be 1.15 or newer. The release must be the "Latest" release, not a pre-release, with `FernSperre.exe` and `SHA256SUMS.txt`, and its tag must be higher than the installed version. The repository must be public. |
| **App update not offered** | The app must be 1.15 or newer (the 1.13 Alpha never offers updates for itself: install the APK once by hand). The PC only offers its own app variant (regular or Alpha). |

**Event Viewer:** *Windows Logs → Application*, source **FernSperre**. The sign-in component writes:

| ID | Meaning |
|---|---|
| 1 | Sign-in component ready in the lock screen (with scenario) |
| 2 | Channel to the service could not be created or opened |
| 3 | Unlock request received or rejected (with reason) |
| 4 | Sign-in handed to Windows |
| 5 | Result of the sign-in (0x0 = success) |

The service log is in `C:\ProgramData\FernSperre\protokoll.txt` (administrators only) and in the management window under **Protokoll**.

---

## Building it yourself

### Requirements

| Tool | Used for | Default path in the build script | Environment variable |
|---|---|---|---|
| Windows 10/11 x64 with PowerShell 5.1 | everything | – | – |
| clang for mingw (x86_64-w64-mingw32), e.g. from [llvm-mingw](https://github.com/mstorsjo/llvm-mingw) or Windhawk | sign-in component (DLL) | `C:\Program Files\Windhawk\Compiler\bin\clang++.exe` | `FS_CLANG` |
| C# compiler `csc.exe` (Roslyn, e.g. from Visual Studio 2022 or the Build Tools) | PC program | `…\Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe` | `FS_CSC` |
| .NET Framework 4.7.1 Targeting Pack (reference assemblies) | PC program | `C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1` | `FS_NETFX_REF` |
| JDK 21 | app | `%USERPROFILE%\dev\jdk21` | `FS_JDK` |
| Android SDK with platform 37 and build tools | app | `%USERPROFILE%\dev\android-sdk` | `FS_ANDROID_SDK` |
| Node.js | checks the app script for syntax errors before building | `%USERPROFILE%\dev\node\node.exe` | `FS_NODE` |

Gradle downloads itself on the first build (Gradle wrapper).

### Signing the Android app

There are two variants:

- **Regular app** (`de.notnixxus.fernsperre`, build type `release`): signed with your own release key. Copy `android/signing.properties.example` to `android/signing.properties` and enter the keystore data.
- **Alpha app** (`de.notnixxus.fernsperre.alpha`, build type `alpha`): signed with the Android debug key (`%USERPROFILE%\.android\debug.keystore`). The current releases use this variant.

For a completely new installation you can create a new release key:

```powershell
cd android
keytool -genkeypair -v -keystore fernsperre-release.jks -alias fernsperre -keyalg RSA -keysize 4096 -validity 10000
copy signing.properties.example signing.properties   # then enter the passwords
```

Important: updates only work if every new app version is signed with the **same** key. Android refuses an update with a different key, and then the only way is to uninstall and pair again. Keep keystores, the debug keystore of the Alpha included, and passwords safe and **never** put them in Git.

### Build

```powershell
# PC program only (embeds the most recently built app, if present)
powershell -ExecutionPolicy Bypass -File build.ps1

# app and PC program
powershell -ExecutionPolicy Bypass -File build.ps1 -Apk
```

The results go into the folder `FernSperre` **next to** the source folder:

- `FernSperre.exe`: PC program with the embedded sign-in component and, if present at build time, the embedded app
- `FernSperre.apk`: Android app

Order in the script: first the DLL, then the program icon, then (with `-Apk`) the app, finally the EXE. The EXE comes last because it carries the app for the phone update. For a new version, raise `AssemblyFileVersion` and `AssemblyInformationalVersion` in `pc/Program.cs` and `versionCode`/`versionName` in `android/app/build.gradle`. Otherwise neither the PC nor the app offers it as an update.

---

## Tests

| Test | What it checks | How to run |
|---|---|---|
| **Protocol** (`test/TestClient.java`) | Pairing, encryption, wrong keys and forged responses, locking, unlock password including the pause, programs, windows, shutdown with cancel, the start signal (structure, rejecting wrong targets, sending and receiving), the app update and the PC update (offer, password required, never installs in test mode), against a test server | see below |
| **Rights and self-update** (`test/AccessTests.cs`, `test/UpdateTests.cs`, `test/CoreTests.cs`) | Rights per phone and guest. For updates: version comparison without going backwards, checksum list, only the fixed repository and GitHub's download servers, wrong size or checksum discards the update, who may update | `powershell -File test\alpha.ps1` |
| **Sign-in component** (`test/cp_harness.cpp`) | Loads the DLL like Windows does: both scenarios, V2 interfaces, SID, rejections and the FSU2 protocol | build with clang and run |
| **UI** (`test/make-preview.ps1`) | Creates `test/ui-vorschau.html`: the real app UI with a simulated counterpart, usable in the browser | `powershell -File test\make-preview.ps1` |

Protocol test against the built-in test server (loopback only, port 47812, never actually locks):

```powershell
$exe = "..\FernSperre\FernSperre.exe"
Start-Process $exe "/testserver $env:TEMP\fstest Geheim-42"
javac -encoding UTF-8 -d $env:TEMP\fsjava android\app\src\main\java\de\notnixxus\fernsperre\Proto.java android\app\src\main\java\de\notnixxus\fernsperre\Wake.java test\TestClient.java
java -cp $env:TEMP\fsjava TestClient (Get-Content $env:TEMP\fstest\code.txt)
```

The preview shows different states via the anchor in the address, e.g. `ui-vorschau.html#gesperrt` (locked), `#countdown`, `#aus` (off), `#startet` (starting), `#programme`, `#koppeln` (pairing), `#fernsteuern`, `#pcupdate`. The remote-control screen itself is native (Java) and can only be seen in the real app.

---

## Project structure

```
FernSperre/
├─ build.ps1                  builds DLL, app and EXE
├─ pc/                        PC program (C#, .NET Framework 4.7.1, WinForms)
│  ├─ Program.cs              entry point: setup, /dienst, /agent, /verwaltung, /update-installieren, /testserver
│  ├─ Service.cs              Windows service, lock/unlock, shutdown, admin pipe
│  ├─ Core.cs                 network, pairing, protocol, commands, lockout
│  ├─ Access.cs               rights, guests, deadlines, checks for commands to the background program
│  ├─ Agent.cs                background program: programs, windows, notices
│  ├─ Remote.cs               remote control: encrypted channel and message types
│  ├─ RemoteSession.cs        remote control in the service: rules, forwarding, ending
│  ├─ RemoteAgent.cs          remote control in the user session: screen pictures, mouse, keys, banner
│  ├─ PowerTimer.cs           timer: shutdown / sleep after a time, network quiet, program exit
│  ├─ Procs.cs                program list for the timer (user session)
│  ├─ Admin.cs                management window
│  ├─ Setup.cs                install, update, uninstall
│  ├─ SelfUpdate.cs           self-update from the GitHub release (check, download, hand over to the installer)
│  ├─ Store.cs                encrypted storage (DPAPI)
│  ├─ Native.cs               Windows API (sessions, pipes, tokens)
│  ├─ Common.cs               helpers (JSON, protocol messages, paths)
│  └─ Ui.cs                   dark look: buttons, switches, dialogs
├─ cp/                        sign-in component (C++, credential provider V2)
├─ android/                   app (Java + WebView, no third-party libraries, minSdk 30)
│  └─ app/src/main/
│     ├─ assets/index.html    the whole UI
│     └─ java/…/fernsperre/   MainActivity, RemoteActivity, RemoteChannel, Proto, KeyVault, Profiles, LockWidget, Updater, Wake …
├─ test/                      protocol test, unit tests, DLL test, UI preview
└─ docs/bilder/               images for this README
```

---

## Limitations

- **Windows 10/11 (x64) and Android 11 or newer only.**
- **After a restart or a start**, someone has to sign in on the PC once before unlocking from the phone works again.
- **Start PC** needs a LAN cable on the PC and only works from the same Wi-Fi. On the go, start the PC through your router's app.
- **Windows of programs with administrator rights** cannot be closed, brought to the front or remote-controlled. Windows protects them from normal programs.
- **Remote control** only works while the PC is unlocked. User Account Control, Ctrl+Alt+Del and the lock screen cannot be operated remotely. Sound and files are not transferred.
- **No virtual game controller:** that would need a third-party kernel driver (ViGEmBus) that is no longer maintained.
- **Sleep** via the timer can be unreliable on devices with "Modern Standby" (many newer laptops). Use shutdown there.
- **No notifications while the app is closed:** that would need an internet server, and FernSperre deliberately has none.
- **"Only Windows Hello"** must be off so that Windows accepts signing in with a password.
- **No Play Store:** the app is installed directly (APK) and updates itself through the PC.
- **Self-update only from 1.15 on**, and only while this repository is public (see [Updates from the app](#updates-from-the-app)).
- **The PC must be reachable:** on the same network or via Tailscale. There is deliberately no path over the open internet.
- **The interface is German only.**
