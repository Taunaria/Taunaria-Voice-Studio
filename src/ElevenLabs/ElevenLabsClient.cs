using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using TVS.Application;
using TVS.Core;

namespace TVS.ElevenLabs;

public sealed record BillingContext(ICostBook Book, Guid Character, Guid PlanVersion);

public sealed partial class ElevenLabsClient : IVoiceProvider, IDisposable
{
    private readonly BillingContext? billing;
    private readonly bool loopback;
    private readonly Guid project;
    private readonly HttpClient? http;
    private readonly Func<Guid, string> readKey;

    public ElevenLabsClient(Guid project, bool online = false, BillingContext? billing = null)
        : this(project, online ? new Uri("https://api.elevenlabs.io/") : null,
            SystemCredential.Read, TimeSpan.FromSeconds(60)) => this.billing = billing;

    // Test transport accepts only a loopback port and an independent fake credential source.
    internal ElevenLabsClient(Guid project, int port, Func<Guid, string> testKey, TimeSpan timeout, BillingContext? billing = null)
        : this(project, new Uri($"http://127.0.0.1:{port}/"), testKey, timeout)
    {
        loopback = true;
        this.billing = billing;
    }

    private ElevenLabsClient(Guid project, Uri? endpoint, Func<Guid, string> readKey, TimeSpan timeout)
    {
        if (project == Guid.Empty) throw new ArgumentException(nameof(project));
        this.project = project;
        this.readKey = readKey;
        if (endpoint is null) return;
        http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            // A POST must never be replayed after a stale pooled connection fails.
            PooledConnectionLifetime = TimeSpan.Zero
        })
        {
            BaseAddress = endpoint,
            Timeout = timeout,
            MaxResponseContentBufferSize = 32 * 1024 * 1024
        };
    }

    public void Dispose() => http?.Dispose();

    private async Task<TResult> Post<T, TResult>(string path, T request, Approval<T> approval,
        object payload, Func<byte[], string?, TResult> parse, CancellationToken token) where T : class
    {
        token.ThrowIfCancellationRequested();
        if (http is null) throw new ProviderException(ProviderError.Offline);
        if (approval is null || !approval.TryConsume(project, request))
            throw new ProviderException(ProviderError.ApprovalRequired);
        // Only the isolated transport tests can exercise POST without a ledger.
        if (billing is null)
        {
            if (!loopback) throw new BudgetException(BudgetBlock.NoLimit);
            return await Send(path, payload, approval.OrderId, parse, token).ConfigureAwait(false);
        }

        Usage usage = request switch
        {
            SynthesisRequest line => Usage.Take(line),
            VoiceDesign design => new(design.ModelId, ChargeKind.Preview, design.Text.EnumerateRunes().Count(), ""),
            SaveVoice => new("voice-library", ChargeKind.SaveVoice, 0, ""),
            _ => throw new BudgetException(BudgetBlock.Invalid)
        };
        var quota = await QuotaAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        billing.Book.Reserve(project, billing.Character, billing.PlanVersion, approval.OrderId, [usage], quota);
        try
        {
            // Audio alone carries no order-specific charge. Keep the reservation until reconciliation.
            return await Send(path, payload, approval.OrderId, parse, token).ConfigureAwait(false);
        }
        catch (ProviderException ex) when (ex.UncertainOrderId is null &&
            ex.Error is ProviderError.CredentialUnavailable or ProviderError.Unauthorized or ProviderError.Forbidden
                or ProviderError.RateLimited)
        {
            billing.Book.Reconcile(project, approval.OrderId, new(0, 0, Rejected: true));
            throw;
        }
        catch (OperationCanceledException ex) when (ex is not ProviderCanceledException)
        {
            // Send wraps cancellations once a request may have left the process.
            billing.Book.Reconcile(project, approval.OrderId, new(0, 0, Rejected: true));
            throw;
        }
    }

    private async Task<T> Send<T>(string path, object? payload, Guid? order,
        Func<byte[], string?, T> parse, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (http is null) throw new ProviderException(ProviderError.Offline);

        using var request = new HttpRequestMessage(payload is null ? HttpMethod.Get : HttpMethod.Post, path)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
        if (payload is not null)
        {
            request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        string key;
        try
        {
            key = readKey(project);
            if (string.IsNullOrEmpty(key) || key.Any(c => c is < '!' or > '~'))
                throw new ProviderException(ProviderError.CredentialUnavailable);
            request.Headers.Add("xi-api-key", key);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new ProviderException(ProviderError.CredentialUnavailable);
        }

        token.ThrowIfCancellationRequested();
        try
        {
            using var response = await http.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var error = (int)response.StatusCode switch
                {
                    401 => ProviderError.Unauthorized,
                    403 => ProviderError.Forbidden,
                    429 => ProviderError.RateLimited,
                    >= 500 => ProviderError.Server,
                    _ => ProviderError.Rejected
                };
                throw new ProviderException(error, error == ProviderError.Server ? order : null);
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var type = response.Content.Headers.ContentType?.MediaType;
            if (bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(key)) >= 0 ||
                (string.Equals(type, "application/json", StringComparison.OrdinalIgnoreCase) &&
                    ContainsEscapedKey(bytes, key)))
                throw new InvalidDataException();
            return parse(bytes, type);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (order.HasValue) throw new ProviderCanceledException(order.Value, token);
            throw new OperationCanceledException(token);
        }
        catch (OperationCanceledException) { throw new ProviderException(ProviderError.Timeout, order); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or FormatException or OverflowException)
        {
            throw new ProviderException(ProviderError.InvalidResponse, order);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new ProviderException(ProviderError.Transport, order);
        }
        finally { request.Headers.Remove("xi-api-key"); }
    }

    // A reflected credential must not become a voice name, a page token or other project data.
    private static bool ContainsEscapedKey(ReadOnlySpan<byte> bytes, string key)
    {
        if (!bytes.Contains((byte)'\\')) return false;
        var reader = new Utf8JsonReader(bytes);
        while (reader.Read())
            if (reader.TokenType == JsonTokenType.String && reader.ValueIsEscaped &&
                reader.GetString()!.Contains(key, StringComparison.Ordinal)) return true;
        return false;
    }
}
