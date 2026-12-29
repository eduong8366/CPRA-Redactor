using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Redactor.Detection;
using Redactor.Detection.Contextual;
using Redactor.Detection.Text;

namespace Redactor.Infrastructure.Llm;

/// <summary>
/// The Fake provider: answers each chunk with the fixture's findings whose value appears in the chunk, one per
/// occurrence, with the words before it as context, as a model is asked to. Deterministic and free, for tests
/// and offline demos. It finds exactly what the fixture lists, so it measures nothing about a real model.
/// </summary>
public sealed class FixtureChatClient : IChatClient
{
    public const string ProviderName = "fake";
    public const string ModelName = "fixture";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly IReadOnlyList<Entry> entries;
    private readonly ChatClientMetadata metadata = new(ProviderName, null, ModelName);

    public FixtureChatClient(IEnumerable<ContextualFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        entries = findings
            .Where(f => Categories.IsKnown(f.Category))
            .Select(f => new Entry(f, SpanLocator.Normalize(f.Text)))
            .Where(e => e.Value.Length > 0)
            .ToList();
    }

    /// <summary>Reads a fixture: <c>{"findings": [{"category", "text", "reason", "confidence"}]}</c>.</summary>
    public static FixtureChatClient FromFile(string path)
    {
        using var stream = File.OpenRead(path);
        var file = JsonSerializer.Deserialize<FixtureFile>(stream, Json) ?? new FixtureFile([]);
        return new FixtureChatClient(file.Findings.Select(f => new ContextualFinding(f.Category, f.Text, null, f.Reason ?? string.Empty, f.Confidence ?? 0.85)));
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        cancellationToken.ThrowIfCancellationRequested();
        var list = messages.ToList();
        var chunk = list.Where(m => m.Role == ChatRole.User).Select(m => ContextualPrompt.ChunkTextOf(m.Text)).FirstOrDefault(t => t is not null) ?? string.Empty;
        var reply = JsonSerializer.Serialize(new { findings = Answer(SpanLocator.Normalize(chunk)) }, Json);

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, reply))
        {
            ModelId = ModelName,
            Usage = new UsageDetails
            {
                InputTokenCount = (list.Sum(m => m.Text.Length) + 3) / 4,
                OutputTokenCount = (reply.Length + 3) / 4,
            },
        };
        return Task.FromResult(response);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The AI detector does not stream.");

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(metadata) ? metadata
            : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
            : null;
    }

    public void Dispose()
    {
    }

    private List<ReplyFinding> Answer(string chunk)
    {
        var found = new List<(int At, ReplyFinding Finding)>();
        foreach (var entry in entries)
        {
            for (var at = chunk.IndexOf(entry.Value, StringComparison.Ordinal); at >= 0; at = chunk.IndexOf(entry.Value, at + 1, StringComparison.Ordinal))
            {
                if (OnWordBoundaries(chunk, at, entry.Value.Length))
                {
                    found.Add((at, new ReplyFinding(entry.Finding.Category, entry.Value, WordsBefore(chunk, at, 5), entry.Finding.Reason, entry.Finding.Confidence)));
                }
            }
        }

        return found.OrderBy(f => f.At).Select(f => f.Finding).ToList();
    }

    private static bool OnWordBoundaries(string text, int start, int length)
    {
        var end = start + length;
        return (start == 0 || !char.IsLetterOrDigit(text[start - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]));
    }

    private static string? WordsBefore(string text, int at, int count)
    {
        var words = text[..at].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? null : string.Join(' ', words.Skip(Math.Max(0, words.Length - count)));
    }

    private sealed record Entry(ContextualFinding Finding, string Value);

    private sealed record FixtureFile(IReadOnlyList<FixtureFinding> Findings);

    private sealed record FixtureFinding(string Category, string Text, string? Reason, double? Confidence);

    private sealed record ReplyFinding(
        string Category,
        string Text,
        [property: JsonPropertyName("context_before")] string? ContextBefore,
        string Reason,
        double Confidence);
}
