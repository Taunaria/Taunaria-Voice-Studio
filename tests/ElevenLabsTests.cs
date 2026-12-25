using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using TVS.Application;
using TVS.Core;
using TVS.ElevenLabs;
using Xunit;
using static TVS.Tests.LocalProviderServer;

namespace TVS.Tests;

public sealed class ElevenLabsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly SynthesisRequest Line =
        new(Guid.NewGuid(), Guid.NewGuid(), "Hörprobe!", "de-DE", "saved", "eleven_v3");
    private static readonly VoiceDesign Design =
        new("A fictional friendly artisan", new string('a', 100), "eleven_ttv_v3");

    private static byte[] Wave()
    {
        var wav = AudioTests.Tone(0.1, 200);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), 24000);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), 48000);
        return wav;
    }

    [Fact]
    public async Task ModelsPagedVoicesAndPartialQuota()
    {
        await using var server = new LocalProviderServer();
        using var client = server.Client();
        server.Enqueue(Reply.Json("""
            [{"model_id":"m1","name":"Test","can_do_text_to_speech":true,
              "languages":[{"language_id":"de"}],"maximum_text_length_per_request":42}]
            """));
        server.Enqueue(Reply.Json("""
            {"voices":[{"voice_id":"v1","name":"One"}],"has_more":true,"next_page_token":"a&b"}
            """));
        server.Enqueue(Reply.Json("""
            {"voices":[{"voice_id":"v2","name":"Two"}],"has_more":false}
            """));
        server.Enqueue(Reply.Json("""{"character_count":123}"""));
        server.Enqueue(Reply.Json("""{"character_count":123,"character_limit":456}"""));
        var model = Assert.Single(await client.ModelsAsync(Token));
        Assert.True(model.CanDoTextToSpeech);
        Assert.Equal(42, model.MaximumTextLength);
        Assert.Equal("de", Assert.Single(model.Languages));
        Assert.Equal(["v1", "v2"], (await client.VoicesAsync(Token)).Select(v => v.VoiceId));
        Assert.Null((await client.QuotaAsync(Token)).Limit);
        var quota = await client.QuotaAsync(Token);
        Assert.Equal(123, quota.Used);
        Assert.Equal(456, quota.Limit);
        Assert.NotEqual(default, quota.RetrievedAt);
        Assert.Equal(["/v1/models", "/v2/voices", "/v2/voices?next_page_token=a%26b",
            "/v1/user/subscription", "/v1/user/subscription"], server.Requests.Select(r => r.Path));
        Assert.All(server.Requests, r => Assert.True(r.Authenticated && r.Method == "GET"));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    public async Task DesignThenExplicitSaveThenSynthesis(int characters)
    {
        await using var server = new LocalProviderServer();
        using var client = server.Client();
        var design = Design with { Text = new string('b', characters) };
        server.Enqueue(Reply.Json(JsonSerializer.Serialize(new
        {
            previews = new[] { new { generated_voice_id = "preview", media_type = "audio/pcm",
                audio_base_64 = new byte[4800], duration_secs = 0.1 } }
        })));
        server.Enqueue(Reply.Json("""{"voice_id":"saved","name":"Test"}"""));
        server.Enqueue(new(Wave(), "audio/wav"));

        var sample = Assert.Single(await client.DesignAsync(design,
            Approval<VoiceDesign>.Confirm(server.Project, design), Token));
        Assert.Equal(4800, sample.Audio.Length);
        Assert.Single(server.Requests);
        var save = new SaveVoice(sample.GeneratedVoiceId, "Test", design.Description);
        var voice = await client.SaveAsync(save, Approval<SaveVoice>.Confirm(server.Project, save), Token);
        Assert.Equal(Line.VoiceId, voice.VoiceId);
        Assert.Equal(Wave(), await client.SynthesizeAsync(Line,
            Approval<SynthesisRequest>.Confirm(server.Project, Line), Token));

        var requests = server.Requests;
        Assert.All(requests, r => Assert.True(r.Method == "POST" && r.Authenticated));
        Assert.Equal(["/v1/text-to-voice/design?output_format=pcm_24000", "/v1/text-to-voice",
            "/v1/text-to-speech/saved?output_format=wav_24000"], requests.Select(r => r.Path));
        var payloads = requests.Select(r => JsonSerializer.Deserialize<JsonElement>(r.Body)).ToArray();
        Assert.Equal(design.Description, payloads[0].GetProperty("voice_description").GetString());
        Assert.Equal(design.Text, payloads[0].GetProperty("text").GetString());
        Assert.Equal("preview", payloads[1].GetProperty("generated_voice_id").GetString());
        Assert.Equal("Test", payloads[1].GetProperty("voice_name").GetString());
        Assert.Equal(Line.ModelId, payloads[2].GetProperty("model_id").GetString());
        Assert.Equal(Line.Text, payloads[2].GetProperty("text").GetString());
        Assert.Equal("de", payloads[2].GetProperty("language_code").GetString());
    }

    [Fact]
    public async Task OfflineAndMissingOrMismatchedApprovalsStopBeforeCredentialLookup()
    {
        await using var server = new LocalProviderServer();
        using var offline = new ElevenLabsClient(server.Project);
        var approved = Approval<SynthesisRequest>.Confirm(server.Project, Line);
        Assert.Equal(ProviderError.Offline, (await Assert.ThrowsAsync<ProviderException>(
            () => offline.ModelsAsync(Token))).Error);
        Assert.Equal(ProviderError.Offline, (await Assert.ThrowsAsync<ProviderException>(
            () => offline.SynthesizeAsync(Line, approved, Token))).Error);

        using var client = server.Client();
        foreach (var changed in new[] { Line with { Text = "changed" }, Line with { VoiceId = "other" },
            Line with { ProfileVersionId = Guid.NewGuid() }, Line with { ModelId = "m2" },
            Line with { RevisionId = Guid.NewGuid() }, Line with { LanguageTag = "en" } })
            Assert.Equal(ProviderError.ApprovalRequired, (await Assert.ThrowsAsync<ProviderException>(
                () => client.SynthesizeAsync(changed, approved, Token))).Error);
        await Assert.ThrowsAsync<ProviderException>(() => client.SynthesizeAsync(Line,
            Approval<SynthesisRequest>.Confirm(Guid.NewGuid(), Line), Token));
        await Assert.ThrowsAsync<ProviderException>(() => client.SynthesizeAsync(Line, null!, Token));
        await Assert.ThrowsAsync<ProviderException>(() => client.DesignAsync(Design, null!, Token));
        await Assert.ThrowsAsync<ProviderException>(() => client.SaveAsync(new("id", "n", "d"), null!, Token));
        foreach (int length in new[] { 99, 1001 })
        {
            var bad = Design with { Text = new string('a', length) };
            Assert.Equal(ProviderError.InvalidRequest, (await Assert.ThrowsAsync<ProviderException>(
                () => client.DesignAsync(bad, Approval<VoiceDesign>.Confirm(server.Project, bad), Token))).Error);
        }
        Assert.Equal(0, server.KeyReads);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task DuplicateSubmissionCannotSpendApprovalTwice()
    {
        await using var server = new LocalProviderServer();
        using var client = server.Client();
        var approved = Approval<SynthesisRequest>.Confirm(server.Project, Line);
        server.Enqueue(new(Wave(), "audio/wav"));
        async Task<bool> Send()
        {
            try { await client.SynthesizeAsync(Line, approved, Token); return true; }
            catch (ProviderException e) when (e.Error == ProviderError.ApprovalRequired) { return false; }
        }
        var results = await Task.WhenAll(Task.Run(Send, Token), Task.Run(Send, Token));
        Assert.Single(results, success => success);
        Assert.Single(server.Requests);
    }

    [Theory]
    [InlineData(401, ProviderError.Unauthorized)]
    [InlineData(403, ProviderError.Forbidden)]
    [InlineData(429, ProviderError.RateLimited)]
    [InlineData(500, ProviderError.Server)]
    [InlineData(503, ProviderError.Server)]
    [InlineData(307, ProviderError.Rejected)]
    [InlineData(422, ProviderError.Rejected)]
    public async Task RejectsOnceWithoutForwardingHeadersOrEchoingErrors(int status, ProviderError error)
    {
        await using var server = new LocalProviderServer();
        using var client = server.Client();
        server.Enqueue(new(Encoding.UTF8.GetBytes(server.FakeKey), Code: status,
            ExtraHeaders: "Retry-After: 0\r\nLocation: /redirect\r\n"));
        var approved = Approval<SynthesisRequest>.Confirm(server.Project, Line);
        var failure = await Assert.ThrowsAsync<ProviderException>(() =>
            client.SynthesizeAsync(Line, approved, Token));
        Assert.Equal(error, failure.Error);
        Assert.Equal(status >= 500 ? approved.OrderId : (Guid?)null, failure.UncertainOrderId);
        Assert.DoesNotContain(server.FakeKey, failure.ToString());
        Assert.DoesNotContain(server.FakeKey, JsonSerializer.Serialize(new { failure.Error, failure.Message }));
        Assert.Null(failure.InnerException);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task DroppedConnectionDoesNotRepeatOrder()
    {
        await using var server = new LocalProviderServer();
        using var client = server.Client();
        server.Enqueue(new([], Code: 0));
        server.Enqueue(new(Wave(), "audio/wav"));
        var approval = Approval<SynthesisRequest>.Confirm(server.Project, Line);
        var failure = await Assert.ThrowsAsync<ProviderException>(() =>
            client.SynthesizeAsync(Line, approval, Token));
        Assert.Equal(ProviderError.Transport, failure.Error);
        Assert.Equal(approval.OrderId, failure.UncertainOrderId);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task EscapedCredentialDoesNotBecomeVoiceMetadata()
    {
        await using var server = new LocalProviderServer();
        using var client = server.Client();
        string escaped = $"\\u{(int)server.FakeKey[0]:x4}" + server.FakeKey[1..];
        server.Enqueue(Reply.Json($$"""
            {"voices":[{"voice_id":"v","name":"{{escaped}}"}],"has_more":false}
            """));
        var failure = await Assert.ThrowsAsync<ProviderException>(() => client.VoicesAsync(Token));
        Assert.Equal(ProviderError.InvalidResponse, failure.Error);
        Assert.DoesNotContain(server.FakeKey, failure.ToString());
    }

    [Fact]
    public async Task MissingLockedAndMalformedCredentialsNeverReachHttp()
    {
        await using var server = new LocalProviderServer();
        foreach (var key in new Func<Guid, string>[] { _ => "", _ => "invalid\r\nheader",
            _ => throw new UnauthorizedAccessException(server.FakeKey) })
        {
            using var client = server.Client(key: key);
            var failure = await Assert.ThrowsAsync<ProviderException>(() => client.QuotaAsync(Token));
            Assert.Equal(ProviderError.CredentialUnavailable, failure.Error);
            Assert.DoesNotContain(server.FakeKey, failure.ToString());
        }
        Assert.Empty(server.Requests);
    }

    [Fact]
    public void MissingOsEntryFailsClosed()
    {
        // Fresh UUID, no write, no pre-existing key required.
        var failure = Assert.Throws<ProviderException>(() => SystemCredential.Read(Guid.NewGuid()));
        Assert.Equal(ProviderError.CredentialUnavailable, failure.Error);
    }

    [Fact]
    public async Task RejectsCorruptAndReflectedDataAndRepeatedPageTokens()
    {
        await using var server = new LocalProviderServer();
        using var client = server.Client();
        server.Enqueue(Reply.Json("[{"));
        server.Enqueue(Reply.Json("{}"));
        server.Enqueue(Reply.Json("""{"voices":[],"has_more":true,"next_page_token":"same"}"""));
        server.Enqueue(Reply.Json("""{"voices":[],"has_more":true,"next_page_token":"same"}"""));
        server.Enqueue(Reply.Json("""{"previews":[{"audio_base_64":"bad!"}]}"""));
        server.Enqueue(Reply.Json(JsonSerializer.Serialize(new { name = server.FakeKey, voice_id = "id" })));
        server.Enqueue(new([1, 2, 3], "audio/wav"));
        var save = new SaveVoice("id", "name", Design.Description);
        foreach (var send in new Func<Task>[] { () => client.ModelsAsync(Token), () => client.QuotaAsync(Token),
            () => client.VoicesAsync(Token),
            () => client.DesignAsync(Design, Approval<VoiceDesign>.Confirm(server.Project, Design), Token),
            () => client.SaveAsync(save, Approval<SaveVoice>.Confirm(server.Project, save), Token),
            () => client.SynthesizeAsync(Line, Approval<SynthesisRequest>.Confirm(server.Project, Line), Token) })
        {
            var failure = await Assert.ThrowsAsync<ProviderException>(send);
            Assert.Equal(ProviderError.InvalidResponse, failure.Error);
            Assert.DoesNotContain(server.FakeKey, failure.ToString());
        }
        Assert.Equal(7, server.Requests.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAndTimeoutPreserveUncertaintyOnlyAfterDispatch(bool cancel)
    {
        await using var server = new LocalProviderServer();
        using var client = server.Client(TimeSpan.FromSeconds(cancel ? 10 : 1));
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var approval = Approval<SynthesisRequest>.Confirm(server.Project, Line);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.SynthesizeAsync(Line, approval, new CancellationToken(true)));
        Assert.Empty(server.Requests);
        var pending = client.SynthesizeAsync(Line, approval, source.Token);
        await server.Received.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        if (cancel)
        {
            await source.CancelAsync();
            var canceled = await Assert.ThrowsAsync<ProviderCanceledException>(() => pending);
            Assert.Equal(approval.OrderId, canceled.UncertainOrderId);
        }
        else
        {
            var timeout = await Assert.ThrowsAsync<ProviderException>(() => pending);
            Assert.Equal(ProviderError.Timeout, timeout.Error);
            Assert.Equal(approval.OrderId, timeout.UncertainOrderId);
        }
        await Assert.ThrowsAsync<ProviderException>(() => client.SynthesizeAsync(Line, approval, Token));
        Assert.Single(server.Requests);
    }
}
