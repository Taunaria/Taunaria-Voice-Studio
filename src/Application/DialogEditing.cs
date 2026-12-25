using System.Text.RegularExpressions;
using TVS.Core;

namespace TVS.Application;

public interface IModelDirectionCapabilities
{
    DirectionFeatures Supported(string? modelId, string language, Direction direction);
}

public interface ILocalSpeech
{
    Task<bool> SpeakAsync(string language, string[] phrases, int tempoPercent, int pauseMilliseconds,
        CancellationToken cancellation);
}

public static class DialogEditing
{
    public static void Validate(DialogDraft draft)
    {
        ValidateText(draft.Text, 8000);
        if (string.IsNullOrWhiteSpace(draft.Text)) throw new ArgumentException(nameof(draft.Text));
        ValidateDirection(draft.Text, draft.Direction);
        ValidateLexicon(draft.Pronunciations);
    }

    private static void ValidateDirection(string text, Direction direction)
    {
        ValidateText(direction.Notes, 8000);
        ValidateText(direction.Emotion, 120);
        ValidateText(direction.Emphasis, 120);
        if (direction.Emphasis.Length > 0 && !text.Contains(direction.Emphasis, StringComparison.Ordinal))
            throw new ArgumentException(nameof(direction.Emphasis));
        if (direction.TempoPercent is < 50 or > 200 || direction.PauseMilliseconds is < 0 or > 5000 ||
            direction.PauseAfter < 0 || direction.PauseAfter > text.Length ||
            (direction.PauseAfter < text.Length && char.IsLowSurrogate(text[direction.PauseAfter])) ||
            (direction.PauseMilliseconds > 0 && (direction.PauseAfter == 0 || direction.PauseAfter == text.Length)))
            throw new ArgumentException(nameof(direction));
    }

    private static void ValidateLexicon(Pronunciation[] entries)
    {
        if (entries.Length > 200) throw new ArgumentException(nameof(entries));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            ValidateText(entry.Term, 120);
            ValidateText(entry.Spoken, 120);
            if (string.IsNullOrWhiteSpace(entry.Term) || string.IsNullOrWhiteSpace(entry.Spoken) ||
                entry.Term.Any(char.IsControl) || entry.Spoken.Any(char.IsControl) || !seen.Add(entry.Term))
                throw new ArgumentException(nameof(entries));
        }
    }

    private static void ValidateText(string text, int limit)
    {
        if (text.Length > limit || text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            throw new ArgumentException(nameof(text));
    }

    public static string[] PrepareSpeech(DialogDraft draft)
    {
        Validate(draft);
        var direction = draft.Direction;
        string[] phrases = direction.PauseMilliseconds > 0
            ? [draft.Text[..direction.PauseAfter], draft.Text[direction.PauseAfter..]] : [draft.Text];
        if (draft.Pronunciations.Length == 0) return phrases;
        var terms = draft.Pronunciations.ToDictionary(e => e.Term, e => e.Spoken, StringComparer.OrdinalIgnoreCase);
        var pattern = string.Join("|", terms.Keys.OrderByDescending(key => key.Length).Select(Regex.Escape));
        var expression = new Regex($@"(?<![\p{{L}}\p{{M}}\p{{N}}_])(?:{pattern})(?![\p{{L}}\p{{M}}\p{{N}}_])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return phrases.Select(phrase => expression.Replace(phrase, match => terms[match.Value])).ToArray();
    }
}
