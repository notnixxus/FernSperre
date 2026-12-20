# FernSperre

**Den Windows-PC mit dem Android-Handy sperren, entsperren, starten, herunterfahren und fernsteuern – im Heimnetz und von unterwegs.**

FernSperre besteht aus zwei Teilen: einem Programm für den PC (Windows 10/11) und einer App für das Handy (Android 11 oder neuer). Nach dem einmaligen Koppeln steuert das Handy den PC über eine verschlüsselte Verbindung. Ein Server im Internet, ein Konto oder ein Abo braucht es nicht.

<p align="center">
  <img src="docs/bilder/handy-entsperrt.png" width="230" alt="App: PC ist entsperrt">
  <img src="docs/bilder/handy-gesperrt.png" width="230" alt="App: PC ist gesperrt">
  <img src="docs/bilder/handy-countdown.png" width="230" alt="App: PC fährt in 20 Sekunden herunter">
</p>

---

## Inhalt

- [Downloads](#downloads)
- [Aktueller Stand im Quellcode](#aktueller-stand-im-quellcode)
- [Neu in 1.10.1 Alpha](#neu-in-1101-alpha)
- [Was FernSperre kann](#was-fernsperre-kann)
- [So sieht es aus](#so-sieht-es-aus)
- [Einrichten in 5 Schritten](#einrichten-in-5-schritten)
- [Bedienung](#bedienung)
- [Von unterwegs mit Tailscale](#von-unterwegs-mit-tailscale)
- [Sicherheit](#sicherheit)
- [So funktioniert es intern](#so-funktioniert-es-intern)
- [Updates aus der App](#updates-aus-der-app)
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
| **1.10.1 Alpha** | [EXE](https://github.com/notnixxus/FernSperre/releases/download/v1.10.1-alpha/FernSperre.exe) | [Alpha-APK](https://github.com/notnixxus/FernSperre/releases/download/v1.10.1-alpha/FernSperre-Alpha.apk) |

[Alle Releases](https://github.com/notnixxus/FernSperre/releases) · [SHA-256-Prüfsummen für die Alpha](https://github.com/notnixxus/FernSperre/releases/download/v1.10.1-alpha/SHA256SUMS.txt)

**Windows 10/11 (x64) · Android 11 oder neuer**

## Aktueller Stand im Quellcode

`main` ist schlanker als die 1.10.1 Alpha (PC-Programm 1.15.0, App 1.15). **Neu in 1.15:** PC-Programm und App lassen sich aus der App heraus aktualisieren (siehe [Updates aus der App](#updates-aus-der-app)). Dabei geblieben sind Sperren, Entsperren, Starten, Ausschalten mit Timer, Programme, Fenster, die **Fernsteuerung**, Rechte und Gäste, Notfall-Stopp, mehrere PC-Profile und das Widget. **Für diesen Stand gibt es noch kein Release und noch keinen Test auf echter Hardware.** Wer ihn nutzen will, baut ihn selbst (siehe [Selbst bauen](#selbst-bauen)).

Was sich gegenüber der Alpha ändert:

- Die **Live-Ansicht** ist weg. An ihre Stelle tritt die **Fernsteuerung** (Bildschirm sehen und mit Fingern und Tastatur bedienen), auch direkt im Reiter **Fenster**.
- **Entfernt:** Dateiaustausch, Medien- und Lautstärkesteuerung, Systemmonitor, Taskmanager und die Werkzeuge (Folien, Diagnose, Updates). Weniger Funktionen heißt auch weniger, was angegriffen werden kann.
- Die Rechte heißen jetzt: Sperren, Entsperren, Ausschalten und Timer, Programme, Fenster, Fernsteuern. Handys, die schon vor den Rechten gekoppelt waren, behalten alle sechs.
- **Gäste** werden nach Ablauf automatisch entfernt. Andere Handys mit Ablaufzeit bleiben gekoppelt, dürfen danach aber nichts mehr, bis du den Zugang am PC verlängerst.
- Der Knopf **Notfall-Stopp** ersetzt „Alles pausieren“: Fernzugriff aus, Fernsteuerung beendet, Kopplung, Timer und geplantes Herunterfahren abgebrochen.

## Neu in 1.10.1 Alpha

*Dieser Abschnitt beschreibt die veröffentlichte Alpha. Dateiaustausch und Werkzeuge sind im aktuellen Quellcode wieder entfernt.*

Die [Vorabversion](https://github.com/notnixxus/FernSperre/releases/tag/v1.10.1-alpha) erweitert FernSperre um Dateiaustausch, Werkzeuge und mehrere PC-Profile. Die Android-App „FernSperre Alpha“ kann parallel zur regulären App installiert werden und erhält eine eigene Kopplung. Die Alpha-EXE aktualisiert die vorhandene FernSperre-Installation am PC einschließlich Windows-Dienst und Anmeldebaustein.

| Funktion | Möglichkeiten |
|---|---|
| 📁 **Dateien und Ordner** | Austauschordner durchsuchen, ausgewählte Dateien und Ordner in beide Richtungen übertragen, suchen, Favoriten für die Sitzung, kleine Bilder und Texte als Vorschau ansehen. |
| ⏸️ **Übertragungen** | Fortschritt, Pause und Abbruch, Teilen aus anderen Android-Apps, neue Uploads umbenennen oder während der Freigabe zurückholen. |
| 🖥️ **Live-Ansicht und Werkzeuge** | Zoom, Schwenken, Fensteraktionen, Wiedergabe- und Lautstärkesteuerung, PowerPoint-Folien im Vordergrund und Mikrofonstummschaltung. Im aktuellen Quellcode ist die Live-Ansicht durch die Fernsteuerung ersetzt. |
| 📊 **Systemdiagnose** | CPU, GPU, RAM, Netzwerk, Laufwerke, Sensoren und Windows-Update-Status, soweit Windows die Werte liefert. |
| ⏱️ **Timer** | Neustart oder Herunterfahren mit 30 Sekunden bis zwei Stunden Vorlauf, inklusive Abbruch. |
| 📱 **Mehrere PCs** | Eigene Profile mit Symbol, Farbe und Programmfavoriten, Homescreen-Widget und Benachrichtigungen. |
| 🔐 **Gerätesicherheit** | Individuelle Rechte, Gastzugang, Inaktivitätslimit und sofortiges Pausieren des Fernzugriffs. |

### Dateien zwischen PC und Handy übertragen

1. Installiere die Alpha-EXE und die separate Alpha-APK, anschließend kopple das Handy.
2. Wähle am PC unter **Gekoppelte Handys → Rechte…** das Recht **Dateifreigabe**. Für Medien und Diagnose gibt es das separate Recht **Werkzeuge**.
3. Tippe auf dem Handy unter **Dateien** auf **Ordner öffnen**. Bestätige am entsperrten PC die Anfrage, wähle einen Austauschordner und öffne ihn am Handy erneut.
4. Zum Senden wählst du Dateien, Fotos oder einen Ordner am Handy und bestätigst **Senden**. Zum Empfangen wählst du einen Zielordner am Handy und anschließend **Speichern** oder **Ordner sichern** beim gewünschten PC-Eintrag.

Die Freigabe endet nach zehn Minuten oder über **Sofort beenden** am PC. Es kann jeweils eine Datei- oder Werkzeugsitzung aktiv sein. Pro Übertragung sind bis zu 500 unterstützte Dateien und 512 MiB möglich. Pro PC-Freigabe sind maximal 512 MiB Upload möglich. Leere Ordner, versteckte Dateien und nicht unterstützte Formate werden ausgelassen. Vorhandene PC-Dateien werden vor Überschreiben geschützt.

### Alpha testen und später den Originalschlüssel nachtragen

Die Alpha wurde mit einer eigenen Android-Signatur gebaut. Für ein späteres Update der regulären APK benötigst du den ursprünglichen Keystore und Alias. Kopiere dafür lokal `android/signing.properties.example` nach `android/signing.properties`, trage die Daten des Originalschlüssels ein und baue die reguläre App aus den Alpha-Quellen neu. Die lokale Konfigurationsdatei und der Schlüssel bleiben außerhalb von Git. Bei der regulären App bleiben Paketname und Signatur für ein Update identisch.

[Ausführliche Alpha-Anleitung mit Signierung, Build und Testablauf](https://github.com/notnixxus/FernSperre/blob/v1.10.1-alpha/docs/alpha-1.10.1.md)

| Automatische Prüfung beim Alpha-Release | Ergebnis |
|---|---|
| Kernlogik, Berechtigungen, Dateien, Werkzeuge und Profile | 131 Prüfungen bestanden |
| Protokolltest mit der fertigen Windows-EXE | 32 Prüfungen bestanden |
| Oberfläche mit simulierter Gegenstelle | Bestanden |
| APK-Signatur und erneute SHA-256-Prüfung der GitHub-Downloads | Bestanden |

Der Praxistest mit einem echten Android-Gerät und installiertem Windows-Dienst steht noch aus. Freie Maus- und Tastatursteuerung, automatische Synchronisierung, Streaming und dedizierte OBS-/Spotify-Anbindungen waren damals weitere Entwicklungsideen; Maus und Tastatur gibt es im aktuellen Quellcode über die Fernsteuerung.

[Alpha-Quellcode und Hinweise](https://github.com/notnixxus/FernSperre/tree/v1.10.1-alpha) · [Pull Request #2](https://github.com/notnixxus/FernSperre/pull/2)

---

## Was FernSperre kann

Die folgenden Funktionen und Anleitungen beschreiben den aktuellen Quellcode.

| Funktion | Was passiert am PC |
|---|---|
| **Sperren** | Der PC zeigt sofort den Sperrbildschirm (wie Windows-Taste + L). |
| **Entsperren** | Echtes Entsperren über den Windows-Sperrbildschirm. Vorher fragt die App ein eigenes Entsperr-Passwort ab. |
| **Neustart / Herunterfahren** | Der PC startet nach 30 Sekunden neu oder fährt herunter. Bis dahin lässt es sich in der App abbrechen. |
| **PC starten** | Ist der PC aus, schickt die App ein Startsignal (Wake-on-LAN) ins WLAN und der PC geht an. Braucht ein LAN-Kabel am PC. |
| **Programme öffnen** | Alles, was im Startmenü steht. Favoriten lassen sich mit einem Stern oben anheften. |
| **Fenster steuern** | Offene Fenster nach vorne holen, minimieren, schließen oder direkt fernsteuern. |
| **Fernsteuern** | Den Bildschirm des PCs auf dem Handy sehen und mit Fingern und Tastatur bedienen, ähnlich wie AnyDesk. Am PC zeigt ein Hinweis, welches Handy gerade steuert. |
| **Timer** | Herunterfahren oder Energie sparen nach einer Zeit, sobald ein Download fertig ist (Netzwerk ruhig) oder sobald ein bestimmtes Programm beendet ist. |
| **Rechte und Gäste** | Pro Handy festlegen, was es darf. Gastzugänge mit Ablaufzeit, z. B. für Familie. |
| **Notfall-Stopp** | Ein Tipp in der App, im Taskleisten-Symbol oder in der Verwaltung: Fernzugriff aus, Fernsteuerung beendet, Timer weg. |
| **Status sehen** | Gesperrt, entsperrt, niemand angemeldet, Fernzugriff pausiert oder nicht erreichbar. |
| **App aktualisieren** | Wenn eine passende APK in der PC-Software eingebettet ist, lädt die App sie mit einem Tipp vom eigenen PC. |

Dazu kommt am PC eine Verwaltung: Handys und Gäste koppeln und entfernen, Rechte festlegen, Passwörter festlegen, Fernzugriff pausieren, eine laufende Fernsteuerung beenden und ein Protokoll aller Zugriffe ansehen.

---

## So sieht es aus

Die Screenshots zeigen die reguläre Oberfläche vor der Alpha.

### Handy

<p>
  <img src="docs/bilder/handy-programme.png" width="200" alt="Programme öffnen">
  <img src="docs/bilder/handy-fenster.png" width="200" alt="Offene Fenster">
  <img src="docs/bilder/handy-pin.png" width="200" alt="Entsperr-Passwort eingeben">
  <img src="docs/bilder/handy-fernsteuern.png" width="200" alt="Fernsteuern starten">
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

Unten gibt es vier Bereiche (was ein Handy nicht darf, wird ausgeblendet):

- **PC** zeigt den Zustand als großes Schloss. Darunter liegt ein Hauptknopf, der immer das Passende anbietet: **Sperren**, wenn der PC entsperrt ist, und **Entsperren**, wenn er gesperrt ist. Ist der PC entsperrt und die Fernsteuerung am PC erlaubt, gibt es zusätzlich **Fernsteuern**. Darunter **Neustart** und **Herunterfahren**. Ist der PC aus, steht dort **PC starten**.
- **Programme** listet alle Programme aus dem Startmenü, mit Suche und Favoriten.
- **Fenster** hat oben **Bildschirm fernsteuern** (wie AnyDesk). Darunter stehen die offenen Fenster mit **Steuern**, **Nach vorne**, **Minimieren** und **Schließen**. **Steuern** holt das Fenster nach vorne und startet gleich die Fernsteuerung. Beim Schließen fragt das Programm am PC selbst nach, wenn etwas ungespeichert ist.
- **Optionen** enthält die PC-Profile, die PC-Adressen, ob **PC starten** bereit ist, wo die Schlüssel liegen, die Rechte dieses Handys, die gekoppelten Geräte, den **Notfall-Stopp**, die App-Version und **Entkoppeln**.

Die App fragt beim Öffnen nach Fingerabdruck oder PIN, und spätestens alle 2 Minuten wieder.

### Fernsteuern

1. Am PC in der Verwaltung **Fernsteuerung** erlauben (einmalig). Dafür muss ein Entsperr-Passwort festgelegt sein.
2. In der App bei entsperrtem PC **Fernsteuern** tippen und das Entsperr-Passwort eingeben.
3. Die App zeigt den Bildschirm des PCs. Am PC erscheint oben ein roter Hinweis „„Handyname“ steuert diesen PC“ mit **Beenden**. Der Hinweis ist nur am PC zu sehen, nicht im Bild auf dem Handy.

| Geste | Wirkung am PC |
|---|---|
| Tippen | Linksklick an dieser Stelle (zweimal schnell tippen = Doppelklick) |
| Lange drücken | Rechtsklick |
| Lange drücken und dann ziehen | Linke Maustaste gedrückt halten und ziehen (Fenster verschieben, Text markieren) |
| Mit einem Finger wischen | Scrollen (hoch/runter oder seitlich) |
| Zwei Finger | Bild vergrößern und verschieben, so wie bei Fotos |

Oben in der Leiste:

- **Beenden** beendet die Sitzung. Auch zweimal **Zurück** beendet sie.
- **Tastatur** öffnet die Handy-Tastatur. Getippter Text kommt am PC an, auch Umlaute. Die Tastatur lernt dabei nichts und macht keine Vorschläge, weil man so auch Passwörter tippt.
- **Tasten** zeigt eine Leiste mit **Strg**, **Alt**, **Shift**, **Win** (gelten für die nächste Taste, den nächsten Klick oder Buchstaben, z. B. **Strg** und dann **c** = Kopieren), **Esc**, **Tab**, **Start**, Pfeilen, **⌫**, **Entf**, **Enter**, **Pos1**, **Ende**, **Bild ↑/↓**, **Einfg**, **Druck** und **F1** bis **F12**.
- **Bildschirm 1/2** wechselt bei mehreren Monitoren den gezeigten Bildschirm.
- **Bild: Schnell / Normal / Scharf** stellt die Bildqualität ein. **Schnell** für langsames Netz oder unterwegs, **Scharf** zeigt den Bildschirm in voller Auflösung.

Eine Hardware-Tastatur am Handy geht auch, mit Strg-, Alt- und Windows-Taste.

Die Sitzung endet von selbst, sobald die App nicht mehr im Vordergrund ist (Home-Taste, Bildschirm aus, Anruf), der PC gesperrt wird, die Fernsteuerung oder der Fernzugriff am PC ausgeschaltet wird, das Handy am PC entfernt wird oder 30 Sekunden lang keine Verbindung besteht. Am PC kann man jederzeit auf **Beenden** klicken. Gedrückte Tasten und Maustasten werden am Ende immer losgelassen.

Was nicht geht (Absicht, aus Sicherheitsgründen): Fenster von Programmen, die **mit Adminrechten** laufen, lassen sich ansehen, aber nicht bedienen. **Abfragen der Benutzerkontensteuerung** („Möchten Sie zulassen, dass …“), **Strg+Alt+Entf** und der **Sperrbildschirm** gehen nur direkt am PC. Dafür bräuchte die Fernsteuerung SYSTEM-Rechte im Bildschirm des Benutzers, und genau das soll sie nicht haben. Ist am PC so eine Abfrage offen, sagt die App das.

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

Ob die App den PC starten kann, steht unter **Optionen → PC starten**: **Bereit** (mit der MAC-Adresse der LAN-Karte), **Noch nicht bereit** (die App hat den PC seit dem Update noch nicht erreicht) oder **Nicht möglich** (der PC hat keine LAN-Karte gemeldet).

Testen ohne FernSperre: PC herunterfahren und in der Oberfläche des Routers „Computer starten“ wählen, bei einer FRITZ!Box unter *Heimnetz → Netzwerk → PC bearbeiten*. Geht der PC an, klappt es auch mit der App.

**Von unterwegs** geht das so nicht: Ist der PC aus, läuft auch Tailscale nicht, und das Startsignal kommt nicht über das Internet. Dafür gibt es die App des Routers, bei einer FRITZ!Box die MyFRITZ!App (*Heimnetz → Gerät → Starten*). Sobald der PC läuft, übernimmt FernSperre über Tailscale.

Nach dem Starten muss sich jemand einmal am PC anmelden, genau wie nach einem Neustart.

### Die Verwaltung am PC

- **Fernzugriff** (Schalter oben rechts): aus heißt, kein Handy kann gerade etwas tun. Praktisch, um kurz alles zu stoppen.
- **Gekoppelte Handys**: koppeln, sehen, wann ein Handy zuletzt da war, und verlorene Handys **entfernen**. Ein entferntes Handy hat sofort keinen Zugriff mehr.
- **Entsperren per Handy**: Windows-Passwort und Entsperr-Passwort verwalten und das Entsperren erlauben oder verbieten.
- **Fernsteuerung (Bildschirm sehen und bedienen)**: erlauben oder verbieten. Ab Werk ist sie aus. Ausgeschaltet zeigt die App den Knopf **Fernsteuern** nicht, und eine laufende Sitzung endet sofort.
- **Rechte…** (oder Doppelklick auf ein Handy): pro Handy einzeln, was es darf – Sperren, Entsperren, Ausschalten und Timer, Programme, Fenster, Fernsteuerung. Dazu, wie lange der Zugang gilt (1 Stunde, 1 Tag, 1 Woche, unbegrenzt) und ob er nach einer Zeit ohne Befehl pausiert (aus, 15 Minuten, 1 Stunde, 1 Tag). Ein Gast wird nach Ablauf automatisch entfernt; ein anderes Handy bleibt gekoppelt, darf aber nichts mehr, bis du den Zugang verlängerst. In der Liste steht dann „abgelaufen“. Die Spalte **Zuletzt verbunden** zeigt „jetzt“ mit Adresse, wenn ein Handy gerade da ist.
- **Gast koppeln…**: wie Handy koppeln, nur vorher Rechte und Dauer wählen. Ab Werk darf ein Gast nur sperren. Gäste entsperren **nie** und brauchen zum Fernsteuern immer die Zustimmung von jemandem am PC.
- **Jede Sitzung hier am PC bestätigen**: vor jeder Fernsteuerung erscheint am PC die Frage „Erlauben / Ablehnen“. Ohne Antwort in 20 Sekunden heißt es nein, Enter und Esc ebenfalls.
- **Gerade steuert …** mit **Beenden**: eine laufende Fernsteuerung sofort beenden.
- **Notfall-Stopp** (unten): alles auf einmal aus. Wieder einschalten mit dem Schalter **Fernzugriff**.
- **Protokoll**: jeder Zugriff, jede Abweisung, jede Kopplung, jede Rechteänderung.

Das **Taskleisten-Symbol** hat zusätzlich **Notfall: Fernzugriff sofort stoppen**. Das geht ohne Adminrechte und ohne Rückfrage – wer am PC sitzt, kann jederzeit alles abschalten. Einschalten geht nur über die Verwaltung.

### Timer

- **Timer** (Knopf neben Neustart und Aus): Herunterfahren kündigt Windows 30 Sekunden vorher an, Energie sparen ebenso – abbrechen geht in der App. Der Timer lebt nur im Dienst: ein Neustart des PCs oder Dienstes vergisst ihn. Für „Programm zu“ zeigt die App die Programme deines Windows-Kontos zur Auswahl; beenden kann sie dort nichts.

### Verbindung und Sitzungen

- Oben in der App steht die **Antwortzeit** zum PC (z. B. „Verbunden · 23 ms“). Beim Fernsteuern steht oben Antwortzeit, Bilder pro Sekunde und Datenmenge.
- Eine Fernsteuerung **endet von selbst nach 10 Minuten ohne Eingabe**, und sofort, wenn dem Handy das Recht entzogen wird.
- Unter **Optionen** in der App: die Rechte dieses Handys, alle gekoppelten Geräte (wer gerade verbunden ist, wer steuert) und der **Notfall-Stopp**. Wird am PC ein Handy gekoppelt, das du nicht kennst, zeigt die App das beim nächsten Öffnen deutlich an.

---

## Von unterwegs mit Tailscale

FernSperre öffnet absichtlich nichts ins Internet. Für unterwegs nutzt es [Tailscale](https://tailscale.com), ein privates, verschlüsseltes Netz nur zwischen deinen eigenen Geräten (für Privatnutzer kostenlos).

1. Tailscale am PC installieren und anmelden.
2. Tailscale am Handy aus dem Play Store installieren und mit demselben Konto anmelden.
3. In der FernSperre-Verwaltung steht dann zusätzlich eine Adresse `100.x.x.x`.
4. In der App unter **Optionen → PC-Adresse über Tailscale** eintragen und speichern.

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
- **Schutz vor Raten:** Nach 3 falschen Entsperr-Passwörtern gibt es 5 Minuten Pause. Nach 6 werden Entsperren und Fernsteuern per Handy abgeschaltet, bis sie am PC wieder erlaubt werden. Beide teilen sich den Zähler, Raten über den anderen Weg geht also nicht.
- **Schutz des Windows-Kontos:** Windows sperrt ein Konto nach 10 falschen Passwörtern. FernSperre lässt beim Hinterlegen darum nur 3 Versuche in 10 Minuten zu.
- **Der Anmeldebaustein prüft selbst:** Er nimmt Aufträge nur vom echten FernSperre-Dienst (SYSTEM) an. Er greift nur ein, wenn seine Sitzung wirklich gesperrt ist und dem Konto gehört, für das das Passwort hinterlegt ist.
- **Abgelehntes Passwort schaltet ab:** Lehnt Windows das hinterlegte Passwort beim Entsperren ab (etwa weil es geändert wurde), schaltet FernSperre das Entsperren per Handy sofort ab. So kann kein weiterer Versuch das Windows-Konto in die Kontosperre treiben. Die zweite Schreibweise eines Microsoft-Kontos (mit und ohne `MicrosoftAccount\`) probiert FernSperre nur so lange, bis eine einmal funktioniert hat.
- **Nur der eigene Sperrbildschirm:** Jede Windows-Sitzung hat ihre eigene Leitung zum Anmeldebaustein. Der Dienst prüft, dass am anderen Ende das echte `LogonUI.exe` (SYSTEM) genau der gesperrten Sitzung sitzt, sonst sendet er nichts und warnt am PC.

### PC

- **Geheimnisse** liegen verschlüsselt (DPAPI als SYSTEM) in `C:\ProgramData\FernSperre`. Nur SYSTEM und Administratoren haben Zugriff auf den Ordner.
- **Verwaltung** und alles, was Rechte ändert (koppeln, Passwörter, entfernen), geht nur mit Adminrechten.
- **Prozesse prüfen einander:** Hintergrundprogramm, Verwaltung und Anmeldebaustein reden nur über Named Pipes und prüfen jeweils, dass am anderen Ende der echte Dienst sitzt.
- **Programme öffnen** heißt nur: Einträge aus dem Startmenü. Beliebige Befehle sind nicht möglich.
- **Fernsteuerung** ist ab Werk aus und braucht bei jedem Start Fingerabdruck oder PIN am Handy **und** das Entsperr-Passwort. Jede Sitzung bekommt eigene, frische Schlüssel (ECDH P-256), die zusätzlich an die Kopplung gebunden sind. Wer später die Schlüssel des Handys erbeutet, kann aufgezeichnete Sitzungen trotzdem nicht entschlüsseln. Jede Nachricht ist mit AES-256-CTR verschlüsselt und mit HMAC-SHA256 signiert, mit fortlaufender Nummer pro Richtung. Gefälschte, wiederholte oder vertauschte Nachrichten beenden die Sitzung sofort und zählen als Fehlversuch. Der Startschein für die Bildverbindung gilt einmal, 30 Sekunden, nur für dieses Handy und dieselbe Adresse. Es steuert immer nur ein Handy. Am PC zeigt ein Hinweis, welches Handy steuert, mit **Beenden**. Beginn und Ende stehen im Protokoll und erscheinen als Hinweis. Die Steuerung läuft mit den normalen Rechten des angemeldeten Benutzers, nie als SYSTEM. Der Dienst lässt nur Maus, Tasten, Text und Bildwünsche vom Handy durch und beendet die Sitzung, sobald der PC gesperrt, die Fernsteuerung oder der Fernzugriff ausgeschaltet oder das Handy entfernt wird.
- **Protokoll:** Alles wird mitgeschrieben und ist in der Verwaltung zu sehen. Warnungen erscheinen zusätzlich als Hinweis am PC.
- **PC starten** ist bewusst einfach: Das Startsignal ist ein normales Wake-on-LAN-Paket ohne Geheimnis. Jeder im selben Heimnetz könnte den PC damit einschalten, mehr aber nicht. Zugriff gibt es danach trotzdem nur mit Kopplung, und anmelden muss man sich am PC selbst. Die App sendet das Signal nur nach Fingerabdruck oder PIN und nur ins lokale Netz.

### Handy

- **Schlüssel im Hardware-Schlüsselspeicher** (wenn vorhanden im Sicherheitschip „StrongBox“). Sie lassen sich nicht auslesen und sind nur nach Fingerabdruck oder PIN bei entsperrtem Handy nutzbar.
- **Keine Screenshots** der App (auch nicht vom ferngesteuerten Bildschirm), **keine Sicherung** in die Cloud.
- **Fernsteuern endet**, sobald die App den Vordergrund verlässt. Niemand steuert unbemerkt im Hintergrund weiter.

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
    APP -. "Fernsteuern: eigene Verbindung<br/>AES-256-CTR + HMAC, Sitzungsschlüssel" .-> SVC
    SVC -- "Pipe FernSperre.Agent" --> AGT
    SVC -. "Pipe FernSperre.Remote.(zufällig)" .-> AGT
    SVC -- "Pipe FernSperre.CP" --> CP
    ADM -- "Pipe FernSperre.Admin" --> SVC
```

- **Systemdienst** (`pc/Service.cs`, `pc/Core.cs`): läuft als SYSTEM, hält die Geheimnisse, prüft jede Anfrage, sperrt den PC und fährt ihn herunter. Er startet das Hintergrundprogramm in der Sitzung des angemeldeten Benutzers.
- **Hintergrundprogramm** (`pc/Agent.cs`): Schloss im Infobereich. Es führt nur aus, was der Dienst verlangt: Programme starten, Fenster auflisten, nach vorne holen, minimieren, schließen, Hinweise zeigen.
- **Fernsteuerung** (`pc/Remote.cs`, `pc/RemoteSession.cs`, `pc/RemoteAgent.cs`): Die App fragt mit `remote-open` über die normale verschlüsselte Verbindung an (Entsperr-Passwort, neuer ECDH-Schlüssel). Der Dienst antwortet mit seinem Schlüssel und einem Einmal-Schein. Dann öffnet die App `GET /remote/<Gerät>/<Schein>` und muss mit der ersten Nachricht beweisen, dass sie die Sitzungsschlüssel hat. Der Dienst legt für jede Sitzung eine zufällig benannte Pipe an, die nur das echte Hintergrundprogramm des angemeldeten Benutzers öffnen darf, und reicht nur erlaubte Nachrichten durch. Das Hintergrundprogramm nimmt den Bildschirm auf, schickt nur geänderte 64×64-Kacheln als JPEG (höchstens etwa 16 Bilder pro Sekunde, höchstens 2 unterwegs) und führt Maus und Tasten mit `SendInput` aus.
- **Anmeldebaustein** (`cp/FernSperreCP.cpp`): ein Credential Provider (V2), den Windows im Sperrbildschirm lädt. Beim Entsperren bekommt er vom Dienst Benutzer, SID und Passwort, prüft Sitzung und Konto und übergibt die Anmeldung an Windows. Diagnose steht in der Ereignisanzeige (siehe unten).
- **Verwaltung und Einrichtung** (`pc/Admin.cs`, `pc/Setup.cs`): eine einzige EXE, die sich selbst installiert. Die DLL des Anmeldebausteins ist in der EXE eingebettet. Je nach Build kann die reguläre Handy-App ebenfalls enthalten sein.
- **Rechte** (`pc/Access.cs`): eine Stelle entscheidet, was ein Handy darf. Der Dienst prüft vor jedem Befehl und noch einmal danach. Befehle an das Hintergrundprogramm tragen Gerät, Rechtestand und eine Frist; das Hintergrundprogramm führt sie nur aus, wenn der Dienst sie dann noch erlaubt. Jede Rechteänderung, jede Pause und der Notfall-Stopp machen alte Befehle ungültig.
- **App** (`android/`): `MainActivity.java` stellt eine Brücke zur Oberfläche `assets/index.html` bereit. `RemoteActivity.java` ist der Bildschirm fürs Fernsteuern (Gesten, Tastatur), `RemoteChannel.java` die verschlüsselte Bildverbindung. `Proto.java` spricht das Protokoll, `KeyVault.java` verwaltet die Schlüssel im Android Keystore (pro PC-Profil), `Updater.java` installiert Updates vom PC und `Wake.java` baut und sendet das Startsignal. Welche Netzwerkkarte geweckt werden muss, meldet der Dienst bei jeder Statusabfrage (MAC, Adresse, Netzmaske der LAN-Karten).

---

## Updates aus der App

Ab Version 1.15 aktualisierst du PC-Programm und App direkt vom Handy aus, ohne eine neue EXE herunterzuladen. Einmal von Hand musst du 1.15 noch installieren, ältere Versionen können sich nicht selbst aktualisieren.

**PC-Programm**

1. Die App fragt beim Öffnen den PC, ob es ein neueres Release gibt. Der PC schaut dafür auf GitHub nach dem neuesten Release von [`notnixxus/FernSperre-Releases`](https://github.com/notnixxus/FernSperre-Releases) (höchstens alle 30 Minuten, unter **Optionen → Nach Updates suchen** sofort).
2. Gibt es eins, erscheint oben **„Neue Version … für den PC verfügbar“**. Ein Tipp auf **PC aktualisieren**, dann das Entsperr-Passwort eingeben.
3. Der PC-Dienst lädt `FernSperre.exe` und `SHA256SUMS.txt` aus dem Release und prüft beides. Die Größe muss stimmen, die SHA-256 muss passen, und die Datei muss genau die Version des Releases tragen. Ältere oder gleiche Versionen nimmt er nie.
4. Danach installiert sich die neue EXE selbst: Dienst stoppen, Dateien ersetzen, Dienst starten. Geht dabei etwas schief, kommt automatisch die vorherige EXE zurück und die App zeigt den Fehler. Die App ist rund eine Minute getrennt und verbindet sich dann von selbst.

Wer darf: nur gekoppelte Handys mit dem Recht **Entsperren** und nur mit dem Entsperr-Passwort. Gäste sehen nichts davon. Falsche Passwörter zählen zur gleichen Sperre wie beim Entsperren.

**App**

Jede `FernSperre.exe` bringt die passende App mit. Ist sie neuer als die App auf dem Handy, meldet die App „Neue App-Version … ist auf dem PC bereit“, ein Tipp auf **Jetzt aktualisieren** genügt. Nach einem PC-Update schaut die App sofort nach. Die normale App und die Alpha-App sind für Android zwei verschiedene Apps. Der PC bietet nur der Variante ein Update an, die er mitbringt.

- Die App lädt ihr Update nur vom gekoppelten PC. Version, Größe und Prüfsumme kommen verschlüsselt, der Download-Link gilt einmal und 10 Minuten.
- Vor der Installation prüft die App Prüfsumme, Paketname, Version und Signatur. Android installiert ohnehin nur Updates mit demselben Schlüssel.
- Beim ersten Mal fragt Android, ob FernSperre Apps installieren darf. Einschalten, zurück und nochmal tippen.

**Ein Release veröffentlichen, damit die Updates ankommen**

- Tag `vX.Y.Z`, genau passend zur Version in `pc/Program.cs` (`AssemblyFileVersion`), zum Beispiel `v1.15.0`.
- Dateien: `FernSperre.exe` und `SHA256SUMS.txt` (Zeile `<sha256>  FernSperre.exe`). Die APK steckt schon in der EXE.
- Nicht als „Pre-release“ und nicht als Entwurf markieren. Der PC nimmt nur das Release, das GitHub als „Latest“ führt.
- **Wohin:** in das öffentliche Repository `notnixxus/FernSperre-Releases`, nicht in dieses hier. Der PC fragt GitHub ohne Anmeldung, und ein privates Repository liefert ihm nichts. So bleibt der Quellcode privat, öffentlich sind nur EXE und Prüfsummen.

**Ehrlich zur Sicherheit:** Der PC vertraut dem, was im GitHub-Release liegt: HTTPS, nur das eine Release-Repository, nur die GitHub-Downloadserver, Prüfsumme und Version. Die Prüfsumme schützt vor kaputten Downloads, aber nicht vor jemandem, der dein GitHub-Konto übernimmt. Der könnte ein Release hochladen, das als SYSTEM läuft. Schütze das GitHub-Konto deshalb mit Zwei-Faktor-Anmeldung. Eine eigene Signatur der Releases, die nur dein Schlüssel erzeugen kann, wäre der nächste Schritt.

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
| **Falsches Entsperr-Passwort / Pause / abgeschaltet** | Pause abwarten. Vergessen? In der Verwaltung neu festlegen und „Entsperren per Handy“ und „Fernsteuerung“ wieder erlauben. |
| **Entsperren tut nichts** | PC einmal neu starten. Den „nur Windows Hello“-Schalter (siehe oben) ausschalten. In der Ereignisanzeige nachsehen (unten). |
| **PC starten tut nichts** | Hängt der PC am LAN-Kabel? Ist das Handy im selben WLAN? Klappt „Computer starten“ in der Router-Oberfläche? Wenn nicht: BIOS-Einstellung und Netzwerkkarte prüfen (siehe [PC starten](#pc-starten)). Bei manchen PCs hilft es, den Windows-Schnellstart auszuschalten (*Systemsteuerung → Energieoptionen → Auswählen, was beim Drücken von Netzschaltern geschehen soll → Schnellstart aktivieren*). |
| **Fenster lässt sich nicht schließen** | Das Fenster läuft mit Adminrechten. Windows lässt ein normales Programm nicht an solche Fenster heran. |
| **Kein Knopf „Fernsteuern“** | Der PC muss entsperrt sein. In der Verwaltung **Fernsteuerung** erlauben und ein Entsperr-Passwort festlegen. |
| **Fernsteuern: „Das Hintergrundprogramm am PC …“** | Das Schloss-Symbol im Infobereich fehlt. Einmal ab- und wieder anmelden oder den PC neu starten. |
| **Fernsteuern: Klicks kommen in einem Fenster nicht an** | Das Programm läuft mit Adminrechten. Windows lässt die Fernsteuerung (normale Rechte) nicht daran. Das Programm ohne Adminrechte starten. |
| **Fernsteuern: „Windows-Sicherheitsabfrage offen“** | Eine Abfrage der Benutzerkontensteuerung ist offen. Die lässt sich nur direkt am PC bestätigen. |
| **Fernsteuern ruckelt** | Oben **Bild: Schnell** wählen. Unterwegs über Tailscale ist das Netz oft langsamer als zu Hause. |
| **Fernsteuern bricht ab, wenn ich kurz die App wechsle** | Das ist Absicht: Die Sitzung endet, sobald die App nicht mehr im Vordergrund ist. |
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
| **Rechte und Selbst-Update** (`test/AccessTests.cs`, `test/UpdateTests.cs`) | Rechte pro Handy und Gast; beim Update: Versionsvergleich ohne Rückschritt, Prüfsummenliste, nur das feste Repository und GitHubs Downloadserver, falsche Größe oder Prüfsumme verwirft das Update, wer aktualisieren darf | `powershell -File test\alpha.ps1` |
| **Anmeldebaustein** (`test/cp_harness.cpp`) | Lädt die DLL wie Windows: beide Szenarien, V2-Schnittstellen, SID, Ablehnungen und das Protokoll FSU2 | mit clang bauen und starten |
| **Oberfläche** (`test/make-preview.ps1`) | Erzeugt `test/ui-vorschau.html`: die echte App-Oberfläche mit gespielter Gegenstelle, im Browser bedienbar | `powershell -File test\make-preview.ps1` |

Protokolltest gegen den eingebauten Testserver (nur Loopback, Port 47812, sperrt nie wirklich):

```powershell
$exe = "..\FernSperre\FernSperre.exe"
Start-Process $exe "/testserver $env:TEMP\fstest Geheim-42"
javac -encoding UTF-8 -d $env:TEMP\fsjava android\app\src\main\java\de\notnixxus\fernsperre\Proto.java android\app\src\main\java\de\notnixxus\fernsperre\Wake.java test\TestClient.java
java -cp $env:TEMP\fsjava TestClient (Get-Content $env:TEMP\fstest\code.txt)
```

Die Vorschau zeigt verschiedene Zustände über den Anker in der Adresse, z. B. `ui-vorschau.html#gesperrt`, `#countdown`, `#aus`, `#startet`, `#programme`, `#koppeln`, `#fernsteuern`. Der Fernsteuer-Bildschirm selbst ist nativ (Java) und lässt sich nur in der echten App sehen.

---

## Projektaufbau

```
FernSperre-Quellcode/
├─ build.ps1                  baut DLL, App und EXE
├─ pc/                        PC-Programm (C#, .NET Framework 4.7.1, WinForms)
│  ├─ Program.cs              Einstieg: Einrichtung, /dienst, /agent, /verwaltung, /update-installieren, /testserver
│  ├─ Service.cs              Windows-Dienst, Sperren/Entsperren, Herunterfahren, Admin-Pipe
│  ├─ Core.cs                 Netzwerk, Koppeln, Protokoll, Befehle, Aussperren
│  ├─ Access.cs               Rechte, Gäste, Fristen, Prüfung der Befehle ans Hintergrundprogramm
│  ├─ Agent.cs                Hintergrundprogramm: Programme, Fenster, Hinweise
│  ├─ Remote.cs               Fernsteuerung: verschlüsselter Kanal und Nachrichtenarten
│  ├─ RemoteSession.cs        Fernsteuerung im Dienst: Regeln, Weiterleitung, Ende
│  ├─ RemoteAgent.cs          Fernsteuerung beim Benutzer: Bildschirmbilder, Maus, Tasten, Hinweis
│  ├─ PowerTimer.cs           Timer: Herunterfahren / Energie sparen nach Zeit, Netzwerkruhe, Programmende
│  ├─ Procs.cs                Programmliste für den Timer (beim Benutzer)
│  ├─ Admin.cs                Verwaltung
│  ├─ Setup.cs                Installieren, Aktualisieren, Entfernen
│  ├─ SelfUpdate.cs           Selbst-Update aus dem GitHub-Release (prüfen, laden, installieren lassen)
│  ├─ Store.cs                verschlüsselter Speicher (DPAPI)
│  ├─ Native.cs               Windows-API (Sitzungen, Pipes, Token)
│  ├─ Common.cs               Hilfen (JSON, Protokoll-Nachrichten, Pfade)
│  └─ Ui.cs                   dunkles Aussehen: Knöpfe, Schalter, Dialoge
├─ cp/                        Anmeldebaustein (C++, Credential Provider V2)
├─ android/                   App (Java + WebView, ohne Fremdbibliotheken, minSdk 30)
│  └─ app/src/main/
│     ├─ assets/index.html    gesamte Oberfläche
│     └─ java/…/fernsperre/   MainActivity, RemoteActivity, RemoteChannel, Proto, KeyVault, Profiles, LockWidget, Updater, Wake …
├─ test/                      Protokolltest, DLL-Test, Vorschau
└─ docs/bilder/               Bilder für diese Anleitung
```

---

## Grenzen

- **Nur Windows 10/11 (x64) und Android 11 oder neuer.**
- **Nach einem Neustart oder dem Starten** muss sich einmal jemand am PC anmelden, bevor Entsperren per Handy wieder geht.
- **PC starten** braucht ein LAN-Kabel am PC und klappt nur aus demselben WLAN. Von unterwegs startet man den PC über die App des Routers.
- **Fenster von Programmen mit Adminrechten** lassen sich nicht schließen, nach vorne holen oder fernsteuern. Windows schützt sie vor normalen Programmen.
- **Fernsteuern** geht nur bei entsperrtem PC. Benutzerkontensteuerung, Strg+Alt+Entf und der Sperrbildschirm lassen sich nicht fernbedienen. Ton und Dateien werden nicht übertragen.
- **Kein virtueller Gamecontroller**: das bräuchte einen fremden Kerneltreiber (ViGEmBus), der nicht mehr gepflegt wird.
- **Energie sparen** per Timer kann auf Geräten mit „Modern Standby“ (viele neuere Laptops) unzuverlässig sein; dort lieber Herunterfahren.
- **Benachrichtigungen bei geschlossener App** gibt es nicht: dafür bräuchte es einen Server im Internet, und den gibt es bei FernSperre absichtlich nicht.
- **„Nur Windows Hello“** muss aus sein, damit Windows die Anmeldung mit Passwort annimmt.
- **Kein Play Store:** Die App wird direkt installiert (APK) und aktualisiert sich über den PC.
- **Selbst-Update nur ab 1.15** und nur aus dem öffentlichen Release-Repository `notnixxus/FernSperre-Releases` (siehe [Updates aus der App](#updates-aus-der-app)).
- **Der Rechner muss erreichbar sein:** im selben Netz oder über Tailscale. Einen Weg über das offene Internet gibt es absichtlich nicht.
