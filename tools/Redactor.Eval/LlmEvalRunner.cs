using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Redactor.Application.Common;
using Redactor.Application.Detection;
using Redactor.Detection.Contextual;
using Redactor.Detection.Evaluation;
using Redactor.Detection.Rules;
using Redactor.Infrastructure.Llm;

namespace Redactor.Eval;

/// <summary>
/// Runs the application's AI detector after the rules, as the processing job does, and scores the merged result.
/// Every run calls the model again: replies are not cached, because a cached reply would hide the variation
/// between runs that the range is meant to show.
/// </summary>
internal static class LlmEvalRunner
{
    public const string RulesPlusLlm = "rules+llm";

    /// <summary>The application's chat client and resilience pipeline for a local Ollama server.</summary>
    public static ServiceProvider OllamaServices(string model, Uri? baseUrl, int? maxOutputTokens)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Llm:Provider"] = nameof(LlmProvider.Ollama),
            ["Llm:Model"] = model,
            ["Llm:CacheEnabled"] = "false",
        };
        if (baseUrl is not null)
        {
            settings["Llm:Ollama:BaseUrl"] = baseUrl.ToString();
        }

        if (maxOutputTokens is { } max)
        {
            settings["Llm:MaxOutputTokens"] = max.ToString(CultureInfo.InvariantCulture);
        }

        return new ServiceCollection()
            .AddLlm(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();
    }

    /// <summary>What the server says about itself and the model. Throws when either is missing, before any scoring.</summary>
    public static async Task<LlmInfo> DescribeAsync(HttpClient http, LlmOptions options)
    {
        var version = await http.GetFromJsonAsync<JsonObject>(new Uri("api/version", UriKind.Relative));
        var tags = await http.GetFromJsonAsync<JsonObject>(new Uri("api/tags", UriKind.Relative));
        var model = tags?["models"]?.AsArray().FirstOrDefault(m => m?["name"]?.GetValue<string>() == options.Model)
            ?? throw new InvalidOperationException($"The model {options.Model} is not installed. Run: ollama pull {options.Model}");
        return new LlmInfo(
            OllamaChatClient.ProviderName,
            version?["version"]?.GetValue<string>() ?? "unknown",
            options.Model,
            model["digest"]?.GetValue<string>() ?? "unknown",
            model["details"]?["parameter_size"]?.GetValue<string>() ?? "unknown",
            model["details"]?["quantization_level"]?.GetValue<string>() ?? "unknown",
            ContextualPrompt.Version,
            options.ChunkTokens,
            options.OverlapTokens,
            options.MaxOutputTokens,
            options.Ollama.ContextTokens);
    }

    /// <param name="limit">Only the first documents of the split, for a quick check while tuning.</param>
    /// <param name="progress">Called with the run number, the documents done and the documents in all.</param>
    public static async Task<LlmEvalReport> RunAsync(
        Dataset dataset,
        string split,
        string name,
        string repositoryRoot,
        IChatClient chat,
        LlmOptions options,
        LlmInfo info,
        int runs,
        int? limit = null,
        Action<int, int, int>? progress = null)
    {
        var clock = Stopwatch.StartNew();

        // Read before the runs: the working tree may change while they go on for several minutes.
        var head = Git.Head(repositoryRoot);
        var documents = EvalRunner.Prepare(dataset, split, limit);
        var detector = new ChatContextualDetector(chat, new NoCache(), new NoBudget(), new SystemClock(), Options.Create(options), NullLogger<ChatContextualDetector>.Instance);
        var scored = new List<(Scorecard, LlmStats)>();

        for (var run = 1; run <= runs; run++)
        {
            var timer = Stopwatch.StartNew();
            var merged = new Dictionary<string, IReadOnlyList<DetectedSpan>>(StringComparer.Ordinal);
            var results = new List<ContextualDetectionResult>();
            foreach (var doc in documents)
            {
                var result = await detector.DetectAsync(new ContextualDetectionRequest(null, doc.Input.Layout.Text, doc.Input.View));
                results.Add(result);
                merged[doc.Id] = SpanMerger.Merge(doc.RuleDetections.Concat(result.Spans));
                progress?.Invoke(run, results.Count, documents.Count);
            }

            var chunks = results.SelectMany(r => r.Chunks).ToList();
            scored.Add((
                EvalRunner.Score(documents, d => merged[d.Id]),
                new LlmStats(
                    chunks.Count,
                    results.Sum(r => r.FailedChunks),
                    chunks.Count(c => c.Repaired),
                    results.Sum(r => r.Unlocatable),
                    results.Sum(r => r.Invalid),
                    chunks.Sum(c => (long)c.InputTokens),
                    chunks.Sum(c => (long)c.OutputTokens),
                    Math.Round(timer.Elapsed.TotalSeconds, 1))));
        }

        return LlmEvalReport.Build(
            EvalRunner.Info(dataset, split, name, RulesPlusLlm, head, clock),
            info,
            EvalRunner.Pages(documents),
            EvalRunner.Score(documents, d => d.RuleDetections),
            scored);
    }

    private sealed class NoCache : ILlmCache
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task SetAsync(string key, string reply, int inputTokens, int outputTokens, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>A local model costs nothing, so the evaluation has no daily limit (the per-document cap still applies).</summary>
    private sealed class NoBudget : ILlmBudget
    {
        public Task<bool> TryReserveAsync(int tokens, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task SettleAsync(int reserved, int used, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<LlmUsageDto>> RecentAsync(int days, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<LlmUsageDto>>([]);
    }

    private sealed class SystemClock : IAgencyClock
    {
        public DateTime UtcNow => DateTime.UtcNow;

        public DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    }
}

/// <summary>
/// Writes each excerpt and reply to a JSON-lines file for error analysis (<c>--trace</c>). Only for the synthetic
/// dataset: the application itself never records prompts or replies.
/// </summary>
internal sealed class TracingChatClient(IChatClient inner, string path) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        var response = await base.GetResponseAsync(list, options, cancellationToken);
        var line = JsonSerializer.Serialize(new { messages = list.Count, user = list[^1].Text, reply = response.Text, output = response.Usage?.OutputTokenCount }, Program.TraceOptions);
        await File.AppendAllTextAsync(path, line + "\n", cancellationToken);
        return response;
    }
}
