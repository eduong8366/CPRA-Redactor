namespace Redactor.Application.Detection;

public enum AiAvailability
{
    /// <summary>No provider is configured: only the pattern rules run.</summary>
    Off = 0,

    /// <summary>The Fake provider: prepared answers for the sample documents, not a model.</summary>
    SampleAnswers = 1,

    /// <summary>The model service answers and has the model.</summary>
    Ready = 2,

    /// <summary>The model service does not answer.</summary>
    Unreachable = 3,

    /// <summary>The model service answers but does not have the model.</summary>
    ModelNotFound = 4,
}

public sealed record AiStatusDto(LlmProvider Provider, string? Model, AiAvailability Availability);

/// <summary>Asks whether the configured AI provider could check a document now, without sending it any text.</summary>
public interface IAiStatusProbe
{
    Task<AiStatusDto> CheckAsync(CancellationToken cancellationToken = default);
}
