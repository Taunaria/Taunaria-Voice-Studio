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

## ElevenLabs-Adapter

Der Desktop aktiviert keine Onlineverbindung. `TVS.ElevenLabs` stellt
`IVoiceProvider` für die spätere Einbindung bereit. Der Standardkonstruktor
mit Projekt-ID bleibt offline. Nur ein ausdrücklich online erzeugter Client
darf Modelle, Stimmen und Zeichenkontingent abrufen. Unbekannte Werte bleiben
offen. Kontingent ist keine Kostenschätzung.

Der Adapter liest vorhandene, vom Nutzer auf nötige Rechte und Verbrauch
begrenzte Schlüssel. Er legt keine Einträge an. Die Referenz ergibt sich aus
der Projekt-UUID in Kleinbuchstaben mit Bindestrichen.

- macOS-Schlüsselbund, generisches Passwort mit Dienst
  `Taunaria.VoiceStudio.ElevenLabs` und Account `<Projekt-UUID>` (UTF-8).
- Windows-Anmeldeinformationsverwaltung, generische Anmeldeinformation mit
  Ziel `Taunaria.VoiceStudio.ElevenLabs/<Projekt-UUID>` (Passwort als UTF-16LE).

Für Stimmentwurf, Übernahme einer Vorschau und Sprachsynthese muss die
aufrufende Anwendung nach Rechte- und Budgetprüfung je Nutzerentscheidung
genau einmal `Approval<T>.Confirm` aufrufen. Dieselbe Freigabe bei mehrfacher
Auslösung weiterreichen. Bei Projektwechsel den Client verwerfen. Ein erneuter
Versuch braucht eine neue Entscheidung. Bei `UncertainOrderId` die Abrechnung
vorher klären. Der Adapter führt kein dauerhaftes Kostenbuch.
Vorschauen verwenden PCM mit 24 kHz, Sprachsynthese liefert geprüftes WAV
mit 24 kHz. Kein automatischer Wechsel zu einem anderen Format oder Modell.

Die Adaptertests verwenden lokale HTTP-Antworten und erfundene Schlüssel.
Der Betriebssystemtest sucht ausschließlich einen fehlenden Eintrag mit
zufälliger Projekt-ID. Für die Tests keine Zugangsdaten einrichten.

```sh
dotnet test TVS.slnx --no-build --filter FullyQualifiedName~ElevenLabsTests
```

## Budget und Kosten

Unter **Budget & Kosten** plant die ausgewählte Figur mit der zuletzt gewählten
Sprachfassung. Die Simulation verwendet je Dialogvariante die neueste Revision.
Sie zählt Unicode-Codepunkte einschließlich Leerzeichen und Satzzeichen im
Dialogtext. „Alle Sprachfassungen“ schließt auch Arbeitsübersetzungen ein.
Jeder Take und jede Wiederholung zählt erneut. Vorschauzeichen kommen einmal
zum Stapel hinzu. Im Test gilt für die Vorschau derselbe eingegebene Preis.

1. Zum Nachvollziehen die vier deutschen Zeilen aus `samples/baumeister.json`
   importieren. Ein Testmodell und 0,08 USD je 1.000 Zeichen eingeben.
   Mit einem Take je Zeile und 0 Vorschauzeichen ergeben sich 0,00872 USD.
2. **Plan speichern** ist ohne Freigabe möglich. Für eine Simulation ein
   Projektlimit eintragen, den Plan speichern und den gemeinsamen Testbestand
   in Zeichen setzen. Das Setzen ersetzt den simulierten Rest für alle lokalen
   Projekte. Es löst keine Aufladung aus. Testtarife gelten 24 Stunden.
3. **Kosten simulieren** bucht nur im Testbestand. Jeder bewusste weitere
   Durchlauf zählt als neuer Versuch. Die Produktionsschaltfläche bleibt aus.
   Über **Anbieterhistorie anzeigen** liest man getrennt gespeicherte Werte.
   Die App ruft dabei keine Anbieter ab.

