using Microsoft.Extensions.AI;
using Polly.Timeout;
using Redactor.Application.Detection;
using Redactor.Detection;
using Redactor.Detection.Contextual;
using Redactor.Infrastructure.Llm;
using static Redactor.Llm.Tests.ScriptedChatClient;

namespace Redactor.Llm.Tests;

public sealed class ContextualDetectorTests
{
    private static readonly string[] Complaint = ["Complainant: Dana Whitfield", "She reports asthma from the dust", "Inspector Lee visited on Monday"];

    /// <summary>Three pages of about 150 characters: each is its own chunk at 60 tokens (240 characters).</summary>
    private static readonly string[][] ThreePages =
    [
        ["Complainant Dana Whitfield called the office today", "about the fence on Elm Street near the corner lot", "and asked for the inspection report from last year"],
        ["The tenant Marco Ruiz agreed with the description", "given by the neighbor about the condition of it", "and said the gate had been broken since the spring"],
        ["Witness Priya Shah confirmed the account given by", "the others and added that the lights were out too", "on the evening when the inspector came to the site"],
    ];

    private static void SmallChunks(LlmOptions o)
    {
        o.ChunkTokens = 60;
        o.OverlapTokens = 0;
    }

    [Fact]
    public async Task Findings_are_located_and_the_run_is_complete()
    {
        var text = Docs.Pages(Complaint);
        var chat = new ScriptedChatClient(_ => Reply((Categories.PersonName, "Dana Whitfield"), (Categories.Medical, "asthma")));

        var result = await Docs.Detector(chat).DetectAsync(Docs.Request(text));

        result.Incomplete.ShouldBeFalse();
        result.Provider.ShouldBe("scripted");
        result.Model.ShouldBe("test-model");
        result.PromptVersion.ShouldBe(ContextualPrompt.Version);
        result.Spans.Select(s => text.Slice(s.Start, s.End)).ShouldBe(["Dana Whitfield", "asthma"]);
        result.InputTokens.ShouldBe(100);
        result.OutputTokens.ShouldBe(10);
        result.Chunks.Single().Status.ShouldBe(ChunkStatus.Succeeded);
    }

    [Fact]
    public async Task The_call_asks_for_structured_output_at_temperature_zero()
    {
        var chat = new ScriptedChatClient(_ => Reply());

        await Docs.Detector(chat).DetectAsync(Docs.Request(Docs.Pages(Complaint)));

        var options = chat.Options.Single()!;
        options.Temperature.ShouldBe(0);
        options.ModelId.ShouldBe("test-model");
        options.ResponseFormat.ShouldBeOfType<ChatResponseFormatJson>().SchemaName.ShouldBe(ContextualPrompt.SchemaName);
        chat.Calls.Single()[0].Role.ShouldBe(ChatRole.System);
    }

    [Fact]
    public async Task A_malformed_reply_gets_one_repair_that_names_the_problem_without_quoting_the_document()
    {
        var text = Docs.Pages(Complaint);
        var chat = new ScriptedChatClient(
            _ => "Here you go: Dana Whitfield",
            _ => Reply((Categories.PersonName, "Dana Whitfield")));

        var result = await Docs.Detector(chat).DetectAsync(Docs.Request(text));

        result.Incomplete.ShouldBeFalse();
        result.Chunks.Single().Repaired.ShouldBeTrue();
        result.Spans.Count.ShouldBe(1);
        result.InputTokens.ShouldBe(200);
        var repair = chat.Calls[1];
        repair.Count.ShouldBe(4);
        repair[2].Role.ShouldBe(ChatRole.Assistant);
        repair[3].Text.ShouldContain("not valid JSON");
        repair[3].Text.ShouldNotContain("Whitfield");
    }

    [Fact]
    public async Task A_schema_violation_is_repaired_too()
    {
        var chat = new ScriptedChatClient(
            _ => """{"findings": [{"category": "NICKNAME", "text": "Dana", "context_before": null, "whose": "private", "reason": "x", "confidence": 0.5}]}""",
            _ => Reply((Categories.PersonName, "Dana Whitfield")));

        var result = await Docs.Detector(chat).DetectAsync(Docs.Request(Docs.Pages(Complaint)));

        chat.Calls[1][3].Text.ShouldContain("enum");
        result.Spans.Single().Category.ShouldBe(Categories.PersonName);
    }

