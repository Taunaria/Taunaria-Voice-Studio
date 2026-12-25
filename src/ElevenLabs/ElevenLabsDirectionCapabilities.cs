using TVS.Application;
using TVS.Core;

namespace TVS.ElevenLabs;

public sealed class ElevenLabsDirectionCapabilities : IModelDirectionCapabilities
{
    // Conservative offline mapping for the studio pilot languages.
    // Generic TTS availability and natural-language prompting do not establish control support.
    // See the provider's text-to-speech best practices for the speed and SSML break bounds.
    public DirectionFeatures Supported(string? modelId, string language, Direction direction)
    {
        if (modelId != "eleven_multilingual_v2" || language.Split('-')[0] is not ("de" or "en"))
            return DirectionFeatures.None;
        var features = DirectionFeatures.None;
        if (direction.TempoPercent is >= 70 and <= 120) features |= DirectionFeatures.Tempo;
        if (direction.PauseMilliseconds is >= 0 and <= 3000) features |= DirectionFeatures.Pause;
        return features;
    }
}
