using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Redactor.Application.Detection;

namespace Redactor.Infrastructure.Llm;

/// <summary>Registers the AI detector for the provider in <c>Llm:Provider</c>.</summary>
public static class LlmServices
{
    public const string OllamaHttpClient = "ollama";

    public static IServiceCollection AddLlm(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(LlmOptions.SectionName);
        services.Configure<LlmOptions>(section);
        var settings = section.Get<LlmOptions>() ?? new LlmOptions();

        services.AddScoped<ILlmCache, DbLlmCache>();
        services.AddScoped<ILlmBudget, DbLlmBudget>();
        services.AddHttpClient(AiStatusProbe.HttpClientName, client =>
        {
            client.BaseAddress = settings.Ollama.BaseUrl;
            client.Timeout = TimeSpan.FromSeconds(3);
        });
        services.AddSingleton<IAiStatusProbe, AiStatusProbe>();

        switch (settings.Provider)
        {
            case LlmProvider.None:
                services.AddSingleton<IContextualDetector, DisabledContextualDetector>();
                return services;

            case LlmProvider.Fake:
                services.AddSingleton<IChatClient>(_ => FixtureChatClient.FromFile(FindFixture(settings.Fake.FixturePath)));
                break;

            case LlmProvider.Ollama:
                services.AddHttpClient(OllamaHttpClient, client =>
                    {
                        client.BaseAddress = settings.Ollama.BaseUrl;

                        // The resilience pipeline owns the timeouts.
                        client.Timeout = Timeout.InfiniteTimeSpan;
                    })
                    .AddStandardResilienceHandler(o => ConfigureResilience(o, settings.Ollama));
                services.AddSingleton<IChatClient>(sp => new OllamaChatClient(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient(OllamaHttpClient),
                    settings.Model,
                    settings.Ollama.ContextTokens,
                    settings.Ollama.Think));
                break;

            default:
                throw new InvalidOperationException($"Unknown Llm:Provider {settings.Provider}. Use None, Fake or Ollama.");
        }

        services.AddScoped<IContextualDetector, ChatContextualDetector>();
        return services;
    }

    /// <summary>
    /// Per-attempt and total timeouts, retries with exponential backoff and jitter that wait for a Retry-After
    /// header when the server sends one (429 and 503), and a circuit breaker that stops calling a provider that
    /// keeps failing, so the remaining chunks fail fast and the document is flagged instead of waiting.
    /// </summary>
    public static void ConfigureResilience(HttpStandardResilienceOptions resilience, OllamaOptions ollama)
    {
        ArgumentNullException.ThrowIfNull(resilience);
        ArgumentNullException.ThrowIfNull(ollama);
        resilience.AttemptTimeout.Timeout = ollama.AttemptTimeout;
        resilience.TotalRequestTimeout.Timeout = ollama.TotalTimeout;
        resilience.Retry.MaxRetryAttempts = ollama.MaxRetries;
        resilience.Retry.Delay = ollama.RetryDelay;
        resilience.Retry.BackoffType = Polly.DelayBackoffType.Exponential;
        resilience.Retry.UseJitter = true;
        resilience.Retry.ShouldRetryAfterHeader = true;
        resilience.CircuitBreaker.SamplingDuration = ollama.AttemptTimeout * 2 > TimeSpan.FromSeconds(30) ? ollama.AttemptTimeout * 2 : TimeSpan.FromSeconds(30);
        resilience.CircuitBreaker.MinimumThroughput = 4;
        resilience.CircuitBreaker.FailureRatio = 0.5;
        resilience.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(30);
    }

    /// <summary>A relative fixture path is looked for from the working folder up, so it works from any project folder.</summary>
    private static string FindFixture(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("Llm:Fake:FixturePath is required when Llm:Provider is Fake.");
        }

        if (Path.IsPathRooted(path))
        {
            return path;
        }

        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, path);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new FileNotFoundException($"The Fake provider's fixture {path} was not found from {Directory.GetCurrentDirectory()} upwards.");
    }
}