    [Fact]
    public async Task A_reply_still_malformed_after_the_repair_fails_its_chunk_and_flags_its_pages()
    {
        var chat = new ScriptedChatClient(
            m => Chunk(m).Contains("Marco", StringComparison.Ordinal) ? "{not json" : Reply((Categories.PersonName, "Dana Whitfield")));

        var result = await Docs.Detector(chat, configure: SmallChunks).DetectAsync(Docs.Request(Docs.Pages(ThreePages)));

        result.Chunks.Count.ShouldBe(3);
        result.Chunks.Select(c => c.Status).ShouldBe([ChunkStatus.Succeeded, ChunkStatus.Malformed, ChunkStatus.Succeeded]);
        result.Chunks[1].Repaired.ShouldBeTrue();
        result.Incomplete.ShouldBeTrue();
        result.FailedPages.ShouldBe([2]);
        result.Spans.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Hallucinated_values_are_counted_as_unlocatable_and_never_become_suggestions()
    {
        var chat = new ScriptedChatClient(_ => Reply((Categories.PersonName, "Jordan Mitchell"), (Categories.PersonName, "Dana Whitfield")));

        var result = await Docs.Detector(chat).DetectAsync(Docs.Request(Docs.Pages(Complaint)));

        result.Unlocatable.ShouldBe(1);
        result.UnlocatablePages.ShouldBe([1]);
        result.Spans.Count.ShouldBe(1);
        result.Incomplete.ShouldBeFalse();
    }

    [Fact]
    public async Task A_timeout_fails_only_its_chunk_and_records_the_exception_type()
    {
        var chat = new ThrowingChatClient(chunk => chunk.Contains("Priya", StringComparison.Ordinal) ? new TimeoutRejectedException() : null);

        var result = await Docs.Detector(chat, configure: SmallChunks).DetectAsync(Docs.Request(Docs.Pages(ThreePages)));

        result.Chunks.Select(c => c.Status).ShouldBe([ChunkStatus.Succeeded, ChunkStatus.Succeeded, ChunkStatus.CallFailed]);
        result.Chunks[2].Error.ShouldBe(nameof(TimeoutRejectedException));
        result.FailedPages.ShouldBe([3]);
    }

    [Fact]
    public async Task An_http_failure_such_as_too_many_requests_after_retries_fails_the_chunk()
    {
        var chat = new ThrowingChatClient(_ => new HttpRequestException("429", null, System.Net.HttpStatusCode.TooManyRequests));

        var result = await Docs.Detector(chat).DetectAsync(Docs.Request(Docs.Pages(Complaint)));

        result.Chunks.Single().Status.ShouldBe(ChunkStatus.CallFailed);
        result.Chunks.Single().Error.ShouldBe(nameof(HttpRequestException));
        result.Spans.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cancellation_by_the_caller_is_not_reported_as_a_failed_chunk()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            Docs.Detector(new ScriptedChatClient(_ => Reply())).DetectAsync(Docs.Request(Docs.Pages(Complaint)), cancel.Token));
    }

