namespace Redactor.Application.Detection;

/// <summary>
/// Model replies kept by chunk, keyed by a hash of the chunk text, prompt version, provider and model. A reply
/// quotes document text, so entries are deleted after the document retention period (ADR 0012).
/// </summary>
public interface ILlmCache
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Stores a usable reply. A key stored already (a concurrent run) is left as it is.</summary>
    Task SetAsync(string key, string reply, int inputTokens, int outputTokens, CancellationToken cancellationToken = default);
}

/// <summary>The daily token budget, shared by every document and every instance of the application.</summary>
public interface ILlmBudget
{
    /// <summary>Reserves tokens for one call from today's budget; false (nothing reserved) when they do not fit.</summary>
    Task<bool> TryReserveAsync(int tokens, CancellationToken cancellationToken = default);

    /// <summary>Replaces a reservation with what the call actually used.</summary>
    Task SettleAsync(int reserved, int used, CancellationToken cancellationToken = default);

    /// <summary>Tokens used per agency day, newest first.</summary>
    Task<IReadOnlyList<LlmUsageDto>> RecentAsync(int days, CancellationToken cancellationToken = default);
}

public sealed record LlmUsageDto(DateOnly Day, long Tokens, int Calls);
