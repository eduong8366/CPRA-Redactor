using System.Text.Json;

namespace Redactor.Eval.Tests;

/// <summary>
/// The committed baseline report must be reproducible: a fresh run on the same dataset and code gives the same
/// summary. A rule change therefore shows up as a diff of <c>docs/eval/rules-only-dev.*</c> in the same commit.
/// </summary>
public sealed class EvalReportTests
{
    private static readonly string RepositoryRoot =
        Dataset.FindRepositoryRoot(AppContext.BaseDirectory) ?? throw new InvalidOperationException("Repository root not found.");

    private static readonly string DatasetRoot = Path.Combine(RepositoryRoot, "data", "synthetic");

    [Fact]
    public void A_fresh_dev_run_reproduces_the_committed_baseline_summary()
    {
        var committedPath = Path.Combine(RepositoryRoot, "docs", "eval", "rules-only-dev.json");
        var committed = JsonSerializer.Deserialize<EvalReport>(File.ReadAllText(committedPath), Program.JsonOptions)!;

        var fresh = EvalRunner.Run(Dataset.Open(DatasetRoot), "dev", "rules-only-dev", RepositoryRoot);

        fresh.Run.DatasetSha256.ShouldBe(committed.Run.DatasetSha256);
        fresh.Run.RulesVersion.ShouldBe(committed.Run.RulesVersion);
        JsonSerializer.Serialize(fresh.Summary, Program.JsonOptions).ShouldBe(
            JsonSerializer.Serialize(committed.Summary, Program.JsonOptions),
            "Rerun the evaluation (dotnet run --project tools/Redactor.Eval) and commit the updated report.");
        fresh.Missed.Count.ShouldBe(committed.Missed.Count);
        fresh.FalsePositives.Count.ShouldBe(committed.FalsePositives.Count);
    }

    [Fact]
    public async Task The_test_split_is_refused_without_the_explicit_flag()
    {
        (await Program.Main(["--split", "test"])).ShouldBe(2);
        (await Program.Main(["--mode", "rules+llm", "--model", "m", "--split", "test"])).ShouldBe(2);
    }

    [Fact]
    public async Task Unknown_options_are_refused()
    {
        (await Program.Main(["--split"])).ShouldBe(2);
        (await Program.Main(["--splt", "dev"])).ShouldBe(2);
        (await Program.Main(["--mode", "llm"])).ShouldBe(2);
        (await Program.Main(["--runs", "3"])).ShouldBe(2);
    }

    [Fact]
    public async Task The_fake_provider_never_produces_evaluation_numbers()
    {
        (await Program.Main(["--mode", "rules+llm", "--provider", "fake", "--model", "m"])).ShouldBe(2);
    }
}
