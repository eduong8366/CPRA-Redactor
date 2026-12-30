using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.AI;
using Redactor.Application.Detection;
using Redactor.Detection.Contextual;

namespace Redactor.Eval.Tests;

/// <summary>The rules+llm mode's arithmetic, with a scripted model. Nothing here is written to docs/eval.</summary>
public sealed class LlmReportTests
{
    private static readonly string RepositoryRoot =
        Dataset.FindRepositoryRoot(AppContext.BaseDirectory) ?? throw new InvalidOperationException("Repository root not found.");

    private static readonly LlmInfo Info = new("ollama", "0", "scripted", "0", "0B", "none", ContextualPrompt.Version, 2000, 200, 2000, 8192);

    private static Task<LlmEvalReport> RunAsync(Func<int, string> reply, int runs) =>
        LlmEvalRunner.RunAsync(
            Dataset.Open(Path.Combine(RepositoryRoot, "data", "synthetic")),
            "dev",
            "scripted",
            RepositoryRoot,
            new Scripted(reply),
            new LlmOptions { CacheEnabled = false },
            Info,
            runs,
            limit: 1);

    [Fact]
    public async Task Runs_that_differ_give_a_mean_and_a_range_and_call_the_model_each_time()
    {
        var name = """{"category": "PERSON_NAME", "text": "Lavinia Price", "context_before": null, "whose": "private", "reason": "A victim.", "confidence": 0.9}""";
        var report = await RunAsync(call => call == 1 ? """{"findings": []}""" : $$"""{"findings": [{{name}}]}""", runs: 2);

        report.Runs.Count.ShouldBe(2);
        report.Runs[0].Summary.AllCategories.ShouldBe(report.RulesOnly.AllCategories);
        report.Runs[1].Summary.AllCategories.Recall!.Value.ShouldBeGreaterThan(report.RulesOnly.AllCategories.Recall!.Value);
        var spread = report.Over(s => s.AllCategories.Recall)!;
        spread.Mean.ShouldBe((spread.Min + spread.Max) / 2, 1e-9);
        report.Missed.ShouldContain(m => m.Item.Text == "Lavinia Price" && m.Runs == 1);
        report.Missed.ShouldContain(m => m.Item.Text == "Omar Hernandez-Reyes" && m.Runs == 2);
        report.Runs.ShouldAllBe(r => r.Stats.FailedChunks == 0 && r.Stats.Chunks == 1);
        LlmMarkdownReport.Write(report).ShouldContain($" to {spread.Max * 100:0.0}%)");
        JsonSerializer.Deserialize<LlmEvalReport>(JsonSerializer.Serialize(report, Program.JsonOptions), Program.JsonOptions)!.Runs.Count.ShouldBe(2);
        XDocument.Parse(ComparisonChart.Write(report)).Root!.Name.LocalName.ShouldBe("svg");
    }

    [Fact]
    public async Task An_unusable_reply_counts_as_a_failed_chunk_and_leaves_the_rules_result()
    {
        var report = await RunAsync(_ => "not json", runs: 1);

        report.Runs[0].Stats.FailedChunks.ShouldBe(1);
        report.Runs[0].Stats.RepairedChunks.ShouldBe(1);
        report.Runs[0].Summary.AllCategories.ShouldBe(report.RulesOnly.AllCategories);
    }

    private sealed class Scripted(Func<int, string> reply) : IChatClient
    {
        private int calls;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply(++calls))));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
