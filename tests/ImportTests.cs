using TVS.Application;
using TVS.Core;
using TVS.Storage;
using Xunit;

namespace TVS.Tests;

public sealed class ImportTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("tvs-import-").FullName;

    public void Dispose() => Directory.Delete(root, true);
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private Studio Restart() => new(new LocalStore(root));
    private string ManifestPath => Path.Combine(root, "dialog.csv");
    private string Sample => Path.Combine(AppContext.BaseDirectory, "baumeister.json");
    private string Originals(Guid project) => Path.Combine(root, project.ToString(), "originals");

    private void Csv(params string[] rows) => File.WriteAllLines(ManifestPath,
        ["Key,Language,Text,Status,Variant,Direction,Wav", .. rows]);

    [Fact]
    public void DemoImportsEightScriptsOnceAndTextChangePreservesOriginalRevision()
    {
        var studio = Restart();
        var project = studio.AddCharacter(studio.Create("Pilot").Id, "Baumeister");
        var figure = project.LastCharacter!.Value;
        var preview = studio.PreviewImport(project.Id, figure, Sample, Token);
        Assert.True(preview.CanCommit);
        Assert.Equal(8, preview.Rows.Length);
        Assert.All(preview.Rows, row => Assert.Equal(ImportText.New, row.Text));
        Assert.Empty(studio.ReadScripts(project.Id, token: Token).Entries);
        studio.Import(preview, Token);

        studio = Restart();
        preview = studio.PreviewImport(project.Id, figure, Sample, Token);
        Assert.All(preview.Rows, row => Assert.Equal(ImportText.Unchanged, row.Text));
        studio.Import(preview, Token);
        Assert.Equal(8, studio.ReadScripts(project.Id, token: Token).Entries.Length);
        Assert.Equal(4, studio.Resume(project.Id).DialogCount);

        Csv("thaw.04,de,Das Eis bricht!,original,,,");
        preview = studio.PreviewImport(project.Id, figure, ManifestPath, Token);
        Assert.Equal(ImportText.Revision, Assert.Single(preview.Rows).Text);
        studio.Import(preview, Token);
        var revisions = studio.ReadScripts(project.Id, token: Token).Entries
            .Where(e => e.Key == new ScriptKey("thaw.04", "default", "de")).ToArray();
        Assert.Equal([2, 1], revisions.Select(e => e.Revision.Number));
        Assert.Equal(["Das Eis bricht!", "Das Eis taut! Runter da!"], revisions.Select(e => e.Revision.Text));
    }

    [Fact]
    public void SharedBytesUseOneOriginalAndTakeMetadataSurvivesRestart()
    {
        var studio = Restart();
        var project = studio.AddCharacter(studio.Create("Pilot").Id, "Baumeister");
        var character = project.LastCharacter!.Value;
        studio.CreateAndAssignProfile(project.Id, character, "Profil C");
        string source = Path.Combine(root, "source.wav");
        var bytes = AudioTests.Tone(0.25);
        File.WriteAllBytes(source, bytes);
        Csv("line.one,de,\"Hallo, du\",original,,,source.wav", "line.one,en,Hello,working_translation,alt,,source.wav");

        var preview = studio.PreviewImport(project.Id, character, ManifestPath, Token);
        Assert.True(preview.CanCommit);
        studio.Import(preview, Token);
        var file = Assert.Single(Directory.GetFiles(Originals(project.Id)));
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal(bytes, File.ReadAllBytes(source));

        studio = Restart();
        Assert.Equal("Profil C", Assert.Single(studio.CharacterLibrary(project.Id, character).Profiles).Name);
        var entries = studio.ReadScripts(project.Id, verifyMedia: true, token: Token).Entries;
        Assert.Equal(2, entries.Length);
        var expected = WaveReader.Inspect(new MemoryStream(bytes), Token);
        Assert.All(entries, entry =>
        {
            var take = Assert.Single(entry.Takes);
            Assert.Equal(MediaState.Verified, take.State);
            Assert.Equal(expected, take.Metadata);
        });
        Assert.Contains(entries, e => e.Revision.Text == "Hallo, du");
        using (var db = Schema.Open(Path.Combine(root, project.Id.ToString(), "studio.sqlite")))
        {
            using var command = db.CreateCommand();
            command.CommandText = "SELECT count(*) FROM takes WHERE profile_version_id IS NOT NULL AND origin='local'";
            Assert.Equal(2L, command.ExecuteScalar());
        }

        preview = studio.PreviewImport(project.Id, character, ManifestPath, Token);
        Assert.All(preview.Rows, row => Assert.Equal(ImportAudio.Unchanged, row.Audio));
        studio.Import(preview, Token);
        Assert.All(studio.ReadScripts(project.Id, token: Token).Entries, entry => Assert.Single(entry.Takes));

        bytes[^1] ^= 0x40;
        File.WriteAllBytes(file, bytes);
        Assert.All(studio.ReadScripts(project.Id, verifyMedia: true, token: Token).Entries,
            entry => Assert.Equal(MediaState.Damaged, Assert.Single(entry.Takes).State));
        File.Delete(file);
        Assert.All(studio.ReadScripts(project.Id, verifyMedia: true, token: Token).Entries,
            entry => Assert.Equal(MediaState.Missing, Assert.Single(entry.Takes).State));
        Assert.All(studio.PreviewImport(project.Id, character, ManifestPath, Token).Rows,
            row => Assert.Equal(ImportProblem.DamagedOriginal, row.Problem));

        File.WriteAllText(Path.Combine(Originals(project.Id), ".import-interrupted.tmp"), "");
        Assert.Equal(1, Restart().ReadScripts(project.Id, token: Token).UntrackedOriginals);
    }

    [Fact]
    public void MissingCorruptAndUnmappedRowsBlockTheEntireBatch()
    {
        var studio = Restart();
        var project = studio.AddCharacter(studio.Create("First").Id, "Lee");
        var one = project.LastCharacter!.Value;
        var two = studio.AddCharacter(project.Id, "Lee").LastCharacter!.Value;
        var other = studio.AddCharacter(studio.Create("Second").Id, "Lee");
        Csv("line.one,de,First,original,,,");
        studio.Import(studio.PreviewImport(project.Id, one, ManifestPath, Token), Token);
        Assert.Equal(ImportProblem.WrongCharacter,
            Assert.Single(studio.PreviewImport(project.Id, two, ManifestPath, Token).Rows).Problem);
        studio.Import(studio.PreviewImport(other.Id, other.LastCharacter!.Value, ManifestPath, Token), Token);

        File.WriteAllBytes(Path.Combine(root, "bad.wav"), [1, 2, 3]);
        Csv("line.two,de,Missing,draft,,,missing.wav", "line.three,de,Invalid,draft,,,bad.wav",
            "line.four,de,Valid,draft,,,");
        var preview = studio.PreviewImport(project.Id, one, ManifestPath, Token);
        Assert.False(preview.CanCommit);
        Assert.Equal(ImportProblem.MissingWave, preview.Rows[0].Problem);
        Assert.Equal(ImportProblem.InvalidWave, preview.Rows[1].Problem);
        Assert.Null(preview.Rows[2].Problem);
        Assert.Throws<ImportException>(() => studio.Import(preview, Token));
        Assert.Equal(one, Assert.Single(studio.ReadScripts(project.Id, token: Token).Entries).CharacterId);
        Assert.Equal(other.LastCharacter, Assert.Single(studio.ReadScripts(other.Id, token: Token).Entries).CharacterId);
    }

    [Fact]
    public void CancellationAndStaleSecondRowLeaveNoTextOrAudioFromTheBatch()
    {
        var studio = Restart();
        var project = studio.AddCharacter(studio.Create("Pilot").Id, "Baumeister");
        var character = project.LastCharacter!.Value;
        File.WriteAllBytes(Path.Combine(root, "one.wav"), AudioTests.Tone(0.25));
        string second = Path.Combine(root, "two.wav");
        File.WriteAllBytes(second, AudioTests.Tone(0.4));
        Csv("line.one,de,First,original,,,one.wav", "line.two,de,Second,original,,,two.wav");
        var preview = studio.PreviewImport(project.Id, character, ManifestPath, Token);
        Assert.True(preview.CanCommit);
        Assert.Throws<OperationCanceledException>(() => studio.Import(preview, new CancellationToken(true)));

        File.WriteAllBytes(second, AudioTests.Tone(0.3));
        Assert.Equal(ImportProblem.StalePreview, Assert.Throws<ImportException>(() => studio.Import(preview, Token)).Problem);
        Assert.Empty(Restart().ReadScripts(project.Id, token: Token).Entries);
        Assert.Empty(Directory.GetFiles(Originals(project.Id)));

        studio.Import(studio.PreviewImport(project.Id, character, ManifestPath, Token), Token);
        Assert.Equal(2, Restart().ReadScripts(project.Id, token: Token).Entries.Length);
    }

    [Fact]
    public void DuplicateRowsAndPathsOutsideTheManifestDirectoryAreRejected()
    {
        var studio = Restart();
        var project = studio.AddCharacter(studio.Create("Pilot").Id, "Baumeister");
        var character = project.LastCharacter!.Value;
        Csv("line.one,de,First,original,,,", "line.one,DE,Second,original,default,,",
            "line.two,de,Outside,original,,,../outside.wav");
        var rows = studio.PreviewImport(project.Id, character, ManifestPath, Token).Rows;
        Assert.Equal([ImportProblem.DuplicateRow, ImportProblem.DuplicateRow, ImportProblem.InvalidWave],
            rows.Select(row => row.Problem!.Value));
    }
}