    [Fact]
    public async Task A_cached_reply_is_used_without_a_call_or_tokens()
    {
        var cache = new MemoryCache();
        var text = Docs.Pages(Complaint);
        var first = new ScriptedChatClient(_ => Reply((Categories.PersonName, "Dana Whitfield")));
        await Docs.Detector(first, cache).DetectAsync(Docs.Request(text));

        var second = new ScriptedChatClient(_ => throw new InvalidOperationException("should not be called"));
        var result = await Docs.Detector(second, cache).DetectAsync(Docs.Request(text));

        second.Calls.ShouldBeEmpty();
        result.CachedChunks.ShouldBe(1);
        result.InputTokens.ShouldBe(0);
        result.Spans.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Malformed_replies_are_not_cached_and_the_cache_can_be_turned_off()
    {
        var cache = new MemoryCache();
        await Docs.Detector(new ScriptedChatClient(_ => "nope"), cache).DetectAsync(Docs.Request(Docs.Pages(Complaint)));
        cache.Entries.ShouldBeEmpty();

        await Docs.Detector(new ScriptedChatClient(_ => Reply()), cache, configure: o => o.CacheEnabled = false).DetectAsync(Docs.Request(Docs.Pages(Complaint)));
        cache.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void The_cache_key_changes_with_the_model_provider_and_text()
    {
        var key = ChatContextualDetector.CacheKey("ollama", "m1", "text");

        key.Length.ShouldBe(64);
        ChatContextualDetector.CacheKey("ollama", "m2", "text").ShouldNotBe(key);
        ChatContextualDetector.CacheKey("fake", "m1", "text").ShouldNotBe(key);
        ChatContextualDetector.CacheKey("ollama", "m1", "text!").ShouldNotBe(key);
        ChatContextualDetector.CacheKey("ollama", "m1", "text").ShouldBe(key);
    }

    [Fact]
    public async Task Chunks_over_the_daily_budget_are_not_sent_and_flag_the_document()
    {
        var chat = new ScriptedChatClient(_ => Reply());
        var budget = new MemoryBudget(limit: 10);

        var result = await Docs.Detector(chat, budget: budget, configure: SmallChunks).DetectAsync(Docs.Request(Docs.Pages(ThreePages)));

        chat.Calls.ShouldBeEmpty();
        result.Chunks.ShouldAllBe(c => c.Status == ChunkStatus.OverBudget);
        result.FailedPages.ShouldBe([1, 2, 3]);
        budget.Used.ShouldBe(0);
    }

    [Fact]
    public async Task The_document_cap_stops_later_chunks_and_the_budget_is_settled_to_actual_use()
    {
        var chat = new ScriptedChatClient(_ => Reply());
        var budget = new MemoryBudget();
        var detector = Docs.Detector(chat, budget: budget, configure: o =>
        {
            SmallChunks(o);
            o.MaxOutputTokens = 100;

            // Room for the reservation of the first chunk only: the prompt is about 1,000 tokens.
            o.MaxTokensPerDocument = ChatContextualDetector.EstimateInputTokens(new TextChunk(0, "x", default, 1, 1, 1)) + 200;
        });

        var result = await detector.DetectAsync(Docs.Request(Docs.Pages(ThreePages)));

        result.Chunks.Select(c => c.Status).ShouldBe([ChunkStatus.Succeeded, ChunkStatus.OverBudget, ChunkStatus.OverBudget]);
        budget.Used.ShouldBe(110);
    }

    [Fact]
    public async Task The_callback_runs_before_each_call_so_the_job_lease_can_be_renewed()
    {
        var calls = 0;
        var result = await Docs.Detector(new ScriptedChatClient(_ => Reply()), configure: SmallChunks)
            .DetectAsync(Docs.Request(Docs.Pages(ThreePages), _ =>
            {
                calls++;
                return Task.CompletedTask;
            }));

        calls.ShouldBe(result.Chunks.Count);
    }

    [Fact]
    public async Task A_value_seen_in_two_overlapping_chunks_is_suggested_once()
    {
        // The last line of page 2 is repeated at the start of the chunk for page 3.
        const string Value = "the gate had been broken";
        var chat = new ScriptedChatClient(m => Chunk(m).Contains(Value, StringComparison.Ordinal) ? Reply((Categories.Medical, Value)) : Reply());

        var result = await Docs.Detector(chat, configure: o =>
        {
            o.ChunkTokens = 60;
            o.OverlapTokens = 20;
        }).DetectAsync(Docs.Request(Docs.Pages(ThreePages)));

        result.Chunks.Count(c => c.Findings > 0).ShouldBe(2);
        result.Spans.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_fixture_provider_answers_with_the_listed_values_it_sees_one_per_occurrence()
    {
        var text = Docs.Pages(["Dana Whitfield called.", "Later Dana Whitfield wrote. Danae is someone else."]);
        var fixture = new FixtureChatClient([new ContextualFinding(Categories.PersonName, "Dana Whitfield", null, "A resident.", 0.8), new ContextualFinding(Categories.PersonName, "Dana", null, "A resident.", 0.8)]);

        var result = await Docs.Detector(fixture).DetectAsync(Docs.Request(text));

        result.Provider.ShouldBe(FixtureChatClient.ProviderName);
        result.Spans.Select(s => text.Slice(s.Start, s.End)).ShouldBe(["Dana Whitfield", "Dana Whitfield"]);
        result.Spans[1].Start.ShouldBe(text.Text.LastIndexOf("Dana Whitfield", StringComparison.Ordinal));
        result.Unlocatable.ShouldBe(0);
    }

    private sealed class ThrowingChatClient(Func<string, Exception?> fail) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            if (fail(Chunk(list)) is { } error)
            {
                throw error;
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply())));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

public sealed class FixtureProviderTests
{
    [Fact]
    public async Task A_chunk_holding_a_fail_marker_fails_as_if_the_provider_were_down()
    {
        var fixture = new FixtureChatClient([new ContextualFinding(Categories.PersonName, "Dana Whitfield", null, "A resident.", 0.8)], ["levetiracetam"]);

        var failed = await Docs.Detector(fixture).DetectAsync(Docs.Request(Docs.Pages(["Dana Whitfield takes levetiracetam."])));
        var fine = await Docs.Detector(fixture).DetectAsync(Docs.Request(Docs.Pages(["Dana Whitfield called."])));

        failed.Chunks.Single().Status.ShouldBe(ChunkStatus.CallFailed);
        failed.Chunks.Single().Error.ShouldBe(nameof(HttpRequestException));
        fine.Spans.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_committed_fixture_loads()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Redactor.slnx")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        foreach (var path in new[] { "data/llm/fake-findings.json", "tests/Redactor.Web.E2E/fixtures/fake-findings.json" })
        {
            var client = FixtureChatClient.FromFile(Path.Combine(root, path));
            var result = await Docs.Detector(client).DetectAsync(Docs.Request(Docs.Pages(["Maria Adeyemi has type 2 diabetes."])));
            result.Spans.Count.ShouldBeGreaterThan(0, path);
        }
    }
}

public sealed class FixtureModelNameTests
{
    [Fact]
    public void The_model_name_changes_with_the_fixture_so_cached_replies_are_not_reused()
    {
        var a = new FixtureChatClient([new ContextualFinding(Categories.PersonName, "Dana Whitfield", null, "x", 0.8)]);
        var same = new FixtureChatClient([new ContextualFinding(Categories.PersonName, "Dana Whitfield", null, "x", 0.8)]);
        var other = new FixtureChatClient([new ContextualFinding(Categories.PersonName, "Dana Whitfield", null, "y", 0.8)]);

        a.Model.ShouldStartWith(FixtureChatClient.ModelPrefix);
        a.Model.Length.ShouldBe(FixtureChatClient.ModelPrefix.Length + 8);
        same.Model.ShouldBe(a.Model);
        other.Model.ShouldNotBe(a.Model);
    }
}
