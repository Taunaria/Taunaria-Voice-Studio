using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using TVS.Application;
using TVS.Core;
using TVS.Desktop;
using TVS.Storage;
using Xunit;

namespace TVS.Tests;

public sealed partial class DesktopTests
{
    private sealed class RecordedPlayer : IAudioPlayer
    {
        public bool Interrupted { get; set; }
        public bool DeviceMissing { get; set; }
        public readonly List<Playback> Played = [];
        public Task PlayAsync(Playback take, bool repeat = false, CancellationToken cancellation = default)
        {
            Assert.False(repeat);
            if (DeviceMissing) throw new AudioDeviceException("No device", beforeOutput: true);
            Played.Add(take);
            if (Interrupted) throw new AudioDeviceException("Disconnected");
            return Task.CompletedTask;
        }
        public void Stop() { }
    }

    private static ScriptEntry ImportPair(string root, Studio studio, Project project, string language = "de",
        string key = "freeze.04", string text = "Vorsicht, das Eis bricht!")
    {
        var path = Path.Combine(root, "dialog.csv");
        var character = project.LastCharacter!.Value;
        for (int i = 1; i <= 2; i++)
        {
            studio.CreateAndAssignProfile(project.Id, character, $"SecretVoice{i}");
            string clip = $"Supplier{i}.wav";
            File.WriteAllBytes(Path.Combine(root, clip), AudioTests.Tone(0.5 / i, 55000 + i * 12000, envelope: true));
            File.WriteAllText(path, $"Key,Language,Text,Status,Direction,Wav\n{key},{language},\"{text}\",original,Sofort rufen,{clip}");
            studio.Import(studio.PreviewImport(project.Id, character, path));
        }
        return studio.ReadScripts(project.Id).Entries.First(e => e.Key.GameKey == key && e.Key.Language == language);
    }

    [Fact]
    public void SessionChecksRevisionIdentityStaleWritesAndExclusion()
    {
        var root = Directory.CreateTempSubdirectory("tvs-pair-");
        try
        {
            var store = new LocalStore(root.FullName);
            var studio = new Studio(store);
            var p = studio.AddCharacter(studio.Create("Nordlicht").Id, "Alex");
            var first = ImportPair(root.FullName, studio, p);
            var translation = ImportPair(root.FullName, studio, p, "en");
            var revised = ImportPair(root.FullName, studio, p, text: "Achtung!");
            var pair = new TakePair(first.Revision.Id, 1, 2);
            var s = store.OpenPair(p.Id, pair, true);
            Assert.NotEqual(s.Id, studio.OpenPair(p.Id, pair with { Revision = revised.Revision.Id }).Id);
            Assert.NotEqual(s.Id, studio.OpenPair(p.Id, pair with { Revision = translation.Revision.Id }).Id);
            Assert.Throws<InvalidDataException>(() => studio.OpenPair(p.Id, pair with { Second = 3 }));
            Assert.Throws<InvalidDataException>(() => studio.OpenPair(p.Id, pair with { Second = 1 }));
            Assert.Throws<InvalidDataException>(() => studio.OpenPair(studio.Create("Other").Id, pair));
            Assert.Throws<InvalidDataException>(() => studio.Reveal(p.Id, s.Id));
            Assert.Throws<InvalidDataException>(() => s.Apply(new Answer(1, true, "guess")));
            var started = studio.ChangeReview(p.Id, s, new Listen(2, 1));
            Assert.Throws<InvalidDataException>(() => studio.ChangeReview(p.Id, s, new Listen(1, 1)));
            Assert.Throws<InvalidDataException>(() => started.Apply(new Listen(2, 1)));
            Assert.Throws<InvalidDataException>(() => started.Apply(new Answer(2, true, " ")));
            var answered = started.Apply(new Answer(2, false, ""));
            Assert.Throws<InvalidDataException>(() => answered.Apply(new Answer(2, true, "changed")));
            Assert.Throws<InvalidDataException>(() => answered.Apply(new Rate(2, 0, 3)));
            var both = answered.Apply(new Listen(1, 1)).Apply(new Answer(1, false, ""));
            Assert.Throws<InvalidDataException>(() => both.Apply(new Rate(1, 0, 0)));
            Assert.Throws<InvalidDataException>(() => both.Apply(new Rate(1, 0, 6)));
            Assert.Throws<InvalidDataException>(() => both.Apply(new Prefer(2)));
            Assert.Throws<InvalidDataException>(() => both.Apply(new Finish()));
            for (int i = 0; i < 5; i++) both = both.Apply(new Rate(1, i, 3)).Apply(new Rate(2, i, 4));
            Assert.Null(both.Apply(new Finish()).Favorite);
        }
        finally { root.Delete(true); }
    }

