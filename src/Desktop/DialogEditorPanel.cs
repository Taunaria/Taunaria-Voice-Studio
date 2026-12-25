using CommunityToolkit.Mvvm.Input;
using TVS.Application;
using TVS.Core;

namespace TVS.Desktop;

public sealed partial class Shell
{
    private readonly ILocalSpeech dialogSpeech;
    private readonly IModelDirectionCapabilities dialogCapabilities;
    public DialogEditor? Editor { get; private set; }
    public bool CanEditDialogs => InDialogs && !Comparing && !ImportBusy && !HasImport && Editor is null;
    public bool ShowDialogLibrary => InDialogs && Editor is null;
    public bool ShowDialogEditor => InDialogs && !Comparing && Editor is not null;

    public ScriptLine[] MissingDialogLines
    {
        get
        {
            if (!CanEditDialogs || current?.LastLanguage is not Guid languageId) return [];
            var language = current.Languages.Single(l => l.Id == languageId).Tag;
            return CharacterScripts.GroupBy(row => (row.Key.GameKey, row.Key.Variant))
                .Where(group => group.All(row => row.Key.Language != language))
                .Select(group =>
                {
                    var key = new ScriptKey(group.Key.GameKey, group.Key.Variant, language);
                    return new ScriptLine(KeyLabel(key), Text.MissingTranslation, "", "", "", EditDialogAction(key), Text.EditDialog);
                }).ToArray();
        }
    }

    private IRelayCommand EditDialogAction(ScriptKey key) => new RelayCommand(() => Run(() =>
    {
        if (!CanEditDialogs || current is not { LastCharacter: Guid character } project) return;
        var language = project.Languages.Single(l => l.Id == project.LastLanguage).Tag;
        if (key.Language != language) return;
        Editor = new DialogEditor(studio, dialogSpeech, dialogCapabilities, project.Id, character, key, Text, () =>
        {
            scriptLibrary = studio.ReadScripts(project.Id);
            OnPropertyChanged(string.Empty);
        });
    }));

    [RelayCommand]
    private void CloseEditor() => Run(() => TryCloseEditor());

    private bool TryCloseEditor()
    {
        if (Editor is null) return true;
        if (!Editor.TryLeave()) return false;
        Editor = null;
        return true;
    }
}
