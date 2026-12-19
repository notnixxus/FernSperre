# FernSperre 1.10.1 Alpha

Diese Vorabversion ist für Tests gedacht. Die Windows-EXE aktualisiert die vorhandene PC-Installation einschließlich Dienst und Anmeldebaustein. Für einen isolierten Test empfiehlt sich ein Test-PC. Die Android-App „FernSperre Alpha“ läuft separat und muss neu gekoppelt werden. Die bisherige Android-App kann installiert bleiben.

## Erste Schritte

1. Prüfe die Downloads mit `Get-FileHash .\FernSperre.exe, .\FernSperre-Alpha.apk -Algorithm SHA256` gegen SHA256SUMS.txt.
2. Richte die EXE ein, installiere die Alpha-APK separat und kopple sie über den PC-Code. Für einen Gast gilt zunächst nur das Recht zum Sperren, maximal 30 Minuten und 10 Minuten ohne Aktion.
3. Wähle in der PC-Verwaltung das Handy und dann „Rechte…“. Aktiviere Dateifreigabe oder Werkzeuge nach Bedarf. Beide sind standardmäßig aus.
4. Öffne am Handy „Dateien“ und tippe auf „Ordner öffnen“. Wähle am entsperrten PC einen eigenen Austauschordner und tippe am Handy noch einmal auf „Ordner öffnen“. Die Sitzung läuft zehn Minuten. „Sofort beenden“ schließt sie am PC. Es kann jeweils eine Datei- oder Werkzeugsitzung aktiv sein.
5. Wähle am Handy Dateien, Fotos oder einen Ordner aus. Nach der Rückkehr zur App gegebenenfalls erneut entsperren und den PC-Ordner erneut öffnen. Prüfe die Auswahl und bestätige „Senden“. Für die Gegenrichtung zuerst den Zielordner am Handy wählen, dann am PC-Eintrag „Speichern“ oder „Ordner sichern“ antippen.

## Was du testen kannst

- Übertragung unterstützter Dokumente, Bilder, Audio-, Video- und ZIP-Dateien mit Unterordnern, Suche, Sitzungsfavoriten, Fortschritt, Pause und Abbruch. Kleine Bilder und Texte lassen sich direkt ansehen. Android kann über „Teilen“ Dateien übergeben.
- Neue Uploads umbenennen oder in der Sitzung zurückholen. Der Papierkorb besteht aus umbenannten Dateien mit der Endung .papierkorb im Austauschordner. Sie bleiben nach Sitzungsende dort und lassen sich am PC manuell wiederherstellen.
- Live-Fenster mit Zoom und Schwenken, Fensteraktionen, Mediensteuerung und PowerPoint-Folien im Vordergrund. Werkzeuge erfordern ebenfalls eine Bestätigung am PC.
- Auslastung, Netzwerk, Laufwerke, Sensoren und Windows-Update-Status, soweit Windows Werte liefert. Mikrofon stummschalten, Lautstärke ändern und Herunterfahren oder Neustart mit 30 Sekunden bis zwei Stunden Vorlauf planen.
- Mehrere PC-Profile mit Symbol, Farbe und eigenen Programmlisten-Favoriten. Homescreen-Widget, App-Verknüpfung, Übertragungsmeldungen und optionaler Sperrhinweis für gekoppelte Uhren über Android-Benachrichtigungen.

## Grenzen der Alpha

Pro Übertragung maximal 500 Dateien und 512 MiB. Pro PC-Freigabe maximal 512 MiB Upload. Leere Ordner, versteckte Dateien und nicht unterstützte Formate werden nicht mitkopiert. Vorhandene PC-Dateien werden nicht überschrieben. Bei Konflikten stoppt der Auftrag, abgeschlossene Dateien bleiben erhalten. Bitte die App beim Übertragen im Vordergrund lassen. Nutze einen eigenen Austauschordner ohne sensible Inhalte und ohne gleichzeitige Änderungen durch andere Programme. Dateien vor dem Öffnen prüfen.

Ausstehend sind freie Maus- und Tastatursteuerung, Zwischenablage, bidirektionale Synchronisation, Versionierung, automatisches Foto-Backup, direktes Audio- und Videostreaming, App-Mixer, dedizierte Spotify- und OBS-Anbindung, virtueller Controller, Prozessverwaltung, Automationen und Render-/Downloadmeldungen. Ein PC-QR-Generator, eine eigenständige Wear-OS-App und ein spezieller K-Laufwerksmodus fehlen. Das Widget und die Benachrichtigung öffnen eine bestätigungspflichtige Aktion am Handy.

Die Auslieferung umfasst die EXE ohne eingebettete Alpha-App und die separat signierte APK. Auf einem realen Android-Gerät mit installiertem Windows-Dienst sind Kopplung, Freigabedialoge, Dateiaustausch, Widget, Benachrichtigungen und Mediensteuerung noch zu testen. Die Alpha ist kein reguläres Update der bestehenden Android-App.

## Originalschlüssel später eintragen

1. Kopiere `android/signing.properties.example` lokal nach `android/signing.properties`. Die Datei ist in Git ausgeschlossen.
2. Trage unter `storeFile` den Pfad zum bisherigen Keystore ein, auf Windows mit Schrägstrichen. Setze `keyAlias` auf den ursprünglichen Alias. Lass den Keystore außerhalb des Projekts.
3. Setze die beiden Passwörter lokal über `FERNSPERRE_STORE_PASSWORD` und `FERNSPERRE_KEY_PASSWORD`. Alternativ kannst du die entsprechenden Felder in der lokalen Datei ausfüllen. Keine Schlüssel oder Passwörter auf GitHub hochladen.
4. Führe für den regulären Build aus dem Projektverzeichnis `.\build.ps1 -Apk` aus. Vergleiche mit `apksigner verify --print-certs` den SHA-256-Zertifikatfingerabdruck der neuen APK mit dem der bisherigen regulären APK. Prüfe auch die Paketkennung `de.notnixxus.fernsperre` und den höheren Versionscode. Die vorliegende Alpha-EXE trägt noch die Versionskennzeichnung der Alpha.
5. Die separat installierte Alpha mit der Endung `.alpha` bleibt ein eigenes Paket. Der reguläre Build aktualisiert die bisherige reguläre App bei passender Signatur. Die Kopplungen der Alpha bleiben getrennt.

## Entwicklung und Prüfung

- Für lokale Alpha-Builds im Ordner `android` dient `.\gradlew.bat :app:assembleAlpha`. Der Gradle-Standard verwendet dafür die lokale Debug-Signatur. Die veröffentlichte Alpha wurde mit Android SDK 37, JDK 21, AAPT2, D8, zipalign und apksigner direkt gebaut und mit einem separaten Alpha-Zertifikat signiert. Ein lokal anders signierter Build kann diese Alpha nicht aktualisieren.
- Mit gesetztem JAVA_HOME und Visual Studio 2022 Build Tools prüft `.\test\alpha.ps1` die Windows-Logik, Berechtigungen, Dateiregeln, Diagnosefunktionen und Android-Profilverwaltung. Die Medienbefehle laufen dabei im Testmodus. Der Java-Testclient prüft eine EXE ohne eingebettete App über `TestClient <code> --no-apk`.
- Vor dem regulären Release prüfen, dass der Zugriff beim Sperren des PCs, Widerruf, Ablauf und Wechsel des Profils endet. Auf zwei Geräten Dateiinhalte nach dem Kopieren vergleichen und den Abbruch während eines Transfers testen. Ein fehlender Sensorwert muss als unbekannt erkennbar bleiben.
