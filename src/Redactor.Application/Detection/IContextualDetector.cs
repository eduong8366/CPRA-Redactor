using Redactor.Detection.Rules;
using Redactor.Detection.Text;
using Redactor.Domain.Suggestions;

namespace Redactor.Application.Detection;

/// <summary>
/// The AI detector: suggests values that need context to recognize (a private person's name, a home address,
/// a medical detail), which the rules cannot. It only suggests; a reviewer decides each one (ADR 0003).
/// Implementations never throw for a failed chunk: they report it, so the document is flagged as incomplete
/// instead of silently missing pages.
/// </summary>
public interface IContextualDetector
{
    /// <summary>False when no provider is configured; the pipeline then runs the rules only.</summary>
    bool Enabled { get; }

    Task<ContextualDetectionResult> DetectAsync(ContextualDetectionRequest request, CancellationToken cancellationToken = default);
}

/// <param name="DocumentId">For logs only; null outside the application (the evaluation harness).</param>
/// <param name="Text">The document's canonical text.</param>
/// <param name="Body">The body view (running headers and footers left out) that the rules also read.</param>
/// <param name="BeforeEachChunk">Called before each model call, for example to renew the job's lease.</param>
public sealed record ContextualDetectionRequest(
    int? DocumentId,
    CanonicalText Text,
    TextView Body,
    Func<CancellationToken, Task>? BeforeEachChunk = null);

public enum ChunkStatus
{
    /// <summary>The model's reply was used (from the cache or a call, possibly after one repair).</summary>
    Succeeded = 0,

    /// <summary>The reply was unusable even after the repair retry.</summary>
    Malformed = 1,

    /// <summary>The call failed: timeout, refused connection, open circuit, or an error status after retries.</summary>
    CallFailed = 2,

    /// <summary>Not sent: the daily token budget or the document's token cap would have been exceeded.</summary>
    OverBudget = 3,
}

/// <param name="Error">For a failed call, the exception type. Never a message, which could quote document text.</param>
/// <param name="ModelNotFound">For a failed call: the provider answered that it does not have the model.</param>
public sealed record ChunkOutcome(
    int Index,
    int FirstPage,
    int LastPage,
    ChunkStatus Status,
    bool Cached,
    bool Repaired,
    int InputTokens,
    int OutputTokens,
    int Findings,
    int Unlocatable,
    int Invalid,
    string? Error = null,
    bool ModelNotFound = false)
{
    /// <summary>Why the chunk was not checked; null when it was.</summary>
    public AiFailureReason? FailureReason => Status switch
    {
        ChunkStatus.Malformed => AiFailureReason.UnusableReply,
        ChunkStatus.CallFailed => ModelNotFound ? AiFailureReason.ModelNotFound : AiFailureReason.NoAnswer,
        ChunkStatus.OverBudget => AiFailureReason.OverBudget,
        _ => null,
    };
}

/// <summary>What the AI detector found in a document, and how each chunk went.</summary>
/// <param name="Spans">Located findings, merged so each value appears once per category.</param>
public sealed record ContextualDetectionResult(
    string Provider,
    string Model,
    string PromptVersion,
    IReadOnlyList<DetectedSpan> Spans,
    IReadOnlyList<ChunkOutcome> Chunks,
    DateTime StartedAtUtc,
    DateTime CompletedAtUtc)
{
    public int InputTokens => Chunks.Sum(c => c.InputTokens);

    public int OutputTokens => Chunks.Sum(c => c.OutputTokens);

    public int FailedChunks => Chunks.Count(c => c.Status != ChunkStatus.Succeeded);

    public int CachedChunks => Chunks.Count(c => c.Cached);

    public int Unlocatable => Chunks.Sum(c => c.Unlocatable);

    public int Invalid => Chunks.Sum(c => c.Invalid);

    /// <summary>Some pages were not checked by the AI detector; a reviewer must read them and confirm.</summary>
    public bool Incomplete => FailedChunks > 0;

    /// <summary>The pages of chunks that failed, in order.</summary>
    public IReadOnlyList<int> FailedPages => PagesOf(Chunks.Where(c => c.Status != ChunkStatus.Succeeded));

    public IReadOnlyList<AiFailureReason> FailureReasons =>
        Chunks.Select(c => c.FailureReason).OfType<AiFailureReason>().Distinct().Order().ToList();

    /// <summary>The pages of chunks with findings that could not be located in the text.</summary>
    public IReadOnlyList<int> UnlocatablePages => PagesOf(Chunks.Where(c => c.Unlocatable > 0));

    private static List<int> PagesOf(IEnumerable<ChunkOutcome> chunks) =>
        chunks.SelectMany(c => Enumerable.Range(c.FirstPage, c.LastPage - c.FirstPage + 1)).Distinct().Order().ToList();
}
