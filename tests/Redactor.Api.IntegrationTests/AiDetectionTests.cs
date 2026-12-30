using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Redactor.Api.IntegrationTests.Infrastructure;
using Redactor.Detection.Contextual;
using Redactor.Domain.Suggestions;
using Redactor.Infrastructure.Llm;
using Redactor.Infrastructure.Persistence;
using Redactor.Tests.Shared;
using static Redactor.Api.IntegrationTests.DocumentTests;

namespace Redactor.Api.IntegrationTests;

/// <summary>
/// The API with the Fake AI provider. Its chat client answers from a fixture unless a test makes the chunk
/// holding a marker word fail or return a value that is not in the text.
/// </summary>
public sealed class AiApiFactory : ApiFactory
{
    public const string FailMarker = "Zanzibar";
    public const string HallucinateMarker = "Quixote";

    protected override string DatabasePrefix => "RedactorAiTests";

    public string FixturePath { get; } = Path.Combine(Path.GetTempPath(), $"redactor-fixture-{Guid.NewGuid():N}.json");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        File.WriteAllText(FixturePath, """
            {"findings": [
              {"category": "PERSON_NAME", "text": "Dana Whitfield", "reason": "A private resident who complained.", "confidence": 0.9},
              {"category": "MEDICAL", "text": "severe asthma", "reason": "A health condition.", "confidence": 0.8},
              {"category": "PHONE", "text": "916-555-0123", "reason": "A resident's own number.", "confidence": 0.7}
            ]}
            """);
        base.ConfigureWebHost(builder);
        builder.UseSetting("Llm:Provider", "Fake");
        builder.UseSetting("Llm:Fake:FixturePath", FixturePath);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IChatClient>();
            services.AddSingleton<IChatClient>(new MarkerChatClient(FixtureChatClient.FromFile(FixturePath)));
            File.Delete(FixturePath);
        });
    }

    /// <summary>The fixture provider, except for chunks holding a marker word.</summary>
    private sealed class MarkerChatClient(IChatClient inner) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            var chunk = list.Select(m => ContextualPrompt.ChunkTextOf(m.Text)).FirstOrDefault(t => t is not null) ?? string.Empty;
            if (chunk.Contains(FailMarker, StringComparison.Ordinal))
            {
                throw new HttpRequestException("Service unavailable", null, HttpStatusCode.ServiceUnavailable);
            }

            if (chunk.Contains(HallucinateMarker, StringComparison.Ordinal))
            {
                const string Reply = """{"findings": [{"category": "PERSON_NAME", "text": "Jordan Mitchell", "context_before": null, "whose": "private", "reason": "A resident.", "confidence": 0.9}]}""";
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply)));
            }

            return inner.GetResponseAsync(list, options, cancellationToken);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            inner.GetStreamingResponseAsync(messages, options, cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) => inner.GetService(serviceType, serviceKey);

        public void Dispose() => inner.Dispose();
    }
}

public sealed class AiDetectionTests(AiApiFactory factory) : IClassFixture<AiApiFactory>
{
    /// <summary>A complaint with its own reference, so no other test has cached its replies.</summary>
    private static byte[] Complaint() => TestPdfs.Text(
        [$"Complaint {Guid.NewGuid():N} received at the counter", "Complainant: Dana Whitfield, phone 916-555-0123", "She reports severe asthma from the dust."],
        ["Inspector Lee will visit the site.", "Nothing else to note on this page."]);

    private static async Task<(int DocumentId, SuggestionListResponse List, string Text)> ProcessAsync(TestApiClient client, byte[] pdf)
    {
        var requestId = await CreateRequestAsync(client);
        var document = await UploadAsync(client, requestId, pdf);
        await WaitForStatusAsync(client, document.Id, "ReadyForReview");
        var list = await client.GetJsonAsync<SuggestionListResponse>($"/api/v1/documents/{document.Id}/suggestions");
        var text = (await client.GetJsonAsync<DocumentTextResponse>($"/api/v1/documents/{document.Id}/text")).Text;
        return (document.Id, list, text);
    }

