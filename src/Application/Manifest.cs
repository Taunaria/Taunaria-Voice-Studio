using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;
using TVS.Core;

namespace TVS.Application;

public static partial class Manifest
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private const int MaxRows = 500;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };

    private sealed record Source(string? Key, string? Language, string? Text, string? Status,
        string? Variant, string? Direction, string? Wav);

    public static ImportRow[] Read(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length is <= 0 or > MaxBytes) throw new ImportException(ImportProblem.InvalidManifest);
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            ReadOnlySpan<byte> content = bytes;
            if (content.StartsWith("\uFEFF"u8)) content = content[3..];
            string text = Utf8.GetString(content);
            Source?[] source = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".json" => JsonSerializer.Deserialize<Source?[]>(text, JsonOptions) ?? [],
                ".csv" => ReadCsv(text),
                _ => []
            };
            if (source.Length is 0 or > MaxRows) throw new ImportException(ImportProblem.InvalidManifest);

            var rows = source.Select(Normalize).ToArray();
            var duplicates = rows.Where(row => row.Problem is null).GroupBy(row => row.Source.Key)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
            return rows.Select(row => row.Problem is null && duplicates.Contains(row.Source.Key)
                ? row with { Problem = ImportProblem.DuplicateRow } : row).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                   or DecoderFallbackException or MalformedLineException)
        {
            throw new ImportException(ImportProblem.InvalidManifest, ex);
        }
    }

    private static Source[] ReadCsv(string text)
    {
        using var parser = new TextFieldParser(new StringReader(text))
        {
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        var header = parser.ReadFields() ?? [];
        string[] required = ["Key", "Language", "Text", "Status"];
        string[] columns = [.. required, "Variant", "Direction", "Wav"];
        if (header.Distinct().Count() != header.Length || header.Except(columns).Any() ||
            required.Except(header).Any())
            throw new ImportException(ImportProblem.InvalidManifest);

        var rows = new List<Source>();
        while (parser.ReadFields() is { } fields)
        {
            if (fields.Length != header.Length || rows.Count == MaxRows)
                throw new ImportException(ImportProblem.InvalidManifest);
            string? Field(string name)
            {
                int index = Array.IndexOf(header, name);
                return index >= 0 ? fields[index] : null;
            }
            rows.Add(new(Field("Key"), Field("Language"), Field("Text"), Field("Status"),
                Field("Variant"), Field("Direction"), Field("Wav")));
        }
        return [.. rows];
    }

    private static ImportRow Normalize(Source? source, int index)
    {
        string key = source?.Key?.Trim() ?? "";
        string variant = string.IsNullOrWhiteSpace(source?.Variant) ? "default" : source.Variant.Trim();
        string language = source?.Language?.Trim().ToLowerInvariant() ?? "";
        string text = NormalizeText(source?.Text);
        string status = source?.Status?.Trim() ?? "";
        string direction = NormalizeText(source?.Direction);
        string? wave = string.IsNullOrWhiteSpace(source?.Wav) ? null : source.Wav.Trim();
        var row = new ManifestRow(new(key, variant, language), text, status, direction, wave);
        bool valid = Identifier().IsMatch(key) && Identifier().IsMatch(variant) && LanguageTag().IsMatch(language) &&
            text.Length is > 0 and <= 8000 && !string.IsNullOrWhiteSpace(text) && direction.Length <= 8000 &&
            ValidText(text) && ValidText(direction) && status is "original" or "working_translation" or "draft" or "reviewed" &&
            (wave is null || wave.Length <= 512 && !wave.Any(char.IsControl));
        return new(index + 1, row, Problem: valid ? null : ImportProblem.InvalidRow);
    }

    private static string NormalizeText(string? value) => (value ?? "").ReplaceLineEndings("\n");
    private static bool ValidText(string value) => !value.Any(c => char.IsControl(c) && c is not ('\n' or '\t'));

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,119}\z")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"\A[a-z]{2,8}(-[a-z0-9]{1,8}){0,6}\z")]
    private static partial Regex LanguageTag();
}
