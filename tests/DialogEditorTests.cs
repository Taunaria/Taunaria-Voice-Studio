using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using TVS.Application;
using TVS.Core;
using TVS.Desktop;
using TVS.Storage;
using Xunit;

namespace TVS.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public void EditorRevisionsPreserveMigratedBlindSessionAndIsolateLexiconByLanguage()
    {
        var root = Directory.CreateTempSubdirectory("tvs-editor-revisions-");
        try
        {
            var store = new LocalStore(root.FullName);
            var studio = new Studio(store);
            var project = studio.AddCharacter(studio.Create("Nordlicht").Id, "Alex");
            var character = project.LastCharacter!.Value;
            var hammer = ImportPair(root.FullName, studio, project, key: "build.02.a", text: "Wo ist mein Hammer? Ach, da!");
            var warning = ImportPair(root.FullName, studio, project, key: "thaw.04", text: "Das Eis taut! Runter da!");
            var english = ImportPair(root.FullName, studio, project, "en", hammer.Key.GameKey, "Where is my hammer?");
            var pair = new TakePair(hammer.Revision.Id, 1, 2);
            var session = store.OpenPair(project.Id, pair, true);
            session = studio.ChangeReview(project.Id, session, new Listen(1, 1));
            session = studio.ChangeReview(project.Id, session, new Answer(1, true, "Hammer"));

            // Recreate the prior schema around real imported takes and a persisted session.
            using (var db = Schema.Open(Path.Combine(root.FullName, project.Id.ToString(), "studio.sqlite")))
            using (var command = db.CreateCommand())
            {
                command.CommandText = """
                    DROP TABLE editor_revisions;
                    DROP TABLE direction_details;
                    DROP TABLE pronunciation_versions;
                    PRAGMA user_version=4;
                    """;
                command.ExecuteNonQuery();
            }
            studio = new Studio(new LocalStore(root.FullName));
            var original = Assert.IsType<DialogRevision>(studio.ReadDialog(project.Id, character, hammer.Key).Current);
            var directed = studio.SaveDialog(project.Id, character, hammer.Key, original.Script.Id, 0,
                new(original.Script.Text, new("Hektisch, dann erleichtert", "Suche", "Hammer", 105, 18, 250), []));
            var direction = Assert.IsType<DialogRevision>(directed.Current);
            Assert.Equal(original.TextId, direction.TextId);
            Assert.NotEqual(original.DirectionId, direction.DirectionId);
            Assert.True(direction.RequiresApproval);

            var edited = studio.SaveDialog(project.Id, character, hammer.Key, direction.Script.Id, 0,
                new("Wo ist mein Hammer? Gefunden!", direction.Direction, [new("Hammer", "Hamm-er")]));
            var changed = Assert.IsType<DialogRevision>(edited.Current);
            Assert.NotEqual(direction.TextId, changed.TextId);
            Assert.Equal(direction.DirectionId, changed.DirectionId);
            Assert.Equal(1, changed.Lexicon.Version);
            Assert.Equal(1, studio.ReadDialog(project.Id, character, warning.Key).Current!.Lexicon.Version);
            Assert.Equal(english.Revision.Id, studio.ReadDialog(project.Id, character, english.Key).Current!.Script.Id);
            Assert.Throws<InvalidDataException>(() => studio.SaveDialog(project.Id, character, hammer.Key,
                direction.Script.Id, 0, new(direction.Script.Text, direction.Direction, [])));

            var restored = studio.RestoreDialog(project.Id, character, hammer.Key, changed.Script.Id, original.Script.Id);
            Assert.Equal(original.Script.Text, restored.Current!.Script.Text);
            Assert.Equal(original.DirectionId, restored.Current.DirectionId);
            Assert.Equal(0, restored.Current.Lexicon.Version);
            Assert.True(restored.Current.RequiresApproval);
            Assert.Equal(original.Script.Id, restored.History.Last().Script.Id);

            studio = new Studio(new LocalStore(root.FullName));
            Assert.Equal(restored.Current.Script.Id, studio.ReadDialog(project.Id, character, hammer.Key).Current!.Script.Id);
            var entries = studio.ReadScripts(project.Id, token: TestContext.Current.CancellationToken).Entries;
            Assert.Equal(hammer.Takes.Select(t => t.Metadata),
                entries.Single(e => e.Revision.Id == original.Script.Id).Takes.Select(t => t.Metadata));
            Assert.Empty(entries.Single(e => e.Revision.Id == restored.Current.Script.Id).Takes);
            Assert.Equal(session, studio.OpenPair(project.Id, pair));
        }
        finally { root.Delete(true); }
    }

    private sealed class PreviewSpeech : ILocalSpeech
    {
        internal readonly List<(string Language, string[] Phrases, int Tempo, int Pause)> Calls = [];
        internal bool HasVoice = true;
        internal bool WaitForStop;
        internal bool Stopped;
        public async Task<bool> SpeakAsync(string language, string[] phrases, int tempoPercent, int pauseMilliseconds,
            CancellationToken cancellation)
        {
            Calls.Add((language, phrases, tempoPercent, pauseMilliseconds));
            if (WaitForStop)
            {
                try { await Task.Delay(Timeout.Infinite, cancellation); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    Stopped = true;
                    throw;
                }
            }
            return HasVoice;
        }
    }

    [AvaloniaFact]
    public async Task OfflineDraftUsesScriptLanguageAndStaysOutsideBlindComparison()
    {
        var root = Directory.CreateTempSubdirectory("tvs-editor-ui-");
        var store = new LocalStore(root.FullName);
        var studio = new Studio(store) { UiLanguage = "de" };
        var project = studio.AddCharacter(studio.Create("Grimbel Tower Defence").Id, "Baumeister");
        var hammer = ImportPair(root.FullName, studio, project, key: "build.02.a", text: "Wo ist mein Hammer? Ach, da!");
        ImportPair(root.FullName, studio, project, key: "thaw.04", text: "Das Eis taut! Runter da!");
        ImportPair(root.FullName, studio, project, "en", hammer.Key.GameKey, "Where is my hammer? Oh, there it is!");
        var speech = new PreviewSpeech();
        var shell = new Shell(studio, new WaveReader(store), new RecordedPlayer(), speech);
        var window = new MainWindow { DataContext = shell, Height = 1040 };
        try
        {
            window.Show();
            shell.Cards.Single().Open.Execute(null);
            Click(window, shell.NavigateCommand, "dialogs");
            Assert.True(shell.Comparing);
            Assert.Null(shell.Editor);
            Assert.Empty(shell.ScriptLines);
            Click(window, shell.ManageCommand);
            Keyboard(window, "Dialog bearbeiten · build.02.a · DE");
            var editor = Assert.IsType<DialogEditor>(shell.Editor);
            var script = window.GetVisualDescendants().OfType<TextBox>().Single(b =>
                b.IsEffectivelyVisible && AutomationProperties.GetName(b) == editor.Text.EditorScript);
            Assert.True(script.Focus());
            script.CaretIndex = script.Text!.Length;
            window.KeyTextInput(" Test.");
            Assert.EndsWith("Test.", editor.Script);
            editor.Emotion = "Suche";
            editor.Emphasis = "Hammer";
            editor.Tempo = "105";
            editor.PauseAfter = "18";
            editor.PauseMilliseconds = "250";
            editor.LexiconText = "Hammer = Hamm-er";
            Assert.Contains("Regieziel", editor.Goals);
            Assert.Contains(editor.Text.EditorTempo, editor.Goals);
            editor.ModelId = "eleven_multilingual_v2";
            Assert.DoesNotContain(editor.Text.EditorTempo, editor.Goals);
            Assert.DoesNotContain(editor.Text.EditorPauseMs, editor.Goals);
            Assert.Contains(editor.Text.EditorEmphasis, editor.Goals);
            editor.ModelId = "eleven_v3";
            Assert.Contains(editor.Text.EditorTempo, editor.Goals);
            Assert.Contains(editor.Text.EditorPauseMs, editor.Goals);
            Capture(window, editor.Text.EditorTitle, "dialog-editor-de");
            Keyboard(window, "Lokale Vorschau");
            await editor.PlayCommand.ExecutionTask!;
            var call = Assert.Single(speech.Calls);
            Assert.Equal("de", call.Language);
            Assert.Contains("Hamm-er", call.Phrases[0]);
            Assert.EndsWith("Test.", call.Phrases[1]);
            Assert.Equal((105, 250), (call.Tempo, call.Pause));
            Assert.Equal(hammer.Revision.Text, studio.ReadDialog(project.Id, project.LastCharacter!.Value, hammer.Key).Current!.Script.Text);
            speech.WaitForStop = true;
            Keyboard(window, "Lokale Vorschau");
            Assert.True(editor.Playing);
            Keyboard(window, "Vorschau stoppen");
            await editor.PlayCommand.ExecutionTask!;
            Assert.True(speech.Stopped);
            Assert.False(editor.Playing);
            speech.WaitForStop = false;
            Keyboard(window, "Revision speichern");
            Assert.True(editor.RequiresApproval);
            Assert.Equal(2, speech.Calls.Count);
            Keyboard(window, "Editor schließen");
            Keyboard(window, "Dialog bearbeiten · thaw.04 · DE");
            var warning = Assert.IsType<DialogEditor>(shell.Editor);
            Keyboard(window, "Lokale Vorschau");
            await warning.PlayCommand.ExecutionTask!;
            Assert.Equal("de", speech.Calls.Last().Language);
            Assert.Equal("Das Eis taut! Runter da!", Assert.Single(speech.Calls.Last().Phrases));
            Keyboard(window, "Editor schließen");
            shell.Languages.Single(l => l.Tag == "EN").Pick.Execute(null);
            Click(window, shell.SwitchCommand, "en");
            Keyboard(window, "Edit dialogue · build.02.a · EN");
            var english = Assert.IsType<DialogEditor>(shell.Editor);
            Capture(window, english.Text.EditorTitle, "dialog-editor-en");
            speech.HasVoice = false;
            Keyboard(window, "Local preview");
            await english.PlayCommand.ExecutionTask!;
            Assert.Equal("en", speech.Calls.Last().Language);
            Assert.Equal(english.Text.EditorVoiceMissing, english.Status);
            Keyboard(window, "Close editor");
            Keyboard(window, "Edit dialogue · thaw.04 · EN");
            var missing = Assert.IsType<DialogEditor>(shell.Editor);
            Assert.True(missing.MissingTranslation);
            Assert.False(missing.CanPreview);
            missing.Script = "The ice is melting! Get off it!";
            speech.HasVoice = true;
            Keyboard(window, "Local preview");
            await missing.PlayCommand.ExecutionTask!;
            Assert.Equal("en", speech.Calls.Last().Language);
            Assert.Equal(missing.Script, Assert.Single(speech.Calls.Last().Phrases));
            Keyboard(window, "Save revision");
            Assert.False(missing.MissingTranslation);
            Assert.True(missing.RequiresApproval);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }
}