    private static async Task DecideAllAsync(TestApiClient client, SuggestionListResponse list)
    {
        foreach (var s in list.Suggestions)
        {
            (await client.PatchAsync($"/api/v1/suggestions/{s.Id}", new { status = "Accepted", rowVersion = s.RowVersion })).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Rule_and_ai_suggestions_appear_together_with_reasons_and_confidence()
    {
        using var client = await factory.CreateStaffClientAsync();

        var (_, list, text) = await ProcessAsync(client, Complaint());

        list.Runs.Select(r => (r.Kind, r.Version)).ShouldBe([("Rules", "rules-1"), ("Llm", ContextualPrompt.Version)]);
        list.Suggestions.Select(s => (s.Source, s.Category, text[s.CharStart..s.CharEnd])).ShouldBe(
        [
            ("Llm", "PERSON_NAME", "Dana Whitfield"),
            ("Rule", "PHONE", "916-555-0123"),
            ("Llm", "MEDICAL", "severe asthma"),
        ]);

        var name = list.Suggestions[0];
        name.DetectorId.ShouldBe(ContextualPrompt.DetectorId);
        name.Reason.ShouldBe("AI: A private resident who complained.");
        name.Confidence.ShouldBe(0.9);
        name.Regions.ShouldNotBeEmpty();

        // Found by both: one suggestion that keeps both detector ids.
        list.Suggestions[1].DetectorId.ShouldBe("rule:phone+" + ContextualPrompt.DetectorId);

        var ai = list.Ai.ShouldNotBeNull();
        ai.Provider.ShouldBe("fake");
        ai.Model.ShouldStartWith(FixtureChatClient.ModelPrefix);
        ai.PromptVersion.ShouldBe(ContextualPrompt.Version);
        ai.SuggestionCount.ShouldBe(2);
        ai.Incomplete.ShouldBeFalse();
        ai.NeedsAcknowledgement.ShouldBeFalse();
        ai.FailedPages.ShouldBeEmpty();
        ai.InputTokens.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Ai_detection_is_audited_with_counts_and_tokens_but_no_values()
    {
        using var client = await factory.CreateStaffClientAsync();
        var (documentId, _, _) = await ProcessAsync(client, Complaint());

        using var supervisor = await factory.CreateSupervisorClientAsync();
        var events = (await supervisor.GetJsonAsync<PagedResponse<AuditEventResponse>>($"/api/v1/audit?documentId={documentId}")).Items;

        var detect = events.Single(e => e.Action == "document.detect" && e.DetailsJson.Contains("\"kind\":\"Llm\"", StringComparison.Ordinal));
        detect.ActorRole.ShouldBe("System");
        detect.DetailsJson.ShouldContain("\"provider\":\"fake\"");
        detect.DetailsJson.ShouldContain("\"suggestionCount\":2");
        detect.DetailsJson.ShouldContain("\"alsoFoundByRules\":1");
        detect.DetailsJson.ShouldContain("\"inputTokens\":");
        detect.DetailsJson.ShouldNotContain("Whitfield");
        detect.DetailsJson.ShouldNotContain("asthma");
        detect.DetailsJson.ShouldNotContain("0123");
    }

    [Fact]
    public async Task Pages_the_ai_missed_block_submission_until_a_reviewer_confirms_reading_them()
    {
        using var client = await factory.CreateStaffClientAsync();
        var pdf = TestPdfs.Text(
            ["Complainant: Dana Whitfield called today.", "She asked about the fence."],
            [$"The {AiApiFactory.FailMarker} file is attached.", "It has no other details."]);

        // Small documents are one chunk: the marker makes the whole run fail.
        var (documentId, list, _) = await ProcessAsync(client, pdf);

        var document = await client.GetJsonAsync<DocumentResponse>($"/api/v1/documents/{documentId}");
        document.AiIncomplete.ShouldBeTrue();
        var ai = list.Ai.ShouldNotBeNull();
        ai.Incomplete.ShouldBeTrue();
        ai.NeedsAcknowledgement.ShouldBeTrue();
        ai.FailedPages.ShouldBe([1, 2]);
        ai.FailureReasons.ShouldBe(["NoAnswer"]);
        list.Suggestions.ShouldAllBe(s => s.Source == "Rule");

        await DecideAllAsync(client, list);
        var workflow = await client.GetJsonAsync<WorkflowResponse>($"/api/v1/documents/{documentId}/workflow");
        workflow.NeedsAiAcknowledgement.ShouldBeTrue();
        workflow.CanSubmit.ShouldBeFalse();
        var refused = await client.PostAsync($"/api/v1/documents/{documentId}/submit");
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await refused.Content.ReadAsStringAsync()).ShouldContain("AI detection did not check every page");

        var confirmed = await client.PostAsync($"/api/v1/documents/{documentId}/ai-incomplete/acknowledge");
        confirmed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var acknowledged = JsonSerializer.Deserialize<AiDetectionResponse>(await confirmed.Content.ReadAsStringAsync(), TestApiClient.Json)!;
        acknowledged.NeedsAcknowledgement.ShouldBeFalse();
        acknowledged.AcknowledgedByUserName.ShouldNotBeNullOrEmpty();
        acknowledged.AcknowledgedAtUtc.ShouldNotBeNull();

        (await client.PostAsync($"/api/v1/documents/{documentId}/submit")).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var supervisor = await factory.CreateSupervisorClientAsync();
        var events = (await supervisor.GetJsonAsync<PagedResponse<AuditEventResponse>>($"/api/v1/audit?documentId={documentId}")).Items;
        var audit = events.Single(e => e.Action == "document.acknowledge_ai_incomplete");
        audit.DetailsJson.ShouldContain("\"failedPages\":[1,2]");
        events.Single(e => e.Action == "document.detect" && e.DetailsJson.Contains("Llm", StringComparison.Ordinal))
            .DetailsJson.ShouldContain("\"failureReasons\":[\"NoAnswer\"]");
    }

    [Fact]
    public async Task A_complete_run_has_nothing_to_confirm()
    {
        using var client = await factory.CreateStaffClientAsync();
        var (documentId, _, _) = await ProcessAsync(client, Complaint());

        (await client.PostAsync($"/api/v1/documents/{documentId}/ai-incomplete/acknowledge")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await client.PostAsync("/api/v1/documents/999999/ai-incomplete/acknowledge")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_value_the_model_made_up_is_reported_as_unlocatable_and_not_suggested()
    {
        using var client = await factory.CreateStaffClientAsync();
        var pdf = TestPdfs.Text([$"Memo about the {AiApiFactory.HallucinateMarker} account.", "Dana Whitfield is not named by the model here."]);

        var (_, list, _) = await ProcessAsync(client, pdf);

        var ai = list.Ai.ShouldNotBeNull();
        ai.UnlocatableCount.ShouldBe(1);
        ai.UnlocatablePages.ShouldBe([1]);
        ai.Incomplete.ShouldBeFalse();
        list.Suggestions.ShouldNotContain(s => s.Source == "Llm");
    }

    [Fact]
    public async Task Processing_the_same_document_again_reuses_the_cached_replies()
    {
        using var client = await factory.CreateStaffClientAsync();
        var (documentId, _, _) = await ProcessAsync(client, Complaint());

        (await client.PostAsync($"/api/v1/documents/{documentId}/reprocess")).StatusCode.ShouldBe(HttpStatusCode.OK);
        await WaitForStatusAsync(client, documentId, "ReadyForReview");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RedactorDbContext>();
        var run = await db.DetectionRuns.SingleAsync(r => r.DocumentId == documentId && r.Kind == DetectionRunKind.Llm);
        run.CachedChunks.ShouldBe(run.ChunkCount);
        run.InputTokens.ShouldBe(0);
        (await db.LlmCacheEntries.CountAsync()).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Staff_can_see_whether_a_model_or_sample_answers_are_in_use()
    {
        using var staff = await factory.CreateStaffClientAsync();

        var status = await staff.GetJsonAsync<AiStatusResponse>("/api/v1/llm/status");

        status.Provider.ShouldBe("Fake");
        status.Availability.ShouldBe("SampleAnswers");
    }

    [Fact]
    public async Task Supervisors_see_token_use_against_the_daily_budget()
    {
        using var staff = await factory.CreateStaffClientAsync();
        await ProcessAsync(staff, Complaint());

        (await staff.GetAsync("/api/v1/llm/usage")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using var supervisor = await factory.CreateSupervisorClientAsync();
        var usage = await supervisor.GetJsonAsync<LlmUsageResponse>("/api/v1/llm/usage");
        usage.Provider.ShouldBe("Fake");
        usage.DailyTokenBudget.ShouldBeGreaterThan(0);
        var today = usage.Recent.ShouldHaveSingleItem();
        today.Day.ShouldBe(ApiFactory.Today);
        today.Tokens.ShouldBeGreaterThan(0);
        today.Calls.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Old_cached_replies_are_purged_with_expired_documents()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RedactorDbContext>();
            db.LlmCacheEntries.Add(new LlmCacheEntry { Key = new string('f', 64), Reply = "{}", CreatedAtUtc = DateTime.UtcNow.AddDays(-30) });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<Redactor.Infrastructure.Documents.DocumentService>().PurgeExpiredAsync();
        }

        using var check = factory.Services.CreateScope();
        (await check.ServiceProvider.GetRequiredService<RedactorDbContext>().LlmCacheEntries.AnyAsync(e => e.Key == new string('f', 64))).ShouldBeFalse();
    }
}