Das lokale Profil enthält `simulation.sqlite` und `costs.sqlite`. Beide bei
geschlossener App mit den Projektordnern sichern. Eine gemeinsame SQLite-
Transaktion prüft den aktiven Tarifstand, das Projektlimit und den Bestand und
reserviert vor dem Versand. Beträge werden als Dezimalwerte in USD gespeichert.
Unbekannte oder mindestens fünf Minuten alte Kontingente sperren die Buchung.
Der Schutz gilt innerhalb eines lokalen Profils. Da der Adapter keine eindeutige
Kontokennung liefert, sperrt eine offene Anbieterreservierung vorsorglich alle
Projekte im Profil. Andere Geräte und externe Verbraucher sind nicht erfasst.

Für spätere Anbieteraufträge mit geprüften Rechten und ausdrücklicher Freigabe
braucht der Client einen `BillingContext` mit Kostenbuch, Figur und gültiger
Planversion. `SaveBudget` versioniert die Tarifregeln je Modell und Vorgang
(USD je tausend Zeichen, Festpreis und Mindestbetrag je Versuch). Die Übernahme
einer Vorschau hat den eigenen Tarif `voice-library` / `SaveVoice`. Die
Anwendung muss das gewählte Modell und den Stand vor der Freigabe prüfen.
Ein frischer Kontingentabruf erfolgt vor jedem kostenpflichtigen Versand.
Eine erhaltene WAV oder eine Differenz im Gesamtverbrauch belegt keinen Preis.
Die Reservierung bleibt bis zum eindeutigen Abgleich über `Reconcile` mit
Projekt, Auftragsnummer, tatsächlichen Zeichen und USD bestehen. Auch bei
Zeitüberschreitung und Neustart erfolgt kein automatischer Neuversand.
Die Anbieterhistorie ist im Desktop nur lesbar. Ein Live-Abgleich steht aus.

## Erster Durchlauf

1. **Neues Projekt** wählen und einen Namen eingeben. Die Figurenansicht öffnet sich.
2. **Neue Figur** anlegen. Eine weitere Figur anlegen und die erste wieder auswählen.
   Unter **Sprachfassung** EN wählen. Das Studio merkt sich beide Werte im Projekt.
3. Über **Projekte** ein zweites Projekt mit einer gleichnamigen Figur anlegen.
   Die Sprachfassung auf DE belassen. Über **Oberfläche** die Bedienung auf EN wechseln.
4. App schließen und neu starten. **Projects** zeigt beide Einträge. **Resume** öffnet
   je Projekt die zuvor ausgewählte Figur und Sprachfassung. Die Oberfläche bleibt englisch.

## Figuren und Dialogimport

Im leeren Katalog ein Projekt und eine Figur anlegen. In der Figurenbibliothek
kannst du ein lokales PNG oder JPEG als Portrait übernehmen und ein Stimmprofil
anlegen oder ein vorhandenes Profil zuweisen. Profile gelten nur im jeweiligen
Projekt. Das Profil eines importierten Takes bleibt an dessen Revision gebunden.
Die Sprachauswahl für die Dialogliste und die Sprache der Oberfläche sind unabhängig.

Unter **Dialoge → CSV oder JSON wählen** zeigt die Vorschau das Zielprojekt, die
gewählte Figur, die Fassungen und die Zuordnung lokaler WAV-Dateien. Erst
**Importieren** speichert. **Abbrechen** verwirft die Vorschau oder bricht einen
laufenden Import bis zum Datenbank-Commit ab. Fehler in einer Zeile sperren den
gesamten Import.

Die frei importierbare Beispieldatei [baumeister.json](samples/baumeister.json)
enthält vier Schlüssel aus CTF-Dokument #327, je einmal auf Deutsch und Englisch.
Lege z. B. das Projekt **Grimbel Tower Defence** und die Figur **Baumeister** an
und wähle anschließend die Datei. Die englischen Fassungen sind
Arbeitsübersetzungen. Die App startet ohne Demodaten.