    private static void Keyboard(Window window, string name)
    {
        window.UpdateLayout();
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible &&
            (AutomationProperties.GetName(b) == name || b.Content as string == name));
        Assert.True(button.IsEffectivelyEnabled, name);
        Assert.True(button.Focus(), name);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.UpdateLayout();
    }

    private static void CheckBlind(Window window, bool before)
    {
        window.UpdateLayout();
        foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
        {
            var visible = $"{AutomationProperties.GetName(control)} {ToolTip.GetTip(control)} " +
                $"{(control as TextBlock)?.Text} {(control as TextBox)?.Text} {((control as Button)?.Content as string)}";
            Assert.DoesNotContain("SecretVoice", visible);
            Assert.DoesNotContain("Supplier", visible);
            if (!before) continue;
            foreach (var token in new[] { "freeze", "Eis bricht", "Sofort rufen" })
                Assert.DoesNotContain(token, visible);
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BlindSessionSurvivesNavigationAndRestart(bool reverse)
    {
        var root = Directory.CreateTempSubdirectory("tvs-blind-");
        var store = new LocalStore(root.FullName);
        var studio = new Studio(store) { UiLanguage = "de" };
        var p = studio.AddCharacter(studio.Create("Nordlicht").Id, "Alex");
        var other = studio.AddCharacter(studio.Create("Südwind").Id, "Alex");
        var entry = ImportPair(root.FullName, studio, p);
        ImportPair(root.FullName, studio, p, key: "build.01");
        ImportPair(root.FullName, studio, other);
        var pair = new TakePair(entry.Revision.Id, 1, 2);
        var initial = store.OpenPair(p.Id, pair, reverse);
        var player = new RecordedPlayer();
        var shell = new Shell(studio, new WaveReader(store), player);
        var window = new MainWindow { DataContext = shell, Height = 880 };
        async Task<ListeningPanel> Open(string project)
        {
            shell.Cards.Single(c => c.Name == project).Open.Execute(null);
            Click(window, shell.NavigateCommand, "dialogs");
            var panel = Assert.IsType<ListeningPanel>(shell.Listening);
            await panel.LoadingTask;
            window.UpdateLayout();
            return panel;
        }
        try
        {
            window.Show();
            var view = await Open("Nordlicht");
            Assert.Equal(initial, view.State);
            Assert.Equal(entry.Takes[reverse ? 1 : 0].Metadata.Sha256, view.First!.Hash);
            CheckBlind(window, true);
            if (reverse) Capture(window, "Verdeckter Dialog", "blind-list-de");
            Keyboard(window, "Hörmodus");
            Assert.True(view.Focus);
            player.DeviceMissing = true;
            Keyboard(window, "Abspielen · Take 1");
            Assert.True(view.CanPlayFirst);
            Assert.False(view.Asking);
            player.DeviceMissing = false;
            player.Interrupted = reverse;
            Keyboard(window, "Abspielen · Take 1");
            Assert.True(view.Asking);
            if (reverse) Assert.Equal(view.Text.Interrupted, view.Message);
            player.Interrupted = false;
            await view.PlayCommand.ExecuteAsync("1");
            Assert.Single(player.Played);
            window.Close();

            store = new LocalStore(root.FullName);
            shell = new Shell(new Studio(store), new WaveReader(store), player);
            window = new MainWindow { DataContext = shell, Height = 880 };
            window.Show();
            view = await Open("Nordlicht");
            Assert.True(view.Asking);
            Assert.False(view.CanPlayFirst);
            Assert.Equal(initial.Id, view.State!.Id);
            CheckBlind(window, true);
            Keyboard(window, "Unverständlich");
            Assert.False(view.CanPlayFirst);
            Keyboard(window, "Abspielen · Take 2");
            var box = window.GetVisualDescendants().OfType<TextBox>().Single(b =>
                b.IsEffectivelyVisible && AutomationProperties.GetName(b) == view.Prompt);
            box.Focus();
            window.KeyTextInput("Vom See weg");
            Keyboard(window, "Verstanden");
            Assert.True(view.Ready);
            Assert.False(view.CanPreferFirst);
            Assert.True(view.CanPreferSecond);
            Keyboard(window, "Abspielen · Take 1");
            Assert.Equal(3, player.Played.Count);
            Assert.Equal(player.Played[0].Clip.Hash, player.Played[2].Clip.Hash);
            Assert.NotEqual(player.Played[0].Clip.Hash, player.Played[1].Clip.Hash);
            Assert.Equal(player.Played[0].Gain, view.State.Left.Gain);
            Keyboard(window, "Favorit · Take 2");
            for (int i = 0; i < 5; i++)
            {
                Keyboard(window, $"Take 1 · {view.Text.Criteria[i]} · {i + 1}");
                Keyboard(window, $"Take 2 · {view.Text.Criteria[i]} · {5 - i}");
            }
            Assert.True(view.CanFinish);
            if (reverse) Capture(window, entry.Revision.Text, "blind-rated-de");
            Keyboard(window, "Hörmodus");
            Keyboard(window, "Oberfläche · EN");
            CheckBlind(window, false);
            if (reverse) Capture(window, entry.Revision.Text, "blind-focus-en");
            Keyboard(window, "Dialog list");
            Assert.False(view.Focus);
            Assert.Equal("DE", shell.Languages.Single(l => l.Active).Tag);
            Click(window, shell.NavigateCommand, "projects");
            var alternate = await Open("Südwind");
            Assert.False(alternate.Ready);
            Assert.NotEqual(initial.Id, alternate.State!.Id);
            Click(window, shell.NavigateCommand, "projects");
            view = await Open("Nordlicht");
            Assert.Equal(initial.Id, view.State!.Id);
            Assert.Equal(new[] { 5, 4, 3, 2, 1 }, view.State.Right.Scores());
            Assert.Equal("Vom See weg", view.State.Right.Answer!.Response);
            Assert.Equal(reverse ? 1 : 2, view.State.Favorite);
            Keyboard(window, "Finish & reveal");
            Assert.True(view.Completed);
            if (reverse) Capture(window, entry.Revision.Text, "blind-reveal-en");
            Assert.Contains(reverse ? "SecretVoice2" : "SecretVoice1", view.FirstSource);
            Assert.Contains(reverse ? "SecretVoice1" : "SecretVoice2", view.SecondSource);
            Assert.Throws<InvalidDataException>(() => view.State.Apply(new Rate(2, 0, 1)));
            Assert.Equal(view.State, new LocalStore(root.FullName).OpenPair(p.Id, pair, !reverse));
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }
}
