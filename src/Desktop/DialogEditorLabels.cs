namespace TVS.Desktop;

public sealed partial record Labels
{
    public string EditDialog => German ? "Dialog bearbeiten" : "Edit dialogue";
    public string EditorTitle => German ? "Dialogeditor" : "Dialogue editor";
    public string EditorScript => German ? "Spieltext" : "Game text";
    public string EditorNotes => German ? "Regieanweisung" : "Direction notes";
    public string EditorEmotion => German ? "Emotion" : "Emotion";
    public string EditorEmphasis => German ? "Betonung (Wortlaut)" : "Emphasis (exact text)";
    public string EditorTempo => German ? "Tempo (%)" : "Pace (%)";
    public string EditorPauseAfter => German ? "Pause nach Zeichen" : "Pause after character";
    public string EditorPauseMs => German ? "Pause (ms)" : "Pause (ms)";
    public string EditorSetPause => German ? "Textcursor übernehmen" : "Use text caret";
    public string EditorLexicon => German ? "Aussprachelexikon" : "Pronunciation lexicon";
    public string EditorLexiconHint => German ? "Ein Eintrag pro Zeile: Begriff = Aussprache. Änderungen gelten für diese Projektsprache." : "One entry per line: term = pronunciation. Changes apply to this project language.";
    public string LexiconVersion => German ? "Lexikonversion" : "Lexicon version";
    public string EditorModel => German ? "Modell-ID (optional)" : "Model ID (optional)";
    public string EditorModelHint => German ? "Modellfähigkeiten lokal prüfen. Unbekannte Vorgaben erscheinen als Regieziel."
        : "Check model capabilities locally. Unconfirmed controls appear as direction goals.";
    public string EditorGoal => German ? "Regieziel" : "Direction goal";
    public string EditorPreview => German ? "Lokale Vorschau" : "Local preview";
    public string EditorPreviewHint => German ? "Offline-Stimme. Vorschau nutzt Tempo, Pause und Aussprachelexikon." : "Offline voice. Preview uses pace, pause and the pronunciation lexicon.";
    public string EditorStop => German ? "Vorschau stoppen" : "Stop preview";
    public string EditorSave => German ? "Revision speichern" : "Save revision";
    public string EditorDiscard => German ? "Entwurf verwerfen" : "Discard draft";
    public string EditorClose => German ? "Editor schließen" : "Close editor";
    public string EditorHistory => German ? "Frühere Revision" : "Earlier revision";
    public string EditorRestore => German ? "Als neue Revision wiederherstellen" : "Restore as a new revision";
    public string MissingTranslation => German ? "Übersetzung fehlt" : "Translation missing";
    public string EditorApproval => German ? "Neue Freigabe erforderlich" : "New approval required";
    public string EditorSaved => German ? "Fassung gespeichert." : "Version saved.";
    public string EditorRestored => German ? "Frühere Fassung wiederhergestellt." : "Earlier version restored.";
    public string EditorInvalid => German ? "Text, Betonung, Tempo, Pausenposition oder Lexikoneinträge prüfen." : "Check text, emphasis, pace, pause position or lexicon entries.";
    public string EditorStorage => German ? "Fassung konnte nicht gespeichert werden. Editor schließen und erneut öffnen." : "Could not save version. Close and reopen the editor.";
    public string EditorVoiceMissing => German ? "Für diese Aufnahmesprache ist keine passende Offline-Stimme verfügbar." : "No matching offline voice is available for this script language.";
    public string EditorSpeechError => German ? "Die lokale Vorschau konnte nicht abgespielt werden." : "Could not play the local preview.";
    public string EditorSpeaking => German ? "Offline-Hörprobe läuft." : "Playing offline preview.";
    public string EditorFinishDraft => German ? "Entwurf zuerst speichern oder verwerfen." : "Save or discard this draft first.";
}
