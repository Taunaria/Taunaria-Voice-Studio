using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TVS.Application;
using TVS.Core;

namespace TVS.ElevenLabs;

public sealed partial class ElevenLabsClient
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowDuplicateProperties = false
    };

    private static T Decode<T>(byte[] bytes, string? type) where T : class
    {
        if (!string.Equals(type, "application/json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        return JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new InvalidDataException();
    }

    private static string Required(string? value) =>
        !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidDataException();

    private static void Require(bool condition)
    {
        if (!condition) throw new ProviderException(ProviderError.InvalidRequest);
    }

    private sealed record Model(string ModelId, string Name, bool? CanDoTextToSpeech,
        LanguageInfo?[]? Languages, int? MaximumTextLengthPerRequest);
    private sealed record LanguageInfo(string LanguageId);
    private sealed record Page(ProviderVoice?[]? Voices, bool? HasMore, string? NextPageToken);
    private sealed record Subscription(long? CharacterCount, long? CharacterLimit);
    private sealed record Designs(Preview?[]? Previews);
    private sealed record Preview(string GeneratedVoiceId, string MediaType,
        [property: JsonPropertyName("audio_base_64")] byte[] Audio, double DurationSecs);

    public Task<VoiceModel[]> ModelsAsync(CancellationToken cancellation = default) =>
        Send("v1/models", null, null, (bytes, type) =>
            Decode<Model?[]>(bytes, type).Select(m =>
            {
                if (m?.CanDoTextToSpeech is null || m.Languages is null || m.MaximumTextLengthPerRequest < 0)
                    throw new InvalidDataException();
                return new VoiceModel(Required(m.ModelId), Required(m.Name), m.CanDoTextToSpeech.Value,
                    m.Languages.Select(l => Required(l?.LanguageId)).ToArray(), m.MaximumTextLengthPerRequest);
            }).ToArray(), cancellation);

    public async Task<ProviderVoice[]> VoicesAsync(CancellationToken cancellation = default)
    {
        List<ProviderVoice> voices = [];
        HashSet<string> seen = [];
        string path = "v2/voices";
        while (true)
        {
            var page = await Send(path, null, null, Decode<Page>, cancellation).ConfigureAwait(false);
            if (page.Voices is null || page.HasMore is null || page.Voices.Any(v => !Valid(v)))
                throw new ProviderException(ProviderError.InvalidResponse);
            voices.AddRange(page.Voices!);
            if (!page.HasMore.Value) return voices.ToArray();
            if (string.IsNullOrWhiteSpace(page.NextPageToken) || page.NextPageToken.Length > 2048 ||
                !seen.Add(page.NextPageToken) || seen.Count > 1000)
                throw new ProviderException(ProviderError.InvalidResponse);
            path = "v2/voices?next_page_token=" + Uri.EscapeDataString(page.NextPageToken);
        }
    }

    private static bool Valid(ProviderVoice? voice) =>
        !string.IsNullOrWhiteSpace(voice?.VoiceId) && !string.IsNullOrWhiteSpace(voice.Name);

    public Task<CharacterQuota> QuotaAsync(CancellationToken cancellation = default) =>
        Send("v1/user/subscription", null, null, (bytes, type) =>
        {
            var sub = Decode<Subscription>(bytes, type);
            if (sub.CharacterCount < 0 || sub.CharacterLimit < 0 ||
                (sub.CharacterCount is null && sub.CharacterLimit is null)) throw new InvalidDataException();
            var quota = new CharacterQuota(sub.CharacterCount, sub.CharacterLimit, DateTimeOffset.UtcNow);
            billing?.Book.RecordQuota(project, quota);
            return quota;
        }, cancellation);

    public Task<VoicePreview[]> DesignAsync(VoiceDesign request, Approval<VoiceDesign> approval,
        CancellationToken cancellation = default)
    {
        Require(!string.IsNullOrWhiteSpace(request.Description) &&
            request.Description.EnumerateRunes().Count() is >= 20 and <= 1000 &&
            !string.IsNullOrWhiteSpace(request.Text) && request.Text.EnumerateRunes().Count() is >= 100 and <= 1000 &&
            !string.IsNullOrWhiteSpace(request.ModelId));
        return Post("v1/text-to-voice/design?output_format=pcm_24000", request, approval,
            new { voice_description = request.Description, text = request.Text, model_id = request.ModelId },
            (bytes, type) =>
            {
                var previews = Decode<Designs>(bytes, type).Previews;
                if (previews is not { Length: > 0 }) throw new InvalidDataException();
                return previews.Select(p =>
                {
                    if (p?.Audio is not { Length: > 0 } || p.Audio.Length % 2 != 0 ||
                        p.MediaType is not ("audio/pcm" or "audio/x-pcm" or "application/octet-stream") ||
                        !double.IsFinite(p.DurationSecs) || p.DurationSecs <= 0 ||
                        Math.Abs(p.Audio.Length / 48000.0 - p.DurationSecs) > 0.05)
                        throw new InvalidDataException();
                    return new VoicePreview(Required(p.GeneratedVoiceId), p.MediaType, p.Audio, p.DurationSecs);
                }).ToArray();
            }, cancellation);
    }

    public Task<ProviderVoice> SaveAsync(SaveVoice request, Approval<SaveVoice> approval,
        CancellationToken cancellation = default)
    {
        Require(!string.IsNullOrWhiteSpace(request.GeneratedVoiceId) && !string.IsNullOrWhiteSpace(request.Name) &&
            !string.IsNullOrWhiteSpace(request.Description));
        return Post("v1/text-to-voice", request, approval,
            new { generated_voice_id = request.GeneratedVoiceId, voice_name = request.Name,
                voice_description = request.Description }, (bytes, type) =>
            {
                var voice = Decode<ProviderVoice>(bytes, type);
                return Valid(voice) ? voice : throw new InvalidDataException();
            }, cancellation);
    }

    public Task<byte[]> SynthesizeAsync(SynthesisRequest request, Approval<SynthesisRequest> approval,
        CancellationToken cancellation = default)
    {
        Require(request.RevisionId != Guid.Empty && request.ProfileVersionId != Guid.Empty &&
            !string.IsNullOrWhiteSpace(request.Text) && !string.IsNullOrWhiteSpace(request.ModelId) &&
            !string.IsNullOrWhiteSpace(request.LanguageTag) && !string.IsNullOrWhiteSpace(request.VoiceId) &&
            request.VoiceId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
        var language = request.LanguageTag.Split('-')[0].ToLowerInvariant();
        Require(language.Length == 2 && language.All(char.IsAsciiLetter));
        var payload = new Dictionary<string, string> { ["text"] = request.Text, ["model_id"] = request.ModelId };
        if (request.ModelId != "eleven_multilingual_v2") payload["language_code"] = language;
        return Post($"v1/text-to-speech/{request.VoiceId}?output_format=wav_24000", request, approval, payload,
            (bytes, type) =>
            {
                if (type is not ("audio/wav" or "audio/x-wav" or "application/octet-stream"))
                    throw new InvalidDataException();
                using var wav = new MemoryStream(bytes, writable: false);
                if (WaveReader.Inspect(wav, cancellation).SampleRate != 24000) throw new InvalidDataException();
                return bytes;
            }, cancellation);
    }
}
