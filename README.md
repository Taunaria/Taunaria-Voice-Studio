# Taunaria Voice Studio

Lokaler Projektkatalog für macOS ARM64 und Windows x64. Benötigt das .NET-10-SDK.
Nach dem Paketdownload arbeitet das Studio offline. Es verwendet keine Zugangsdaten.

```sh
dotnet restore TVS.slnx --source https://api.nuget.org/v3/index.json
dotnet build TVS.slnx --no-restore
dotnet test TVS.slnx --no-build
dotnet run --project src/Desktop
```

Die Desktop-Projektdatei enthält beide Laufzeitziele. Für den jeweiligen Build
`dotnet build src/Desktop -c Release -r osx-arm64 --no-restore` oder
`dotnet build src/Desktop -c Release -r win-x64 --no-restore` verwenden.
Ein Cross-Build ersetzt den Start auf dem jeweiligen Zielsystem nicht.

## Erster Durchlauf

1. **Neues Projekt** wählen und einen Namen eingeben. Die Figurenansicht öffnet sich.
2. **Neue Figur** anlegen. Eine weitere Figur anlegen und die erste wieder auswählen.
   Unter **Sprachfassung** EN wählen. Das Studio merkt sich beide Werte im Projekt.
3. Über **Projekte** ein zweites Projekt mit einer gleichnamigen Figur anlegen.
   Die Sprachfassung auf DE belassen. Über **Oberfläche** die Bedienung auf EN wechseln.
4. App schließen und neu starten. **Projects** zeigt beide Einträge. **Resume** öffnet
   je Projekt die zuvor ausgewählte Figur und Sprachfassung. Die Oberfläche bleibt englisch.

Der Katalog beginnt leer. Das grafische Motiv auf den Karten ist dekorativ.
Dialoge sowie Prüfung und Export sind Navigationsziele für spätere Ausbaustufen.
Import und Anbieterverbindungen sind hier noch nicht aktiv.

## Lokale Hörprobe

Im **Stimmstudio** über **WAV wählen** eine oder zwei lokale Aufnahmen öffnen.
Die Vorschau akzeptiert RIFF/WAVE mit ganzzahligem PCM (Format 1, Mono oder Stereo,
8/16/24/32 Bit, 8–192 kHz, höchstens 64 MiB und 16.777.216 Einzelwerte).
Die Wellenform zeigt die Spitzen in 256 Zeitabschnitten, skaliert auf das jeweilige
Maximum. Die Angaben neben dem Take beschreiben immer die Originalaufnahme.
Beim Verlassen des Stimmstudios endet die Wiedergabe und die Auswahl wird verworfen.
Nur die Analyse bleibt im Projekt unter `cache/audio-v<Version>-<SHA256>.json`.
Der Cache kann bei geschlossener App entfernt werden.

**Abspielen** wechselt direkt zum gewählten Take. **Wiederholen** vor dem Start
einschalten, **Stopp** beendet auch die Schleife. Änderungen an Wiederholung und
Pegelabgleich stoppen die laufende Ausgabe. Bei Gerätefehlern das Standardgerät
prüfen und erneut abspielen. Die Ausgabe verwendet SDL 2 über Silk.NET.SDL.

Der Pegelabgleich wird für zwei messbare Takes automatisch angeboten und lässt
sich für beide zusammen abschalten. Die integrierte Lautheit in LUFS wird mit
K-Gewichtung, 400-ms-Fenstern im Abstand von 100 ms und den Schwellen −70 LUFS
und −10 LU relativ berechnet. Stille, durchgehend unter der Schwelle liegende
Signale und Ausschnitte unter 400 ms erhalten keinen Lautheitswert.
Ohne messbares Paar gilt der Originalpegel. Sonst ist das Wiedergabeziel
−23 LUFS. Überschreitet eine berechnete Abtastspitze −1 dBFS, sinkt der Zielpegel
für beide um denselben Betrag. Die Grenze bezieht sich auf digitale Abtastwerte
vor der Geräteausgabe. Zwischenwerte nach einer Abtastratenwandlung werden nicht
gemessen. Die Originaldateien werden nur gelesen.

## Daten und Sicherungen

Das Studio nutzt `Taunaria/VoiceStudio` unter dem lokalen Datenverzeichnis des
angemeldeten Kontos (`Environment.SpecialFolder.LocalApplicationData`).
Unter Windows liegt es normalerweise in `%LOCALAPPDATA%`. Unter macOS wird
der Profilordner durch .NET ermittelt. Auf macOS erhalten neue Studioordner
den Modus 0700, auf Windows gelten die geerbten Rechte des Benutzerprofils.
Die Dateien sind nicht zusätzlich verschlüsselt.

- `ui-language` enthält nur die Sprache der Oberfläche.
- Jedes Projekt hat ein eigenes UUID-Verzeichnis mit `studio.sqlite`,
  `originals/` und `cache/`. Anzeigenamen fließen nicht in Pfade ein.
- Die Anwendung öffnet ausschließlich vorhandene Datenbanken zum Fortsetzen.
  Unlesbare Projekte und neuere Schemata werden separat als nicht verfügbar
  angezeigt. Die übrigen Projekte bleiben zugänglich.
- `PRAGMA user_version` kennzeichnet die Schemaversion. Vor einem Upgrade
  erstellt die SQLite-Backup-API eine Kopie `studio.sqlite.v<Version>.<UUID>.bak`
  im Projektordner. Die ausstehenden Schritte laufen in einer Transaktion.
  Ein Fehler rollt sie gemeinsam zurück. Bei fehlgeschlagenem Upgrade die
  App schließen, den gesamten Projektordner separat sichern und die Ursache
  klären. Für eine Wiederherstellung eine geprüfte Sicherung mit passender
  App-Version in einer separaten Kopie als `studio.sqlite` verwenden. Keine
  Journal- oder WAL-Dateien eines anderen Stands übernehmen. Die automatische
  Sicherung umfasst nur die Datenbank. Originalmedien separat mitsichern.

## Struktur und Tests

`Core` enthält die Modelle. `Application` koordiniert das Projekt und definiert
Speicher-, Audio- und Anbieter-Schnittstellen. `Storage` implementiert den
SQLite-Zugriff. `Desktop` verbindet Avalonia mit dem ViewModel und den
DE/EN-Texten aus `Labels.cs`.

Alle Tests arbeiten in neuen temporären Profilen. Der Fenstertest bedient
die echten Avalonia-Controls mit simulierten Maus- und Tastatureingaben.
Für Aufnahmen der gerenderten Skia-Fenster die Umgebungsvariable
`TVS_SCREENSHOTS` auf ein Ausgabeverzeichnis außerhalb des Repositories setzen.
Die Bilder enthalten nur Testdaten. Die native Fensterintegration ist gesondert
auf beiden Plattformen zu prüfen.

Für den automatisierten Test am echten Standardausgang
`TVS_AUDIO_CHECK=1 dotnet test TVS.slnx --no-build --filter FullyQualifiedName~NativeOutput`
ausführen (PowerShell zuvor `$env:TVS_AUDIO_CHECK="1"`). Der Test spielt einen
leisen synthetischen Halbsekundenton ab. Er prüft Treiber und Pufferverarbeitung.
Eine Hörprüfung bleibt separat erforderlich.
