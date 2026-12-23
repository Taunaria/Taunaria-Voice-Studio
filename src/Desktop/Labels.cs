namespace TVS.Desktop;

public sealed record Labels(bool German)
{
    public string Projects => German ? "Projekte" : "Projects";
    public string Characters => German ? "Figuren" : "Characters";
    public string Dialogs => German ? "Dialoge" : "Dialogs";
    public string Voices => German ? "Stimmstudio" : "Voice studio";
    public string Review => German ? "Prüfung & Export" : "Review & export";
    public string Settings => German ? "Einstellungen" : "Settings";
    public string Local => German ? "Lokal gespeichert" : "Stored locally";
    public string UiLanguage => German ? "Oberfläche" : "Interface";
    public string Language => German ? "Sprachfassung" : "Script language";
    public string NewProject => German ? "Neues Projekt" : "New project";
    public string NewCharacter => German ? "Neue Figur" : "New character";
    public string Resume => German ? "Fortsetzen" : "Resume";
    public string Name => German ? "Projektname" : "Project name";
    public string CharacterName => German ? "Name der Figur" : "Character name";
    public string Create => German ? "Anlegen" : "Create";
    public string Cancel => German ? "Abbrechen" : "Cancel";
    public string Selected => German ? "Ausgewählt" : "Selected";
    public string Select => German ? "Auswählen" : "Select";
    public string Empty => German ? "Lege dein erstes Projekt an." : "Create your first project.";
    public string EmptyCast => German ? "Noch keine Figuren." : "No characters yet.";
    public string Later => German ? "Dieser Bereich ist noch nicht verfügbar." : "This section is not available yet.";
    public string Hint => German ? "Die Oberfläche lässt sich oben wechseln. Die Sprachfassung bleibt erhalten."
        : "Change the interface language above. The script language stays the same.";
    public string Error => German ? "Vorgang fehlgeschlagen. Prüfe Speicherplatz, Zugriffsrechte und Projektversion."
        : "Operation failed. Check free space, access and project version.";
    public string Unavailable => German ? "Projekt nicht verfügbar. Datenbank, Version oder Zugriff prüfen"
        : "Project unavailable. Check database, version or access";
    public string Counts(int characters, int dialogs) =>
        $"{characters} {(characters == 1 ? German ? "Figur" : "Character" : Characters)}   ·   " +
        $"{dialogs} {(dialogs == 1 ? "Dialog" : Dialogs)}";
}
