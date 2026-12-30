using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Redactor.Application.Common;
using Redactor.Application.Detection;
using Redactor.Detection.Contextual;
using Redactor.Detection.Rules;

namespace Redactor.Infrastructure.Llm;

/// <summary>
/// The AI detector on any <see cref="IChatClient"/>. For each chunk: the cache, then the document's token cap and
/// the daily budget, then the call (temperature 0, structured output), one repair retry when the reply is not
/// usable, and locating each finding in the chunk. A chunk that fails is reported, never skipped silently.
/// Logs hold ids, counts, tokens and timings only: never the prompt, the reply or an exception message.
/// </summary>
public sealed partial class ChatContextualDetector(
    IChatClient chat,
    ILlmCache cache,
    ILlmBudget budget,
    IAgencyClock clock,
    IOptions<LlmOptions> options,
    ILogger<ChatContextualDetector> logger) : IContextualDetector
{
    private static readonly JsonElement Schema = JsonElement.Parse(ContextualPrompt.JsonSchema);

    public bool Enabled => true;

    public async Task<ContextualDetectionResult> DetectAsync(ContextualDetectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = options.Value;
        var metadata = chat.GetService<ChatClientMetadata>();
        var provider = metadata?.ProviderName ?? settings.Provider.ToString().ToLowerInvariant();
        var model = string.IsNullOrWhiteSpace(settings.Model) ? metadata?.DefaultModelId ?? "unknown" : settings.Model;
        var started = clock.UtcNow;

        var chunks = TextChunker.Chunk(request.Body, request.Text, new ChunkingOptions(settings.ChunkTokens, settings.OverlapTokens));
        var outcomes = new List<ChunkOutcome>(chunks.Count);
        var spans = new List<DetectedSpan>();
        var documentTokens = 0;

        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var timer = Stopwatch.StartNew();
            var key = CacheKey(provider, model, chunk.Text);
            ChunkOutcome outcome;

            var cached = settings.CacheEnabled ? await cache.GetAsync(key, cancellationToken) : null;
            var cachedParse = cached is null ? null : ContextualResponse.Parse(cached);
            if (cachedParse is { Usable: true })
            {
                outcome = Located(chunk, cachedParse, request, spans) with { Cached = true };
            }
            else
            {
                var reservation = EstimateInputTokens(chunk) + settings.MaxOutputTokens;
                if (documentTokens + reservation > settings.MaxTokensPerDocument
                    || !await budget.TryReserveAsync(reservation, cancellationToken))
                {
                    outcome = new ChunkOutcome(chunk.Index, chunk.FirstPage, chunk.LastPage, ChunkStatus.OverBudget, false, false, 0, 0, 0, 0, 0);
                }
                else
                {
                    if (request.BeforeEachChunk is { } beforeChunk)
                    {
                        await beforeChunk(cancellationToken);
                    }

                    var call = await CallAsync(chunk, settings, cancellationToken);
                    // A failed call may still have been billed, so it keeps its whole reservation.
                    var used = call.InputTokens + call.OutputTokens;
                    var charged = call.Error is null ? used : Math.Max(used, reservation);
                    await budget.SettleAsync(reservation, charged, cancellationToken);
                    documentTokens += charged;

                    if (call.Error is not null)
                    {
                        outcome = new ChunkOutcome(chunk.Index, chunk.FirstPage, chunk.LastPage, ChunkStatus.CallFailed, false, call.Repaired, call.InputTokens, call.OutputTokens, 0, 0, 0, call.Error, call.ModelNotFound);
                    }
                    else if (!call.Parsed!.Usable)
                    {
                        outcome = new ChunkOutcome(chunk.Index, chunk.FirstPage, chunk.LastPage, ChunkStatus.Malformed, false, call.Repaired, call.InputTokens, call.OutputTokens, 0, 0, 0);
                    }
                    else
                    {
                        if (settings.CacheEnabled)
                        {
                            await cache.SetAsync(key, call.Reply!, call.InputTokens, call.OutputTokens, cancellationToken);
                        }

                        outcome = Located(chunk, call.Parsed, request, spans) with
                        {
                            Repaired = call.Repaired,
                            InputTokens = call.InputTokens,
                            OutputTokens = call.OutputTokens,
                        };
                    }
                }
            }

            outcomes.Add(outcome);
            LogChunk(logger, request.DocumentId, chunk.Index + 1, chunks.Count, outcome.Status, outcome.Cached, outcome.Repaired, outcome.InputTokens, outcome.OutputTokens, outcome.Findings, outcome.Unlocatable, outcome.Error, timer.ElapsedMilliseconds);
        }

        return new ContextualDetectionResult(provider, model, ContextualPrompt.Version, SpanMerger.Merge(RepeatFinder.WithRepeats(request.Body, spans)), outcomes, started, clock.UtcNow);
    }

    /// <summary>The cache key: the same text, prompt, provider and model give the same reply at temperature 0.</summary>
    public static string CacheKey(string provider, string model, string chunkText)
    {
        ArgumentNullException.ThrowIfNull(chunkText);
        var bytes = Encoding.UTF8.GetBytes($"{ContextualPrompt.Version}\n{provider}\n{model}\n{chunkText}");
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Prompt tokens for a chunk, estimated like the chunker does (4 characters a token).</summary>
    public static int EstimateInputTokens(TextChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var characters = ContextualPrompt.SystemPrompt.Length + ContextualPrompt.JsonSchema.Length + ContextualPrompt.UserMessage(chunk).Length;
        return (characters + 3) / 4;
    }

    private static ChunkOutcome Located(TextChunk chunk, ParsedResponse parsed, ContextualDetectionRequest request, List<DetectedSpan> spans)
    {
        var located = FindingLocator.Locate(request.Body, chunk, parsed.Findings);
        spans.AddRange(located.Spans);
        return new ChunkOutcome(chunk.Index, chunk.FirstPage, chunk.LastPage, ChunkStatus.Succeeded, false, false, 0, 0, located.Spans.Count, located.Unlocatable, parsed.Invalid);
    }

    /// <summary>The call and, when its reply is not usable, one repair call in the same conversation.</summary>
    private async Task<CallResult> CallAsync(TextChunk chunk, LlmOptions settings, CancellationToken cancellationToken)
    {
        var chatOptions = new ChatOptions
        {
            ModelId = string.IsNullOrWhiteSpace(settings.Model) ? null : settings.Model,
            Temperature = 0,
            MaxOutputTokens = settings.MaxOutputTokens,
            ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema, ContextualPrompt.SchemaName, "Personal information found in the excerpt."),
        };
        List<ChatMessage> messages =
        [
            new(ChatRole.System, ContextualPrompt.SystemPrompt),
            new(ChatRole.User, ContextualPrompt.UserMessage(chunk)),
        ];

        int input = 0, output = 0;
        var repaired = false;
        try
        {
            var (reply, parsed) = await AskAsync(messages, chatOptions, chunk, (i, o) => { input += i; output += o; }, cancellationToken);
            if (!parsed.Usable)
            {
                repaired = true;
                messages.Add(new ChatMessage(ChatRole.Assistant, reply));
                messages.Add(new ChatMessage(ChatRole.User, ContextualPrompt.RepairMessage(parsed.Problem!)));
                (reply, parsed) = await AskAsync(messages, chatOptions, chunk, (i, o) => { input += i; output += o; }, cancellationToken);
            }

            return new CallResult(reply, parsed, input, output, repaired, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Any provider failure (timeout, refused connection, open circuit, error status) fails this chunk only.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // Ollama answers 404 when the model has not been pulled.
            var modelNotFound = ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound };
            return new CallResult(null, null, input, output, repaired, ex.GetType().Name, modelNotFound);
        }
    }

    private async Task<(string Reply, ParsedResponse Parsed)> AskAsync(
        List<ChatMessage> messages,
        ChatOptions chatOptions,
        TextChunk chunk,
        Action<int, int> addUsage,
        CancellationToken cancellationToken)
    {
        var response = await chat.GetResponseAsync(messages, chatOptions, cancellationToken);
        var reply = response.Text ?? string.Empty;
        var inputTokens = response.Usage?.InputTokenCount ?? EstimateInputTokens(chunk);
        var outputTokens = response.Usage?.OutputTokenCount ?? ((reply.Length + 3) / 4);
        addUsage((int)Math.Min(int.MaxValue, inputTokens), (int)Math.Min(int.MaxValue, outputTokens));
        return (reply, ContextualResponse.Parse(reply));
    }

    private sealed record CallResult(string? Reply, ParsedResponse? Parsed, int InputTokens, int OutputTokens, bool Repaired, string? Error, bool ModelNotFound = false);

    [LoggerMessage(Level = LogLevel.Information, Message = "AI detection document {DocumentId} chunk {Chunk} of {ChunkCount}: {Status}, cached {Cached}, repaired {Repaired}, tokens {InputTokens}+{OutputTokens}, findings {Findings}, unlocatable {Unlocatable}, error {ErrorType}, {ElapsedMs} ms.")]
    private static partial void LogChunk(ILogger logger, int? documentId, int chunk, int chunkCount, ChunkStatus status, bool cached, bool repaired, int inputTokens, int outputTokens, int findings, int unlocatable, string? errorType, long elapsedMs);
}

/// <summary>Used when no provider is configured: the pipeline runs the rules alone.</summary>
public sealed class DisabledContextualDetector : IContextualDetector
{
    public bool Enabled => false;

    public Task<ContextualDetectionResult> DetectAsync(ContextualDetectionRequest request, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("AI detection is not configured (Llm:Provider is None).");
}
