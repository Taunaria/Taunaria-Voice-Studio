using TVS.Core;

namespace TVS.Desktop;

public sealed partial record Labels
{
    public string Library => German ? "Figurenbibliothek" : "Character library";
    public string FindCharacter => German ? "Figur suchen" : "Search characters";
    public string Portrait => "Portrait";
    public string ChoosePortrait => German ? "Portrait wählen" : "Choose portrait";
    public string RemovePortrait => German ? "Entfernen" : "Remove";
    public string NoPortrait => German ? "Kein Portrait" : "No portrait";
    public string BadPortrait => German ? "Portrait nicht lesbar. Wähle PNG oder JPEG bis 2 MiB und 4096 × 4096 Pixel."
        : "Portrait could not be read. Choose PNG or JPEG up to 2 MiB and 4096 × 4096 pixels.";
    public string VoiceProfile => German ? "Stimmprofil" : "Voice profile";
    public string NoProfile => German ? "Kein Stimmprofil" : "No voice profile";
    public string Assign => German ? "Zuweisen" : "Assign";
    public string ProfileName => German ? "Name für neues Profil" : "Name for a new profile";
    public string CreateProfile => German ? "Anlegen und zuweisen" : "Create and assign";
    public string ToVoices => German ? "Im Stimmstudio öffnen" : "Open in voice studio";
    public string ToDialogs => German ? "Zu den Dialogen" : "Go to dialogs";
    public string Versions => German ? "Sprachfassungen" : "Script languages";
    public string NoVersions => German ? "Noch keine Dialogtexte für diese Figur." : "This character has no dialog text yet.";
    public string NoScript => German ? "Keine Dialoge in dieser Sprachfassung." : "No dialogs in this script language.";
    public string SelectCharacter => German ? "Wähle zuerst eine Figur." : "Choose a character first.";
    public string Manifest => German ? "CSV oder JSON wählen" : "Choose CSV or JSON";
    public string ImportPreview => German ? "Importvorschau" : "Import preview";
    public string CommitImport => German ? "Importieren" : "Import";
    public string ImportRows(int count) => German ? $"{count} Fassungen" : $"{count} scripts";
    public string VerifiedOriginals(int verified, int total) => German
        ? $"{verified} von {total} Aufnahmen mit gültigem Original."
        : $"{verified} of {total} recordings have a verified original.";
    public string Verify => German ? "Originale prüfen" : "Verify originals";
    public string Checking => German ? "Vorgang läuft …" : "Working …";
    public string ImportSaved => German ? "Import abgeschlossen." : "Import complete.";
    public string ImportCancelled => German ? "Vorgang abgebrochen." : "Operation cancelled.";
    public string NoRecording => German ? "Keine Aufnahme" : "No recording";
    public string Untracked(int count) => German
        ? $"{count} Datei(en) im Originalordner ohne Katalogeintrag. Vor dem Entfernen prüfen."
        : $"{count} file(s) in the originals folder have no catalog record. Review before removal.";
    public string Channels(int count) => count == 1 ? "Mono" : "Stereo";

    public string ScriptStatus(string value) => (value, German) switch
    {
        ("original", _) => "Original",
        ("working_translation", true) => "Arbeitsübersetzung",
        ("working_translation", false) => "Working translation",
        ("draft", true) => "Entwurf",
        ("draft", false) => "Draft",
        ("reviewed", true) => "Geprüft",
        ("reviewed", false) => "Reviewed",
        _ => value
    };

    public string ImportChange(ImportText change) => (change, German) switch
    {
        (ImportText.New, true) => "Neue Fassung",
        (ImportText.New, false) => "New script",
        (ImportText.Revision, true) => "Neue Revision",
        (ImportText.Revision, false) => "New revision",
        (_, true) => "Unverändert",
        _ => "Unchanged"
    };

    public string AudioChange(ImportAudio change) => (change, German) switch
    {
        (ImportAudio.New, true) => "Neue WAV",
        (ImportAudio.New, false) => "New WAV",
        (ImportAudio.Unchanged, true) => "WAV vorhanden",
        (ImportAudio.Unchanged, false) => "Existing WAV",
        _ => "WAV"
    };

    public string Media(MediaState state) => (state, German) switch
    {
        (MediaState.Verified, true) => "Hash geprüft",
        (MediaState.Verified, false) => "Hash verified",
        (MediaState.Missing, true) => "Original fehlt",
        (MediaState.Missing, false) => "Original missing",
        (MediaState.Damaged, true) => "Original beschädigt",
        (MediaState.Damaged, false) => "Original damaged",
        (_, true) => "Original vorhanden",
        _ => "Original present"
    };

    public string Problem(ImportProblem problem) => (problem, German) switch
    {
        (ImportProblem.InvalidManifest, true) => "Vorlage ungültig oder nicht lesbar. Prüfe Dateiformat und Spalten.",
        (ImportProblem.InvalidManifest, false) => "Manifest is invalid or unreadable. Check its format and columns.",
        (ImportProblem.InvalidRow, true) => "Kennung, Sprache, Text, Variante oder Textstatus ungültig.",
        (ImportProblem.InvalidRow, false) => "Invalid key, language, text, variant or script status.",
        (ImportProblem.DuplicateRow, true) => "Kennung, Variante und Sprache kommen mehrfach vor.",
        (ImportProblem.DuplicateRow, false) => "This key, variant and language occur more than once.",
        (ImportProblem.WrongCharacter, true) => "Kennung gehört im Projekt zu einer anderen Figur.",
        (ImportProblem.WrongCharacter, false) => "This key belongs to another character in this project.",
        (ImportProblem.MissingWave, true) => "WAV-Datei fehlt.",
        (ImportProblem.MissingWave, false) => "WAV file is missing.",
        (ImportProblem.InvalidWave, true) => "WAV ungültig oder nicht lesbar. Prüfe Format und relativen Dateipfad.",
        (ImportProblem.InvalidWave, false) => "WAV is invalid or unreadable. Check its format and relative path.",
        (ImportProblem.DamagedOriginal, true) => "Gespeichertes Original fehlt, ist beschädigt oder nicht lesbar.",
        (ImportProblem.DamagedOriginal, false) => "Stored original is missing, damaged or unreadable.",
        (ImportProblem.StalePreview, true) => "Datei oder Zuordnung hat sich geändert. Öffne die Vorschau erneut.",
        (ImportProblem.StalePreview, false) => "File or mapping has changed. Open the preview again.",
        _ => Error
    };
}
