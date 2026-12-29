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

        return api;
    }
}

internal sealed record LlmUsageSummaryDto(LlmProvider Provider, string? Model, long DailyTokenBudget, int MaxTokensPerDocument, IReadOnlyList<LlmUsageDto> Recent);
