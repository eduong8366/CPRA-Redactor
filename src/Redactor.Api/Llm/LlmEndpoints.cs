using Microsoft.Extensions.Options;
using Redactor.Api.Auth;
using Redactor.Application.Detection;

namespace Redactor.Api.Llm;

internal static class LlmEndpoints
{
    public static RouteGroupBuilder MapLlmEndpoints(this RouteGroupBuilder api)
    {
        // Token spend against the daily budget, for Supervisors. Counts only.
        api.MapGet("/llm/usage", async (ILlmBudget budget, IOptions<LlmOptions> options, CancellationToken ct) =>
            {
                var settings = options.Value;
                var recent = await budget.RecentAsync(7, ct);
                return TypedResults.Ok(new LlmUsageSummaryDto(
                    settings.Provider,
                    string.IsNullOrWhiteSpace(settings.Model) ? null : settings.Model,
                    settings.DailyTokenBudget,
                    settings.MaxTokensPerDocument,
                    recent));
            })
            .WithTags("AI detection")
            .RequireAuthorization(Policies.Supervisor);

        // Whether a document uploaded now would be checked by the AI. Sends no document text.
        api.MapGet("/llm/status", async (IAiStatusProbe probe, CancellationToken ct) => TypedResults.Ok(await probe.CheckAsync(ct)))
            .WithTags("AI detection")
            .RequireAuthorization(Policies.Staff);

        return api;
    }
}

internal sealed record LlmUsageSummaryDto(LlmProvider Provider, string? Model, long DailyTokenBudget, int MaxTokensPerDocument, IReadOnlyList<LlmUsageDto> Recent);
