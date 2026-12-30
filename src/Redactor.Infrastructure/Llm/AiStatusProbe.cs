using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Redactor.Application.Detection;

namespace Redactor.Infrastructure.Llm;

/// <summary>
/// For Ollama, lists the installed models (<c>/api/tags</c>) with a short timeout and no retries, so the status
/// page answers quickly when Ollama is not running. The other providers need no call.
/// </summary>
public sealed class AiStatusProbe(IHttpClientFactory httpClients, IOptions<LlmOptions> options) : IAiStatusProbe
{
    public const string HttpClientName = "ollama-status";

    public async Task<AiStatusDto> CheckAsync(CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        var availability = settings.Provider switch
        {
            LlmProvider.None => AiAvailability.Off,
            LlmProvider.Fake => AiAvailability.SampleAnswers,
            _ => await CheckOllamaAsync(settings.Model, cancellationToken),
        };
        return new AiStatusDto(settings.Provider, string.IsNullOrWhiteSpace(settings.Model) ? null : settings.Model, availability);
    }

    private async Task<AiAvailability> CheckOllamaAsync(string model, CancellationToken cancellationToken)
    {
        // Ollama reads a name without a tag as "latest".
        var wanted = model.Contains(':', StringComparison.Ordinal) ? model : model + ":latest";
        try
        {
            using var http = httpClients.CreateClient(HttpClientName);
            var tags = await http.GetFromJsonAsync<JsonObject>(new Uri("api/tags", UriKind.Relative), cancellationToken);
            var names = tags?["models"]?.AsArray().Select(m => m?["name"]?.GetValue<string>()) ?? [];
            return names.Contains(wanted, StringComparer.OrdinalIgnoreCase) ? AiAvailability.Ready : AiAvailability.ModelNotFound;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Whatever went wrong (refused, timed out, an unexpected reply), the model cannot be used now.
        catch (Exception)
#pragma warning restore CA1031
        {
            return AiAvailability.Unreachable;
        }
    }
}
