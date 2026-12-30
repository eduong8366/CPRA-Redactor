using System.Security.Cryptography;
using System.Text;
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
    /// <summary>The model name starts with this; a hash of the fixture follows, so an edited fixture is not answered from the cache.</summary>
    public const string ModelPrefix = "fixture-";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly IReadOnlyList<Entry> entries;
    private readonly IReadOnlyList<string> failMarkers;
    private readonly ChatClientMetadata metadata;

    /// <param name="failWhenChunkContains">
    /// Words that make a chunk fail as if the provider were down (503), so the AI-incomplete path can be shown
    /// and tested without a real outage.
    /// </param>
    public FixtureChatClient(IEnumerable<ContextualFinding> findings, IEnumerable<string>? failWhenChunkContains = null)
    {
        ArgumentNullException.ThrowIfNull(findings);
        failMarkers = (failWhenChunkContains ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).ToList();
        entries = findings
            .Where(f => Categories.IsKnown(f.Category))
            .Select(f => new Entry(f, SpanLocator.Normalize(f.Text)))
            .Where(e => e.Value.Length > 0)
            .ToList();
        var content = string.Join("\n", entries.Select(e => FormattableString.Invariant($"{e.Finding.Category}|{e.Finding.Text}|{e.Finding.Reason}|{e.Finding.Confidence}")).Concat(failMarkers));
        Model = ModelPrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)))[..8];
        metadata = new ChatClientMetadata(ProviderName, null, Model);
    }

    /// <summary>The model name reported and recorded on runs: <see cref="ModelPrefix"/> and a hash of the fixture.</summary>
    public string Model { get; }

    /// <summary>Reads a fixture: <c>{"findings": [{"category", "text", "reason", "confidence"}], "fail_when_chunk_contains": ["..."]}</c>.</summary>
    public static FixtureChatClient FromFile(string path)
    {
        using var stream = File.OpenRead(path);
        var file = JsonSerializer.Deserialize<FixtureFile>(stream, Json) ?? new FixtureFile([], null);
        return new FixtureChatClient(
            file.Findings.Select(f => new ContextualFinding(f.Category, f.Text, null, f.Reason ?? string.Empty, f.Confidence ?? 0.85)),
            file.FailWhenChunkContains);
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        cancellationToken.ThrowIfCancellationRequested();
        var list = messages.ToList();
        var chunk = list.Where(m => m.Role == ChatRole.User).Select(m => ContextualPrompt.ChunkTextOf(m.Text)).FirstOrDefault(t => t is not null) ?? string.Empty;
        if (failMarkers.Any(m => chunk.Contains(m, StringComparison.Ordinal)))
        {
            throw new HttpRequestException("The fixture simulates an unavailable provider.", null, System.Net.HttpStatusCode.ServiceUnavailable);
        }

        var reply = JsonSerializer.Serialize(new { findings = Answer(SpanLocator.Normalize(chunk)) }, Json);

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, reply))
        {
            ModelId = Model,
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
                    found.Add((at, new ReplyFinding(entry.Finding.Category, entry.Value, WordsBefore(chunk, at, 5), ContextualPrompt.WhosePrivate, entry.Finding.Reason, entry.Finding.Confidence)));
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

    private sealed record FixtureFile(IReadOnlyList<FixtureFinding> Findings, IReadOnlyList<string>? FailWhenChunkContains);

    private sealed record FixtureFinding(string Category, string Text, string? Reason, double? Confidence);

    private sealed record ReplyFinding(
        string Category,
        string Text,
        [property: JsonPropertyName("context_before")] string? ContextBefore,
        string Whose,
        string Reason,
        double Confidence);
}
