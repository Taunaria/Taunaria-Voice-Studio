namespace TVS.Desktop;

public sealed partial record Labels
{
    public string Compare => German ? "Blindvergleich" : "Blind comparison";
    public string Manage => German ? "Import & Originale" : "Import & originals";
    public string FocusMode => German ? "Hörmodus" : "Focus mode";
    public string ListMode => German ? "Dialogliste" : "Dialog list";
    public string SearchPairs => German ? "Paare suchen" : "Find pairs";
    public string Hidden => German ? "Verdeckter Dialog" : "Hidden dialogue";
    public string FirstListen => German ? "Beide Takes einmal hören und jeweils direkt antworten. Danach erscheinen Text und Regie."
        : "Listen once to each take and answer immediately. The script and direction will then appear.";
    public string Response => German ? "Was hast du verstanden?" : "What did you understand?";
    public string Clear => German ? "Verstanden" : "Understood";
    public string Unclear => German ? "Unverständlich" : "Unclear";
    public string Excluded => German ? "Gesperrt" : "Excluded";
    public string Favorite => German ? "Favorit" : "Favorite";
    public string FinishReview => German ? "Abschließen & auflösen" : "Finish & reveal";
    public string Revealed => German ? "Auflösung" : "Results";
    public string RateHint => German ? "Beide Takes von 1 bis 5 bewerten und einen zulässigen Favoriten wählen."
        : "Rate both takes from 1 to 5 and choose an eligible favorite.";
    public string[] Criteria => German
        ? ["Worttreue", "Verständlichkeit", "Figurentreue", "Timing", "Wiederholung"]
        : ["Word accuracy", "Intelligibility", "Character fit", "Timing", "Replay value"];
    public string PairError => German ? "Paar nicht lesbar. Bitte die Originale prüfen."
        : "Cannot load pair. Check the original recordings.";
    public string Interrupted => German ? "Ausgabe unterbrochen. Nur das tatsächlich Gehörte angeben."
        : "Playback interrupted. Report only what you actually heard.";
    public string SaveError => German ? "Änderung nicht gespeichert. Dialoge erneut öffnen und Projektzugriff prüfen."
        : "Change not saved. Reopen dialogues and check project access.";
    public string NoCandidate => German ? "Beide Takes gesperrt. Abschluss ohne Favorit."
        : "Both takes excluded. Finish without a favorite.";
    public string Pair(int n) => German ? $"Paar {n:00}" : $"Pair {n:00}";
    public string Source(int n) => German ? $"Original {n}" : $"Original {n}";
}
