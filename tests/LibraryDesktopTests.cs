using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using TVS.Application;
using TVS.Desktop;
using TVS.Storage;
using Xunit;

namespace TVS.Tests;

public sealed partial class DesktopTests
{
    [AvaloniaFact]
    public async Task CastAndImportPreviewRenderAndKeepTheSelectedScriptLanguage()
    {
        var root = Directory.CreateTempSubdirectory("tvs-library-ui-");
        var store = new LocalStore(root.FullName);
        var studio = new Studio(store) { UiLanguage = "de" };
        var project = studio.AddCharacter(studio.Create("Grimbel Tower Defence").Id, "Baumeister");
        var character = project.LastCharacter!.Value;
        var shell = new Shell(studio, new WaveReader(store), new AudioPlayer(new MissingDevice()));
        var window = new MainWindow { DataContext = shell, Height = 880 };
        string demo = Path.Combine(AppContext.BaseDirectory, "baumeister.json");
        try
        {
            window.Show();
            shell.Cards.Single().Open.Execute(null);
            shell.ProfileName = "Profil C";
            Click(window, shell.CreateVoiceCommand);
            Assert.Equal("Profil C", shell.AssignedProfileName);

            string portrait = Path.Combine(root.FullName, "portrait.png");
            WriteTestPortrait(portrait);
            shell.LoadPortrait(portrait);
            Assert.NotNull(shell.Portrait);
            Assert.NotNull(studio.CharacterLibrary(project.Id, character).Details.Portrait);

            Click(window, shell.NavigateCommand, "dialogs");
            await shell.LoadImportAsync(demo);
            Assert.True(shell.CanCommitImport);
            Assert.Equal(8, shell.ImportLines.Count());
            Click(window, shell.CancelImportCommand);
            Assert.Empty(studio.ReadScripts(project.Id, token: TestContext.Current.CancellationToken).Entries);
            await shell.LoadImportAsync(demo);
            Capture(window, shell.Text.ImportPreview, "import-de");
            Click(window, shell.SwitchCommand, "en");
            Capture(window, shell.Text.ImportPreview, "import-en");
            Click(window, shell.CommitImportCommand);
            await shell.CommitImportCommand.ExecutionTask!;
            Assert.Equal(shell.Text.ImportSaved, shell.ImportNotice);
            Assert.Equal(4, shell.ScriptLines.Count());

            shell.Languages.Single(l => l.Tag == "EN").Pick.Execute(null);
            Click(window, shell.NavigateCommand, "characters");
            Assert.All(shell.LanguageSummaries, row => Assert.Equal(4, row.Count));
            Assert.Contains(shell.LanguageSummaries, row => row.Status == "Working translation");
            Capture(window, "Character library", "library-en");
            Click(window, shell.SwitchCommand, "de");
            Assert.True(shell.Languages.Single(l => l.Tag == "EN").Active);
            Capture(window, "Figurenbibliothek", "library-de");
            shell.RemovePortraitCommand.Execute(null);
            Assert.Null(shell.Portrait);
            Assert.Null(studio.CharacterLibrary(project.Id, character).Details.Portrait);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    private static void WriteTestPortrait(string path)
    {
        using var bitmap = new SKBitmap(180, 180);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.Clear(new SKColor(17, 63, 76));
        paint.Color = new SKColor(46, 125, 130);
        canvas.DrawCircle(90, 90, 68, paint);
        paint.Color = new SKColor(173, 221, 204);
        canvas.DrawCircle(90, 68, 23, paint);
        canvas.DrawRoundRect(new SKRect(47, 98, 133, 138), 20, 20, paint);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}
