using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Redactor.Application.Common;
using Redactor.Application.Detection;
using Redactor.Detection.Contextual;
using Redactor.Detection.Text;
using Redactor.Infrastructure.Llm;

namespace Redactor.Llm.Tests;

/// <summary>A chat client that answers from a script: each call takes the next step, or repeats the last.</summary>
internal sealed class ScriptedChatClient(params Func<IReadOnlyList<ChatMessage>, string>[] steps) : IChatClient
{
    private readonly List<IReadOnlyList<ChatMessage>> calls = [];

    public IReadOnlyList<IReadOnlyList<ChatMessage>> Calls => calls;

    public List<ChatOptions?> Options { get; } = [];

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var list = messages.ToList();
        calls.Add(list);
        Options.Add(options);
        var step = steps[Math.Min(calls.Count - 1, steps.Length - 1)];
        var reply = step(list);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 10 },
        });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata("scripted", null, "script-1") : null;

    public void Dispose()
    {
    }

    public static string Chunk(IReadOnlyList<ChatMessage> messages) =>
        messages.Select(m => ContextualPrompt.ChunkTextOf(m.Text)).First(t => t is not null)!;

    public static string Reply(params (string Category, string Text)[] findings) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            findings = findings.Select(f => new Dictionary<string, object?>
            {
                ["category"] = f.Category,
                ["text"] = f.Text,
                ["context_before"] = null,
                ["whose"] = "private",
                ["reason"] = "A private person.",
                ["confidence"] = 0.9,
            }),
        });
}

internal sealed class MemoryCache : ILlmCache
{
    public Dictionary<string, string> Entries { get; } = [];

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(Entries.GetValueOrDefault(key));

    public Task SetAsync(string key, string reply, int inputTokens, int outputTokens, CancellationToken cancellationToken = default)
    {
        Entries.TryAdd(key, reply);
        return Task.CompletedTask;
    }
}

internal sealed class MemoryBudget(long limit = long.MaxValue) : ILlmBudget
{
    public long Used { get; private set; }

    public Task<bool> TryReserveAsync(int tokens, CancellationToken cancellationToken = default)
    {
        if (Used + tokens > limit)
        {
            return Task.FromResult(false);
        }

        Used += tokens;
        return Task.FromResult(true);
    }

    public Task SettleAsync(int reserved, int used, CancellationToken cancellationToken = default)
    {
        Used += used - reserved;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<LlmUsageDto>> RecentAsync(int days, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LlmUsageDto>>([]);
}

internal sealed class TestClock : IAgencyClock
{
    public DateTime UtcNow => new(2027, 1, 20, 17, 0, 0, DateTimeKind.Utc);

    public DateOnly Today => new(2027, 1, 20);
}

internal static class Docs
{
    /// <summary>Pages of lines down the left margin: letters 6 pt wide, lines 12 pt apart.</summary>
    public static CanonicalText Pages(params string[][] pages) =>
        CanonicalTextBuilder.Build(pages.Select((lines, p) => new SourcePage(
            p + 1,
            612,
            792,
            0,
            lines.Select((text, i) => Line(text, 760 - (i * 12))).ToList())));

    public static ContextualDetectionRequest Request(CanonicalText text, Func<CancellationToken, Task>? beforeEachChunk = null) =>
        new(1, text, PageFurniture.BodyView(new TextLayout(text)), beforeEachChunk);

    public static ChatContextualDetector Detector(IChatClient chat, ILlmCache? cache = null, ILlmBudget? budget = null, Action<LlmOptions>? configure = null)
    {
        var options = new LlmOptions { Provider = LlmProvider.Fake, Model = "test-model" };
        configure?.Invoke(options);
        return new ChatContextualDetector(chat, cache ?? new MemoryCache(), budget ?? new MemoryBudget(), new TestClock(), Microsoft.Extensions.Options.Options.Create(options), NullLogger<ChatContextualDetector>.Instance);
    }

    private static SourceLine Line(string text, double y)
    {
        var words = new List<SourceWord>();
        var offset = 0;
        foreach (var word in text.Split(' '))
        {
            if (word.Length > 0)
            {
                var start = 72 + (offset * 6.0);
                words.Add(new SourceWord(word.Select((c, i) =>
                    new SourceLetter(c.ToString(), new BoundingBox(start + (i * 6), y, start + ((i + 1) * 6), y + 10))).ToList()));
            }

            offset += word.Length + 1;
        }

        return new SourceLine(words);
    }
}
