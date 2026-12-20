# FernSperre

**Den Windows-PC mit dem Android-Handy sperren, entsperren, starten, herunterfahren und fernsteuern – im Heimnetz und von unterwegs.**

FernSperre besteht aus zwei Teilen: einem Programm für den PC (Windows 10/11) und einer App für das Handy (Android 11 oder neuer). Nach dem einmaligen Koppeln steuert das Handy den PC über eine verschlüsselte Verbindung. Ein Server im Internet, ein Konto oder ein Abo braucht es nicht.

## Inhalt

- [Downloads](#downloads)
- [Neu in 1.10.1 Alpha 2](#neu-in-1101-alpha-2)
- [Live-Bedienung einrichten](#live-bedienung-einrichten)
- [Was FernSperre kann](#was-fernsperre-kann)
- [So sieht es aus](#so-sieht-es-aus)
- [Einrichten in 5 Schritten](#einrichten-in-5-schritten)
- [Bedienung](#bedienung)
- [Von unterwegs mit Tailscale](#von-unterwegs-mit-tailscale)
- [Sicherheit](#sicherheit)
- [So funktioniert es intern](#so-funktioniert-es-intern)
- [App-Updates über den PC](#app-updates-über-den-pc)
- [Wenn etwas nicht geht](#wenn-etwas-nicht-geht)
- [Selbst bauen](#selbst-bauen)
- [Tests](#tests)
- [Projektaufbau](#projektaufbau)
- [Grenzen](#grenzen)

---

## Downloads

| Version | Windows | Android |
|---|---|---|
| **Stabil** | [v1.10.0 – EXE](https://github.com/notnixxus/FernSperre/releases/download/v1.10.0/FernSperre.exe) | [v1.9.1 – APK](https://github.com/notnixxus/FernSperre/releases/download/v1.9.1/FernSperre.apk) |
| **1.10.1 Alpha 2** | [EXE](https://github.com/notnixxus/FernSperre/releases/download/v1.10.1-alpha.2/FernSperre.exe) | [Alpha-APK](https://github.com/notnixxus/FernSperre/releases/download/v1.10.1-alpha.2/FernSperre-Alpha.apk) |

[Alle Releases](https://github.com/notnixxus/FernSperre/releases) · [SHA-256-Prüfsummen für Alpha 2](https://github.com/notnixxus/FernSperre/releases/download/v1.10.1-alpha.2/SHA256SUMS.txt)

**Windows 10/11 (x64) · Android 11 oder neuer**

## Neu in 1.10.1 Alpha 2

**Vom Handy ins gewünschte Fenster.** Mit **+ Live** startest du ein Programm und gelangst zur Fensterauswahl. Öffne dort **Live** und tippe auf **Bedienen**, um die Freigabe am PC anzufragen. Das Fenster bleibt auch im Querformat sichtbar. Über **Bild** blendest du die Werkzeugleiste aus und über **Menü** wieder ein.

<p align="center">
  <img src="docs/bilder/alpha2-remote.png" width="880" alt="Live-Ansicht im Querformat mit freigegebenem Editor und Bedienelementen">
</p>

### Live-Bedienung einrichten

1. Aktualisiere am PC die EXE und installiere auf dem Handy die Alpha-APK. Wer Alpha 1 nutzt, kann die APK mit demselben Signierzertifikat direkt aktualisieren. Die reguläre Android-App nutzt ein eigenes Paket. Bei der ersten Alpha-Installation ist eine neue Kopplung nötig.
2. Wähle das Handy in der PC-Verwaltung aus. Aktiviere unter **Rechte…** die Rechte **Fenster steuern**, **Live-Ansicht** und **Live-Bedienung**. Zum Starten von Apps brauchst du zusätzlich **Programme**.
3. Wähle am Handy unter **Fenster** ein sichtbares Fenster, tippe auf **Live → Bedienen** und bestätige am entsperrten PC den Gerätenamen und das Fenster. Die Freigabe läuft maximal zehn Minuten und lässt sich am PC über **Sofort beenden** schließen.
4. Wechsle zwischen **Ansicht** zum Zoomen und **Antippen** zum Bedienen. Tippe auf ein Textfeld und öffne **Schreiben**. In unterstützten Windows-Editoren fügt **Einfügen** am Cursor ein oder ersetzt die Auswahl. In anderen unterstützten Textfeldern wird der Text angehängt. **Am PC kopieren** legt den Text in die Windows-Zwischenablage. Mit Strg+V kannst du ihn dort einfügen.

Die Bedienung setzt das freigegebene Fenster im Vordergrund voraus. Windows muss die jeweilige Schaltfläche, Liste oder das Eingabefeld für die Bedienung zugänglich machen. Passwortfelder sind gesperrt. Bei Spielen, Anwendungen mit eigener Oberfläche und erhöhten Rechten können einzelne oder alle Aktionen fehlen.

### Programme, Farben und Werkzeuge

<p align="center">
  <img src="docs/bilder/alpha2-dashboard.png" width="30%" alt="Startseite im Nachtmodus mit mintfarbenem Akzent">
  <img src="docs/bilder/alpha2-colors.png" width="30%" alt="Helles Profil mit Farbwahl und Hex-Eingabe">
  <img src="docs/bilder/alpha2-catalog.png" width="30%" alt="Schwarze Programmliste mit Öffnen und Live-Start">
</p>

- **Programme** zeigt auch Treffer jenseits der ersten 300 Einträge. Fehlt eine App, wähle am PC über das Schloss im Infobereich **Programm freigeben…** und eine lokale EXE. Aktualisiere danach die Liste am Handy. Die Auswahl gilt für alle Geräte mit Programmrecht bis zum Ende des Hintergrundprogramms. **Zusätzliche Programme entfernen** widerruft diese Freigaben.
- **Profil** speichert pro PC die Darstellung **Nacht**, **Schwarz** oder **Hell**. Wähle eine von sechs Akzentfarben oder gib einen Hex-Wert ein. Der sichtbare Farbton passt sich für bessere Lesbarkeit an.
- **Fenster** bietet eine Suche, den Speicherbedarf des jeweiligen Prozesses und den Status minimierter Fenster. Die Live-Ansicht hat die Bildmodi **Auto**, **Flüssig** und **Details**.
- **Dateien** kann die ausgewählten Dateien auf Bilder filtern. Bei gleichen Namen hast du die Wahl zwischen Anhalten, Überspringen und einer nummerierten Kopie.

<p align="center">
  <img src="docs/bilder/alpha2-typing.png" width="34%" alt="Texteingabe mit Einfügen und Am PC kopieren">
  <img src="docs/bilder/alpha2-live-tools.png" width="34%" alt="Mediensteuerung, PowerPoint und Systemwerte">
</p>

Die sechs Bilder stammen aus der App-Vorschau mit Beispieldaten. Die angezeigten Messwerte und der Editorinhalt sind simuliert.

[Alpha 2 auf GitHub](https://github.com/notnixxus/FernSperre/releases/tag/v1.10.1-alpha.2) · [Quellcode der Alpha 2](https://github.com/notnixxus/FernSperre/tree/v1.10.1-alpha.2)

### Weitere Funktionen seit Alpha 1

Die Alpha-EXE aktualisiert die vorhandene FernSperre-Installation am PC einschließlich Windows-Dienst und Anmeldebaustein.

| Funktion | Möglichkeiten |
|---|---|
| 📁 **Dateien und Ordner** | Austauschordner durchsuchen, ausgewählte Dateien und Ordner in beide Richtungen übertragen, suchen, Favoriten für die Sitzung, kleine Bilder und Texte als Vorschau ansehen. |
| ⏸️ **Übertragungen** | Fortschritt, Pause und Abbruch, Teilen aus anderen Android-Apps, neue Uploads umbenennen oder während der Freigabe zurückholen. |
| 🖥️ **Live-Ansicht und Werkzeuge** | Zoom, Schwenken, Fensteraktionen, Wiedergabe- und Lautstärkesteuerung, PowerPoint-Folien im Vordergrund und Mikrofonstummschaltung. |
| 📊 **Systemdiagnose** | CPU, GPU, RAM, Netzwerk, Laufwerke, Sensoren und Windows-Update-Status, soweit Windows die Werte liefert. |
| ⏱️ **Timer** | Neustart oder Herunterfahren mit 30 Sekunden bis zwei Stunden Vorlauf, inklusive Abbruch. |
| 📱 **Mehrere PCs** | Eigene Profile mit Symbol, Farbe und Programmfavoriten, Homescreen-Widget und Benachrichtigungen. |
| 🔐 **Gerätesicherheit** | Individuelle Rechte, Gastzugang, Inaktivitätslimit und sofortiges Pausieren des Fernzugriffs. |

### Dateien zwischen PC und Handy übertragen

1. Installiere die Alpha-EXE und die separate Alpha-APK, anschließend kopple das Handy.
2. Wähle am PC unter **Gekoppelte Handys → Rechte…** das Recht **Dateifreigabe**. Für Medien und Diagnose gibt es das separate Recht **Werkzeuge**.
3. Tippe auf dem Handy unter **Dateien** auf **Ordner öffnen**. Bestätige am entsperrten PC die Anfrage, wähle einen Austauschordner und öffne ihn am Handy erneut.
4. Zum Senden wählst du Dateien, Fotos oder einen Ordner am Handy und bestätigst **Senden**. Zum Empfangen wählst du einen Zielordner am Handy und anschließend **Speichern** oder **Ordner sichern** beim gewünschten PC-Eintrag.

Die Freigabe endet nach zehn Minuten oder über **Sofort beenden** am PC. Für Dateien, Werkzeuge und Live-Bedienung kann jeweils nur eine dieser Freigaben aktiv sein. Pro Übertragung sind bis zu 500 unterstützte Dateien und 512 MiB möglich. Pro PC-Freigabe sind maximal 512 MiB Upload möglich. Leere Ordner, versteckte Dateien und nicht unterstützte Formate werden ausgelassen. Vorhandene PC-Dateien werden vor Überschreiben geschützt.

### Alpha testen und später den Originalschlüssel nachtragen

Die Alpha wurde mit einer eigenen Android-Signatur gebaut. Für ein späteres Update der regulären APK benötigst du den ursprünglichen Keystore und Alias. Kopiere dafür lokal `android/signing.properties.example` nach `android/signing.properties`, trage die Daten des Originalschlüssels ein und baue die reguläre App aus den Alpha-Quellen neu. Die lokale Konfigurationsdatei und der Schlüssel bleiben außerhalb von Git. Bei der regulären App bleiben Paketname und Signatur für ein Update identisch.

[Ausführliche Alpha-Anleitung mit Signierung, Build und Testablauf](https://github.com/notnixxus/FernSperre/blob/v1.10.1-alpha/docs/alpha-1.10.1.md)

| Automatische Prüfung für Alpha 2 | Ergebnis |
|---|---|
| Kernlogik, Berechtigungen, Dateien, Werkzeuge und Profile | 156 Prüfungen bestanden |
| Protokolltest mit der fertigen Windows-EXE | 32 Prüfungen bestanden |
| Oberfläche mit simulierter Gegenstelle | Bestanden |
| APK-Signatur und erneute SHA-256-Prüfung der GitHub-Downloads | Bestanden |

Der Praxistest mit einem echten Android-Gerät und installiertem Windows-Dienst steht noch aus. Weitere Entwicklungsideen sind freie Maus- und Tastatursteuerung, automatische Synchronisierung, Audio- und Videostreaming und spezielle OBS- und Spotify-Anbindungen.

---

## Was FernSperre kann

Die folgenden Funktionen und Anleitungen gelten für die reguläre Version. Die Neuerungen der Alpha sind im Abschnitt oben beschrieben.

| Funktion | Was passiert am PC |
|---|---|
| **Sperren** | Der PC zeigt sofort den Sperrbildschirm (wie Windows-Taste + L). |
| **Entsperren** | Echtes Entsperren über den Windows-Sperrbildschirm. Vorher fragt die App ein eigenes Entsperr-Passwort ab. |
| **Neustart / Herunterfahren** | Der PC startet nach 30 Sekunden neu oder fährt herunter. Bis dahin lässt es sich in der App abbrechen. |
| **PC starten** | Ist der PC aus, schickt die App ein Startsignal (Wake-on-LAN) ins WLAN und der PC geht an. Braucht ein LAN-Kabel am PC. |
| **Programme öffnen** | Alles, was im Startmenü steht. Favoriten lassen sich mit einem Stern oben anheften. |
| **Fenster steuern** | Offene Fenster nach vorne holen, minimieren oder schließen. |
| **Live-Ansicht** | Ein offenes Fenster live auf dem Handy ansehen, auch wenn es am PC verdeckt ist. |
| **Status sehen** | Gesperrt, entsperrt, niemand angemeldet, Fernzugriff pausiert oder nicht erreichbar. |
| **App aktualisieren** | Wenn eine passende APK in der PC-Software eingebettet ist, lädt die App sie mit einem Tipp vom eigenen PC. |

Dazu kommt am PC eine Verwaltung: Handys koppeln und entfernen, Passwörter festlegen, Fernzugriff pausieren und ein Protokoll aller Zugriffe ansehen.

---

## So sieht es aus

Die Screenshots zeigen die reguläre Oberfläche vor der Alpha.

### Handy

<p>
  <img src="docs/bilder/handy-programme.png" width="200" alt="Programme öffnen">
  <img src="docs/bilder/handy-fenster.png" width="200" alt="Offene Fenster">
  <img src="docs/bilder/handy-pin.png" width="200" alt="Entsperr-Passwort eingeben">
  <img src="docs/bilder/handy-frage.png" width="200" alt="Rückfrage vor dem Neustart">
</p>
<p>
  <img src="docs/bilder/handy-aus.png" width="200" alt="PC ist aus: PC starten">
  <img src="docs/bilder/handy-koppeln.png" width="200" alt="Mit dem PC koppeln">
  <img src="docs/bilder/handy-einstellungen.png" width="200" alt="Einstellungen">
</p>

Die App ist schwarz gehalten. Rot erscheint nur, wenn es etwas bedeutet: der PC ist gesperrt, eine Aktion ist folgenreich (Herunterfahren, Entkoppeln) oder etwas ist schiefgegangen.

### PC

<p>
  <img src="docs/bilder/pc-verwaltung.png" width="440" alt="Verwaltung am PC">
  <img src="docs/bilder/pc-koppeln.png" width="380" alt="Handy koppeln">
</p>
<p>
  <img src="docs/bilder/pc-einrichten.png" width="440" alt="Installieren und aktualisieren">
  <img src="docs/bilder/pc-rueckfrage.png" width="320" alt="Rückfrage vor dem Entfernen">
</p>

---

## Einrichten in 5 Schritten

Die fertigen Dateien liegen unter [Downloads](#downloads). Wähle die Windows-EXE und die passende Android-APK für die gewünschte Version. Für die Alpha gibt es eine [eigene Anleitung](https://github.com/notnixxus/FernSperre/blob/v1.10.1-alpha/docs/alpha-1.10.1.md).

### 1. Am PC installieren

1. `FernSperre.exe` starten und **Installieren** klicken. Windows fragt einmal nach Adminrechten.
2. Danach öffnet sich die Verwaltung. Später findest du sie im Startmenü unter „FernSperre“ oder per Doppelklick auf das Schloss im Infobereich (unten rechts).

Installiert werden:

- ein **Systemdienst** „FernSperre“, der mit Windows startet und nur verschlüsselte Befehle gekoppelter Handys annimmt,
- ein **Anmeldebaustein** für den Sperrbildschirm (Credential Provider), nur für das Entsperren per Handy,
- eine **Firewall-Regel** für Port 47811, nur für Heimnetz und Tailscale,
- das **Schloss-Symbol** im Infobereich, das Hinweise zeigt, wenn das Handy etwas tut.

### 2. Die zwei Passwörter für das Entsperren

Zum Entsperren per Handy braucht FernSperre zwei Dinge. Beides wird in der Verwaltung eingerichtet.

- **Windows-Passwort hinterlegen.** Windows braucht es, um sich zu entsperren. Bei einem Microsoft-Konto ist das das Passwort des Kontos, nicht die Windows-PIN. FernSperre prüft es sofort und speichert es verschlüsselt so, dass nur der Systemdienst es lesen kann. Es geht nie aufs Handy und nie ins Netz.
- **Entsperr-Passwort festlegen.** Ein eigenes Passwort mit mindestens 6 Zeichen, das nicht das Windows-Passwort sein darf. Die App fragt es vor jedem Entsperren ab, geprüft wird es am PC. Gespeichert wird nur ein Prüfwert (PBKDF2), nicht das Passwort selbst.

Dann den Schalter **Entsperren per Handy → Erlaubt** einschalten.

### 3. App aufs Handy

1. `FernSperre.apk` aufs Handy bringen (Kabel, Cloud, Mail) und antippen.
2. Android fragt, ob die Dateien-App Apps installieren darf. Erlauben und installieren. Play Protect warnt eventuell, weil die App nicht aus dem Play Store kommt.
3. Das Handy braucht eine Bildschirmsperre (PIN oder Fingerabdruck). Ohne sie verweigert die App das Koppeln, weil sie ihre Schlüssel sonst nicht schützen kann.

### 4. Handy koppeln

1. Am PC in der Verwaltung **Handy koppeln** klicken. Es erscheinen die PC-Adresse und ein 16-stelliger Code.
2. In der App Adresse und Code eintippen, **Koppeln** tippen und mit Fingerabdruck oder PIN bestätigen.

Der Code gilt einmal und 3 Minuten. Ein falscher Versuch beendet die Kopplung, dann am PC neu starten.

### 5. Ausprobieren

Am Handy **Sperren** tippen: der PC sperrt sich. Dann **Entsperren** tippen und das Entsperr-Passwort eingeben: der PC entsperrt sich.

---

## Bedienung

### Die App

Unten gibt es vier Bereiche:

- **PC** zeigt den Zustand als großes Schloss. Darunter liegt ein Hauptknopf, der immer das Passende anbietet: **Sperren**, wenn der PC entsperrt ist, und **Entsperren**, wenn er gesperrt ist. Darunter **Neustart** und **Herunterfahren**. Ist der PC aus, steht dort **PC starten**.
- **Programme** listet alle Programme aus dem Startmenü, mit Suche und Favoriten.
- **Fenster** zeigt die offenen Fenster mit **Live**, **Nach vorne**, **Minimieren** und **Schließen**. Beim Schließen fragt das Programm am PC selbst nach, wenn etwas ungespeichert ist.
- **Live** zeigt das Fenster als Bild, etwa ein- bis zweimal pro Sekunde, nur wenn sich etwas ändert. Antippen vergrößert, Querformat geht auch. Unten sind die drei Fenster-Knöpfe und **Pause**. Bei langsamer Verbindung werden die Bilder von selbst kleiner. Minimierte Fenster zeigen kein Bild (erst **Nach vorne holen**), bei gesperrtem PC auch nicht. Alle 2 Minuten fragt die App erneut nach Fingerabdruck oder PIN.
- **Einstellungen** enthält die PC-Adressen, ob **PC starten** bereit ist, wo die Schlüssel liegen, die App-Version und **Entkoppeln**.

Die App fragt beim Öffnen nach Fingerabdruck oder PIN, und spätestens alle 2 Minuten wieder.

### Neustart und Herunterfahren

1. **Neustart** oder **Herunterfahren** tippen. Die App fragt nach, bevor etwas passiert.
2. Der PC kündigt es an und wartet 30 Sekunden. Die App zeigt einen Countdown mit **Abbrechen**.
3. Danach schließt Windows offene Programme. Ungespeichertes geht dabei verloren.

Nach einem Neustart muss sich jemand einmal am PC anmelden. Erst dann geht Entsperren per Handy wieder, weil es eine angemeldete, gesperrte Sitzung braucht. Sperren, Programme und der Status gehen erst wieder, wenn jemand angemeldet ist.

### PC starten

Ist der PC aus, zeigt die App **Keine Verbindung** und den Knopf **PC starten**. Ein Tipp schickt das Startsignal ins WLAN, ein „Magic Packet“ (Wake-on-LAN). Die Netzwerkkarte des ausgeschalteten PCs wartet genau darauf und schaltet ihn ein. Die App zeigt **Startet …** und verbindet sich von selbst, sobald Windows läuft. Meldet sich der PC nach gut 2 Minuten nicht, sagt die App das.

Was es dafür braucht:

- Der PC hängt per **LAN-Kabel** am Router. Über WLAN wacht fast kein PC auf.
- Im **BIOS/UEFI** ist „Wake on LAN“ bzw. „Power On By PCI-E“ an und „ErP“/„EuP“ aus.
- In Windows ist bei der Netzwerkkarte (*Geräte-Manager → Netzwerkadapter → Eigenschaften → Erweitert*) „Bei Magic Packet aufwecken“ an, bei manchen Karten zusätzlich „Wake-On-Lan herunterfahren“.
- Die App hat den PC einmal erreicht, während er an war. Dabei merkt sie sich seine Netzwerkkarte.
- Das Handy ist **im selben WLAN** wie der PC.

Ob die App den PC starten kann, steht unter **Einstellungen → PC starten**: **Bereit** (mit der MAC-Adresse der LAN-Karte), **Noch nicht bereit** (die App hat den PC seit dem Update noch nicht erreicht) oder **Nicht möglich** (der PC hat keine LAN-Karte gemeldet).

Testen ohne FernSperre: PC herunterfahren und in der Oberfläche des Routers „Computer starten“ wählen, bei einer FRITZ!Box unter *Heimnetz → Netzwerk → PC bearbeiten*. Geht der PC an, klappt es auch mit der App.

**Von unterwegs** geht das so nicht: Ist der PC aus, läuft auch Tailscale nicht, und das Startsignal kommt nicht über das Internet. Dafür gibt es die App des Routers, bei einer FRITZ!Box die MyFRITZ!App (*Heimnetz → Gerät → Starten*). Sobald der PC läuft, übernimmt FernSperre über Tailscale.

Nach dem Starten muss sich jemand einmal am PC anmelden, genau wie nach einem Neustart.

### Die Verwaltung am PC

- **Fernzugriff** (Schalter oben rechts): aus heißt, kein Handy kann gerade etwas tun. Praktisch, um kurz alles zu stoppen.
- **Gekoppelte Handys**: koppeln, sehen, wann ein Handy zuletzt da war, und verlorene Handys **entfernen**. Ein entferntes Handy hat sofort keinen Zugriff mehr.
- **Entsperren per Handy**: Windows-Passwort und Entsperr-Passwort verwalten und das Entsperren erlauben oder verbieten.
- **Live-Ansicht von Fenstern**: erlauben oder verbieten. Ausgeschaltet zeigt die App den Knopf **Live** nicht mehr.
- **Protokoll**: jeder Zugriff, jede Abweisung, jede Kopplung.

---

## Von unterwegs mit Tailscale

FernSperre öffnet absichtlich nichts ins Internet. Für unterwegs nutzt es [Tailscale](https://tailscale.com), ein privates, verschlüsseltes Netz nur zwischen deinen eigenen Geräten (für Privatnutzer kostenlos).

1. Tailscale am PC installieren und anmelden.
2. Tailscale am Handy aus dem Play Store installieren und mit demselben Konto anmelden.
3. In der FernSperre-Verwaltung steht dann zusätzlich eine Adresse `100.x.x.x`.
4. In der App unter **Einstellungen → PC-Adresse über Tailscale** eintragen und speichern.

Die App versucht zuerst die zuletzt funktionierende Adresse, dann die andere. Tipp: In der Tailscale-Verwaltung beim PC „Disable key expiry“ setzen, sonst muss man sich dort alle paar Monate neu anmelden.

---

## Sicherheit

FernSperre kann einen PC entsperren. Deshalb ist jede Stufe so gebaut, dass ein Fehler an einer Stelle allein nicht reicht.

### Verbindung

- **Koppeln:** Schlüsseltausch mit ECDH (P-256) plus 80-Bit-Einmalcode, der einmal und 3 Minuten gilt. Ein Fehlversuch beendet die Kopplung. Mitlesen oder Erraten reicht nicht.
- **Jeder Befehl und jede Antwort** ist mit AES-256 verschlüsselt und mit HMAC-SHA256 signiert. Dazu kommen Zeitstempel (±60 Sekunden) und eine Einmal-Nummer, alte Befehle lassen sich also nicht wieder abspielen.
- **Nur private Netze:** Der Dienst nimmt nur Verbindungen aus privaten Adressbereichen und aus Tailscale (100.64.0.0/10, fd7a:115c:a1e0::/48) an. Die Firewall-Regel gilt ebenfalls nur dafür.
- **Ausgesperrt:** Nach 5 Fehlversuchen in 10 Minuten ist eine Adresse 30 Minuten gesperrt. Nach 30 Fehlversuchen von überall ist 15 Minuten lang alles zu.

### Entsperren

- **Zwei Passwörter:** Das Handy kennt das Windows-Passwort nie. Es schickt nur das eigene Entsperr-Passwort, verschlüsselt.
- **Schutz vor Raten:** Nach 3 falschen Entsperr-Passwörtern gibt es 5 Minuten Pause. Nach 6 wird Entsperren per Handy abgeschaltet, bis es am PC wieder erlaubt wird.
- **Schutz des Windows-Kontos:** Windows sperrt ein Konto nach 10 falschen Passwörtern. FernSperre lässt beim Hinterlegen darum nur 3 Versuche in 10 Minuten zu.
- **Der Anmeldebaustein prüft selbst:** Er nimmt Aufträge nur vom echten FernSperre-Dienst (SYSTEM) an. Er greift nur ein, wenn seine Sitzung wirklich gesperrt ist und dem Konto gehört, für das das Passwort hinterlegt ist.
- **Abgelehntes Passwort schaltet ab:** Lehnt Windows das hinterlegte Passwort beim Entsperren ab (etwa weil es geändert wurde), schaltet FernSperre das Entsperren per Handy sofort ab. So kann kein weiterer Versuch das Windows-Konto in die Kontosperre treiben. Die zweite Schreibweise eines Microsoft-Kontos (mit und ohne `MicrosoftAccount\`) probiert FernSperre nur so lange, bis eine einmal funktioniert hat.
- **Nur der eigene Sperrbildschirm:** Jede Windows-Sitzung hat ihre eigene Leitung zum Anmeldebaustein. Der Dienst prüft, dass am anderen Ende das echte `LogonUI.exe` (SYSTEM) genau der gesperrten Sitzung sitzt, sonst sendet er nichts und warnt am PC.

### PC

- **Geheimnisse** liegen verschlüsselt (DPAPI als SYSTEM) in `C:\ProgramData\FernSperre`. Nur SYSTEM und Administratoren haben Zugriff auf den Ordner.
- **Verwaltung** und alles, was Rechte ändert (koppeln, Passwörter, entfernen), geht nur mit Adminrechten.
- **Prozesse prüfen einander:** Hintergrundprogramm, Verwaltung und Anmeldebaustein reden nur über Named Pipes und prüfen jeweils, dass am anderen Ende der echte Dienst sitzt.
- **Programme öffnen** verwendet Einträge aus dem Startmenü und in Alpha 2 zusätzlich die lokal freigegebenen Programme. Das Handy übermittelt jeweils eine Programm-ID.
- **Live-Ansicht** zeigt immer nur das eine gewählte Fenster, nie den ganzen Bildschirm. Die Bilder laufen über dieselbe verschlüsselte Verbindung. Sobald ein Handy zuschaut, erscheint am PC ein Hinweis und ein Eintrag im Protokoll. Programme, die ihren Inhalt schützen (z. B. manche Passwort-Manager), liefern kein Bild. In der Verwaltung lässt sich die Live-Ansicht ganz abschalten.
- **Protokoll:** Alles wird mitgeschrieben und ist in der Verwaltung zu sehen. Warnungen erscheinen zusätzlich als Hinweis am PC.
- **PC starten** ist bewusst einfach: Das Startsignal ist ein normales Wake-on-LAN-Paket ohne Geheimnis. Jeder im selben Heimnetz könnte den PC damit einschalten, mehr aber nicht. Zugriff gibt es danach trotzdem nur mit Kopplung, und anmelden muss man sich am PC selbst. Die App sendet das Signal nur nach Fingerabdruck oder PIN und nur ins lokale Netz.

### Handy

- **Schlüssel im Hardware-Schlüsselspeicher** (wenn vorhanden im Sicherheitschip „StrongBox“). Sie lassen sich nicht auslesen und sind nur nach Fingerabdruck oder PIN bei entsperrtem Handy nutzbar.
- **Keine Screenshots** der App, **keine Sicherung** in die Cloud.

**Handy verloren?** Verwaltung → Handy auswählen → **Entfernen**. Ab sofort hat es keinen Zugriff mehr.

---

## So funktioniert es intern

```mermaid
flowchart LR
    subgraph Handy["Android-Handy"]
        APP["FernSperre-App<br/>(WebView-Oberfläche + Java)<br/>Schlüssel im Keystore"]
    end
    subgraph PC["Windows-PC"]
        SVC["Systemdienst<br/>FernSperre.exe /dienst<br/>(SYSTEM, Port 47811)"]
        AGT["Hintergrundprogramm<br/>FernSperre.exe /agent<br/>(Sitzung des Benutzers)"]
        CP["Anmeldebaustein<br/>FernSperreCP.dll<br/>(im Sperrbildschirm)"]
        ADM["Verwaltung<br/>FernSperre.exe /verwaltung<br/>(mit Adminrechten)"]
    end
    APP -- "AES-256 + HMAC<br/>TCP 47811, Heimnetz/Tailscale" --> SVC
    SVC -- "Pipe FernSperre.Agent" --> AGT
    SVC -- "Pipe FernSperre.CP" --> CP
    ADM -- "Pipe FernSperre.Admin" --> SVC
```

- **Systemdienst** (`pc/Service.cs`, `pc/Core.cs`): läuft als SYSTEM, hält die Geheimnisse, prüft jede Anfrage, sperrt den PC und fährt ihn herunter. Er startet das Hintergrundprogramm in der Sitzung des angemeldeten Benutzers.
- **Hintergrundprogramm** (`pc/Agent.cs`): Schloss im Infobereich. Es führt nur aus, was der Dienst verlangt: Programme starten, Fenster auflisten, nach vorne holen, minimieren, schließen, Hinweise zeigen.
- **Anmeldebaustein** (`cp/FernSperreCP.cpp`): ein Credential Provider (V2), den Windows im Sperrbildschirm lädt. Beim Entsperren bekommt er vom Dienst Benutzer, SID und Passwort, prüft Sitzung und Konto und übergibt die Anmeldung an Windows. Diagnose steht in der Ereignisanzeige (siehe unten).
- **Verwaltung und Einrichtung** (`pc/Admin.cs`, `pc/Setup.cs`): eine einzige EXE, die sich selbst installiert. Die DLL des Anmeldebausteins ist in der EXE eingebettet. Je nach Build kann die reguläre Handy-App ebenfalls enthalten sein.
- **App** (`android/`): `MainActivity.java` stellt eine Brücke zur Oberfläche `assets/index.html` bereit. `Proto.java` spricht das Protokoll, `KeyVault.java` verwaltet die Schlüssel im Android Keystore, `Updater.java` installiert Updates vom PC und `Wake.java` baut und sendet das Startsignal. Welche Netzwerkkarte geweckt werden muss, meldet der Dienst bei jeder Statusabfrage (MAC, Adresse, Netzmaske der LAN-Karten).

---

## App-Updates über den PC

Wenn `FernSperre.exe` eine neuere, passend signierte reguläre APK enthält, meldet die App beim nächsten Öffnen „Neue App-Version … ist auf dem PC bereit“. Ein Tipp auf **Jetzt aktualisieren** genügt. Die veröffentlichten Windows-EXEs v1.10.0, v1.10.1-alpha und v1.10.1-alpha.2 werden ohne eingebettete APK ausgeliefert. Installiere die passende APK separat über [Downloads](#downloads).

- Die App lädt das Update nur vom gekoppelten PC. Version, Größe und Prüfsumme kommen verschlüsselt, der Download-Link gilt einmal und 10 Minuten.
- Vor der Installation prüft die App Prüfsumme, Paketname, Version und Signatur. Android installiert ohnehin nur Updates mit demselben Schlüssel.
- Beim ersten Mal fragt Android, ob FernSperre Apps installieren darf. Einschalten, zurück und nochmal tippen.

---

## Wenn etwas nicht geht

| Meldung | Lösung |
|---|---|
| **PC nicht erreichbar** | Gleiches WLAN? Stimmt die Adresse in der App mit der in der Verwaltung? Unterwegs: Läuft Tailscale auf beiden Geräten? Ab Android 17 muss die App „Geräte in der Nähe / lokales Netzwerk“ dürfen. |
| **Uhrzeit weicht ab** | Auf Handy und PC „Uhrzeit automatisch einstellen“ einschalten. |
| **Windows-Passwort wird abgelehnt (Fehler 1326)**, obwohl es stimmt | Wer sich nur mit PIN anmeldet, dessen aktuelles Microsoft-Passwort kennt Windows oft nicht. Unter *Einstellungen → Konten → Anmeldeoptionen* „Für mehr Sicherheit nur Windows Hello-Anmeldung … zulassen“ ausschalten. Dann Windows-Taste + L, unter „Anmeldeoptionen“ das Schlüssel-Symbol wählen und einmal mit dem Microsoft-Passwort entsperren. Danach das Passwort in der Verwaltung neu hinterlegen. |
| **Konto vorübergehend gesperrt (Fehler 1909)** | 10 Minuten warten, dann nochmal. |
| **Windows hat das Passwort abgelehnt … Entsperren per Handy ist jetzt abgeschaltet** | Windows-Passwort geändert? In der Verwaltung neu hinterlegen und den Schalter **Entsperren per Handy** wieder einschalten. Das Abschalten schützt dein Konto vor der Windows-Kontosperre. |
| **Anmeldung abgeschickt, der PC meldet sich aber noch als gesperrt** | Ein paar Sekunden warten und den Status ansehen, manchmal braucht Windows länger. Bleibt er gesperrt: PC einmal neu starten und in der Ereignisanzeige nachsehen (unten). |
| **Falsches Entsperr-Passwort / Pause / abgeschaltet** | Pause abwarten. Vergessen? In der Verwaltung neu festlegen und „Entsperren per Handy“ wieder erlauben. |
| **Entsperren tut nichts** | PC einmal neu starten. Den „nur Windows Hello“-Schalter (siehe oben) ausschalten. In der Ereignisanzeige nachsehen (unten). |
| **PC starten tut nichts** | Hängt der PC am LAN-Kabel? Ist das Handy im selben WLAN? Klappt „Computer starten“ in der Router-Oberfläche? Wenn nicht: BIOS-Einstellung und Netzwerkkarte prüfen (siehe [PC starten](#pc-starten)). Bei manchen PCs hilft es, den Windows-Schnellstart auszuschalten (*Systemsteuerung → Energieoptionen → Auswählen, was beim Drücken von Netzschaltern geschehen soll → Schnellstart aktivieren*). |
| **Fenster lässt sich nicht schließen** | Das Fenster läuft mit Adminrechten. Windows lässt ein normales Programm nicht an solche Fenster heran. |
| **Live-Ansicht bleibt schwarz** | PC gesperrt, Fenster minimiert, oder das Programm gibt sein Bild nicht heraus (geschützte Inhalte, manche Spiele im Vollbild). |
| **Zugriff verweigert** | Das Handy wurde am PC entfernt. In der App entkoppeln und neu koppeln. |

**Ereignisanzeige:** *Windows-Protokolle → Anwendung*, Quelle **FernSperre**. Dort schreibt der Anmeldebaustein mit:

| ID | Bedeutung |
|---|---|
| 1 | Anmeldebaustein im Sperrbildschirm bereit (mit Szenario) |
| 2 | Leitung zum Dienst konnte nicht angelegt oder geöffnet werden |
| 3 | Entsperr-Auftrag erhalten oder abgelehnt (mit Grund) |
| 4 | Anmeldung an Windows übergeben |
| 5 | Ergebnis der Anmeldung (0x0 = erfolgreich) |

---

## Selbst bauen

### Was du brauchst

| Werkzeug | Wofür | Standardpfad im Build-Skript | Umgebungsvariable |
|---|---|---|---|
| Windows 10/11 x64 mit PowerShell 5.1 | alles | – | – |
| clang für mingw (x86_64-w64-mingw32), z. B. aus [llvm-mingw](https://github.com/mstorsjo/llvm-mingw) oder Windhawk | Anmeldebaustein (DLL) | `C:\Program Files\Windhawk\Compiler\bin\clang++.exe` | `FS_CLANG` |
| C#-Compiler `csc.exe` (Roslyn, z. B. aus Visual Studio 2022 oder den Build Tools) | PC-Programm | `…\Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe` | `FS_CSC` |
| .NET Framework 4.7.1 Targeting Pack (Referenzassemblys) | PC-Programm | `C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1` | `FS_NETFX_REF` |
| JDK 21 | App | `%USERPROFILE%\dev\jdk21` | `FS_JDK` |
| Android SDK mit Platform 37 und Build-Tools | App | `%USERPROFILE%\dev\android-sdk` | `FS_ANDROID_SDK` |
| Node.js | prüft das App-Skript vor dem Bauen auf Syntaxfehler | `%USERPROFILE%\dev\node\node.exe` | `FS_NODE` |

Gradle lädt sich beim ersten Bauen selbst (Gradle-Wrapper).

### Android-App signieren

Die App wird mit einem eigenen Schlüssel signiert. Verwende für Updates den ursprünglichen Keystore, damit der Zertifikatfingerabdruck gleich bleibt. Der Schlüssel und `android/signing.properties` gehören außerhalb von Git.

Für eine ganz neue, separat signierte Installation kannst du einen neuen Schlüssel erzeugen.

```powershell
cd android
keytool -genkeypair -v -keystore fernsperre-release.jks -alias fernsperre -keyalg RSA -keysize 4096 -validity 10000
copy signing.properties.example signing.properties   # dann Passwörter eintragen
```

Wichtig: Updates über den PC funktionieren nur, wenn jede neue App-Version mit **demselben** Schlüssel signiert ist. Schlüssel und Passwörter also gut aufheben.

### Bauen

```powershell
# nur PC-Programm (nimmt die zuletzt gebaute App, falls vorhanden, mit hinein)
powershell -ExecutionPolicy Bypass -File build.ps1

# App und PC-Programm
powershell -ExecutionPolicy Bypass -File build.ps1 -Apk
```

Die Ergebnisse landen im Ordner `FernSperre` **neben** dem Quellcode-Ordner:

- `FernSperre.exe`: PC-Programm mit eingebettetem Anmeldebaustein und, falls beim Build vorhanden, eingebetteter regulärer App
- `FernSperre.apk`: Android-App

Reihenfolge im Skript: erst die DLL, dann das Programmsymbol, dann (mit `-Apk`) die App, zuletzt die EXE. Die EXE kommt zuletzt, weil sie die App für das Update auf dem Handy in sich trägt. Bei einer neuen App-Version in `android/app/build.gradle` `versionCode` erhöhen, sonst bietet der PC sie nicht als Update an.

---

## Tests

| Test | Was er prüft | Aufruf |
|---|---|---|
| **Protokoll** (`test/TestClient.java`) | Koppeln, Verschlüsselung, falsche Schlüssel und gefälschte Antworten, Sperren, Entsperr-Passwort samt Pause, Programme, Fenster, Herunterfahren mit Abbrechen, das Startsignal (Aufbau, Ablehnung falscher Ziele, Senden und Empfangen) und das App-Update, gegen einen Testserver | siehe unten |
| **Anmeldebaustein** (`test/cp_harness.cpp`) | Lädt die DLL wie Windows: beide Szenarien, V2-Schnittstellen, SID, Ablehnungen und das Protokoll FSU2 | mit clang bauen und starten |
| **Oberfläche** (`test/make-preview.ps1`) | Erzeugt `test/ui-vorschau.html`: die echte App-Oberfläche mit gespielter Gegenstelle, im Browser bedienbar | `powershell -File test\make-preview.ps1` |

Protokolltest gegen den eingebauten Testserver (nur Loopback, Port 47812, sperrt nie wirklich):

```powershell
$exe = "..\FernSperre\FernSperre.exe"
Start-Process $exe "/testserver $env:TEMP\fstest Geheim-42"
javac -encoding UTF-8 -d $env:TEMP\fsjava android\app\src\main\java\de\notnixxus\fernsperre\Proto.java android\app\src\main\java\de\notnixxus\fernsperre\Wake.java test\TestClient.java
java -cp $env:TEMP\fsjava TestClient (Get-Content $env:TEMP\fstest\code.txt)
```

Im [Quellcode der Alpha 2](https://github.com/notnixxus/FernSperre/tree/v1.10.1-alpha.2) kannst du die Beispielansichten über `ui-vorschau.html#remote`, `#typing`, `#dashboard`, `#colors`, `#catalog` und `#live-tools` aufrufen. Für den Protokolltest mit einer EXE ohne eingebettete App ergänze `--no-apk` hinter dem Kopplungscode.

---

## Projektaufbau

```
FernSperre-Quellcode/
├─ build.ps1                  baut DLL, App und EXE
├─ pc/                        PC-Programm (C#, .NET Framework 4.7.1, WinForms)
│  ├─ Program.cs              Einstieg: Einrichtung, /dienst, /agent, /verwaltung, /testserver
│  ├─ Service.cs              Windows-Dienst, Sperren/Entsperren, Herunterfahren, Admin-Pipe
│  ├─ Core.cs                 Netzwerk, Koppeln, Protokoll, Befehle, Aussperren
│  ├─ Agent.cs                Hintergrundprogramm: Programme, Fenster, Hinweise
│  ├─ Admin.cs                Verwaltung
│  ├─ Setup.cs                Installieren, Aktualisieren, Entfernen
│  ├─ Store.cs                verschlüsselter Speicher (DPAPI)
│  ├─ Native.cs               Windows-API (Sitzungen, Pipes, Token)
│  ├─ Common.cs               Hilfen (JSON, Protokoll-Nachrichten, Pfade)
│  └─ Ui.cs                   dunkles Aussehen: Knöpfe, Schalter, Dialoge
├─ cp/                        Anmeldebaustein (C++, Credential Provider V2)
├─ android/                   App (Java + WebView, ohne Fremdbibliotheken, minSdk 30)
│  └─ app/src/main/
│     ├─ assets/index.html    gesamte Oberfläche
│     └─ java/…/fernsperre/   MainActivity, Proto, KeyVault, Updater, UpdateReceiver, Wake
├─ test/                      Protokolltest, DLL-Test, Vorschau
└─ docs/bilder/               Bilder für diese Anleitung
```

---

## Grenzen

- **Nur Windows 10/11 (x64) und Android 11 oder neuer.**
- **Nach einem Neustart oder dem Starten** muss sich einmal jemand am PC anmelden, bevor Entsperren per Handy wieder geht.
- **PC starten** braucht ein LAN-Kabel am PC und klappt nur aus demselben WLAN. Von unterwegs startet man den PC über die App des Routers.
- **Fenster von Programmen mit Adminrechten** lassen sich nicht schließen oder nach vorne holen. Windows schützt sie vor normalen Programmen.
- **„Nur Windows Hello“** muss aus sein, damit Windows die Anmeldung mit Passwort annimmt.
- **Kein Play Store:** Die App wird direkt installiert (APK) und aktualisiert sich über den PC.
- **Der Rechner muss erreichbar sein:** im selben Netz oder über Tailscale. Einen Weg über das offene Internet gibt es absichtlich nicht.
