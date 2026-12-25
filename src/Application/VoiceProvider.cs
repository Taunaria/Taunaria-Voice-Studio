using TVS.Core;

namespace TVS.Application;

public sealed record VoiceModel(string ModelId, string Name, bool CanDoTextToSpeech,
    string[] Languages, int? MaximumTextLength);
public sealed record ProviderVoice(string VoiceId, string Name);
public sealed record CharacterQuota(long? Used, long? Limit, DateTimeOffset RetrievedAt);
public sealed record VoiceDesign(string Description, string Text, string ModelId);
public sealed record VoicePreview(string GeneratedVoiceId, string MediaType, byte[] Audio, double DurationSeconds);
public sealed record SaveVoice(string GeneratedVoiceId, string Name, string Description);

public interface IVoiceProvider
{
    Task<VoiceModel[]> ModelsAsync(CancellationToken cancellation);
    Task<ProviderVoice[]> VoicesAsync(CancellationToken cancellation);
    Task<CharacterQuota> QuotaAsync(CancellationToken cancellation);
    Task<VoicePreview[]> DesignAsync(VoiceDesign request, Approval<VoiceDesign> approval, CancellationToken cancellation);
    Task<ProviderVoice> SaveAsync(SaveVoice request, Approval<SaveVoice> approval, CancellationToken cancellation);
    Task<byte[]> SynthesizeAsync(SynthesisRequest request, Approval<SynthesisRequest> approval,
        CancellationToken cancellation);
}

// Issue once per explicit decision. Only immutable request records are accepted by the provider.
// Never persist approvals or reconstruct one when resuming an interrupted order.
public sealed class Approval<T> where T : class
{
    private readonly Guid project;
    private readonly T approved;
    private int consumed;

    public Guid OrderId { get; } = Guid.NewGuid();

    private Approval(Guid project, T approved) => (this.project, this.approved) = (project, approved);

    public static Approval<T> Confirm(Guid project, T request)
    {
        if (project == Guid.Empty) throw new ArgumentException(nameof(project));
        ArgumentNullException.ThrowIfNull(request);
        return new(project, request);
    }

    public bool TryConsume(Guid currentProject, T request) =>
        currentProject == project && approved.Equals(request) && Interlocked.Exchange(ref consumed, 1) == 0;
}

public enum ProviderError
{
    Offline, InvalidRequest, ApprovalRequired, CredentialUnavailable, Unauthorized, Forbidden,
    RateLimited, Rejected, Server, Timeout, Transport, InvalidResponse
}

// No response body, request, provider message, credential or nested transport exception.
public sealed class ProviderException(ProviderError error, Guid? uncertainOrderId = null)
    : Exception(error.ToString())
{
    public ProviderError Error { get; } = error;
    public Guid? UncertainOrderId { get; } = uncertainOrderId;
}

public sealed class ProviderCanceledException(Guid orderId, CancellationToken token)
    : OperationCanceledException("Order outcome unknown.", token)
{
    public Guid UncertainOrderId { get; } = orderId;
}