CSV verwendet UTF-8, Kommas und die Kopfzeile
`Key,Language,Text,Status,Variant,Direction,Wav`. Felder mit Kommas, Anführungszeichen
oder Zeilenumbrüchen werden nach CSV-Regeln gequotet. JSON verwendet ein Array
mit Objekten und denselben Feldnamen. `Variant`, `Direction` und `Wav` sind
optional. Ohne Variante gilt `default`. Für `Language` nutze Kürzel wie `de`,
`en` oder `en-gb`. Zulässige Statuswerte sind `original`, `working_translation`,
`draft` und `reviewed`. Ein Spielschlüssel gehört innerhalb eines Projekts
zu genau einer Figur. Andere Projekte dürfen dieselben Schlüssel und Figurennamen
verwenden. Pro Datei sind bis zu 500 Zeilen und 2 MiB Text möglich.

`Wav` ist ein relativer Pfad unter dem Ordner der Vorlage, zum Beispiel
`clips/hammer.wav`. Der Import prüft PCM-Format und Metadaten, kopiert die
Originalbytes unverändert in den privaten Projektordner und verwaltet sie per
SHA-256. Identische Daten erzeugen beim erneuten Import keine weiteren Einträge.
Eine Änderung an Wortlaut, Status oder Regie legt eine neue Textrevision an.
Vorherige Revisionen und deren Takes bleiben in der Dialogliste sichtbar.

**Originale prüfen** liest die gespeicherten WAVs erneut und vergleicht Hash und
Metadaten. Fehlende oder beschädigte Originale erscheinen beim zugehörigen Take.
Nach einem Prozessabbruch oder unklarem Datenbank-Commit können Dateien ohne
Katalogeintrag im Ordner `originals/` liegen. Die Dialogansicht meldet sie. Prüfe
sie vor einem Entfernen. Anbieterzugriffe sowie Prüfung und Export folgen separat.

## Blinder Hörvergleich

Importiere zwei unterschiedliche WAVs in zwei Durchgängen mit demselben
Schlüssel, derselben Figur, Variante, Sprache und unveränderten Textdaten
(einschließlich Status und Regie). **Dialoge** öffnet vorhandene Paare direkt.
Nach dem Import **Blindvergleich** wählen. **Import & Originale** verlässt
den Blindvergleich und zeigt die ungeschützten Katalogdaten. Für einen
unvorbereiteten Hörtest sollte eine andere Person den Import übernehmen.

Innerhalb jeder Revision bilden die Originale 1 und 2, 3 und 4 usw. jeweils
ein Paar. Ein einzelner Take wartet auf den nächsten Import. Jede Paarung
erhält einmalig zufällig die Plätze 1 und 2. Die Suche findet Paarnummern
und bereits aufgedeckte Zeilen. Der **Hörmodus** blendet die Liste aus.
Mit Tab und Umschalt+Tab zwischen Feldern wechseln, mit Eingabe aktivieren.

- Beide Aufnahmen einzeln abspielen. Der gemeinsame Pegelabgleich läuft
  automatisch, bei nicht messbaren Clips zeigt das Studio den Originalpegel an.
  Der Import unterscheidet keine Warnkategorie. Daher gilt der Ersthörschutz
  für alle Paare. Die verstandene Handlung frei eingeben und **Verstanden**
  wählen oder **Unverständlich** drücken. Diese Antwort ist endgültig.
  Ein Stopp oder Neustart nach Beginn erlaubt kein zweites Ersthören.
  Scheitert bereits das Öffnen des Geräts, kann der Start wiederholt werden.
- Nach beiden Antworten erscheinen Wortlaut und Regie. Erneutes Abspielen
  ist jetzt möglich. Je Take alle fünf Kriterien mit 1 bis 5 bewerten.
  **Unverständlich** sperrt den Take als Favoriten. Sind beide gesperrt,
  ist nur ein Abschluss ohne Favorit möglich.
- **Abschließen & auflösen** fixiert das Urteil und zeigt Originalnummer,
  Herkunft und das beim Import zugewiesene Profil. Die Auswahl ist keine
  Exportfreigabe. Antworten und Bewertungen bleiben im lokalen Projekt.
  Zur Wiederaufnahme dasselbe Projekt, dieselbe Figur und Sprachfassung
  unter **Dialoge** öffnen. Das zuletzt gewählte Paar wird wiederhergestellt.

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
