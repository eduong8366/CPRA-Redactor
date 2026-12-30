using Redactor.Detection.Evaluation;

namespace Redactor.Eval;

/// <summary>The model and settings behind a run, as the server reported them, so the run can be repeated.</summary>
internal sealed record LlmInfo(
    string Provider,
    string ServerVersion,
    string Model,
    string ModelDigest,
    string ParameterSize,
    string Quantization,
    string PromptVersion,
    int ChunkTokens,
    int OverlapTokens,
    int MaxOutputTokens,
    int ContextTokens);

internal sealed record LlmStats(
    int Chunks,
    int FailedChunks,
    int RepairedChunks,
    int Unlocatable,
    int Invalid,
    long InputTokens,
    long OutputTokens,
    double Seconds);

internal sealed record LlmRun(int Number, Summary Summary, LlmStats Stats);

/// <summary>A value missed (or only partly covered) in at least one run.</summary>
internal sealed record RepeatedMiss(MissedItem Item, int Runs);

/// <summary>A wrong suggestion made in at least one run.</summary>
internal sealed record RepeatedFalsePositive(FalsePositive Item, int Runs);

/// <summary>Rules plus AI, several runs, with the rules alone on the same documents as the baseline.</summary>
internal sealed record LlmEvalReport(
    RunInfo Run,
    LlmInfo Llm,
    Summary RulesOnly,
    IReadOnlyList<LlmRun> Runs,
    IReadOnlyList<RepeatedMiss> Missed,
    IReadOnlyList<RepeatedFalsePositive> FalsePositives)
{
    public static LlmEvalReport Build(RunInfo run, LlmInfo llm, int pages, Scorecard rulesOnly, IReadOnlyList<(Scorecard Card, LlmStats Stats)> runs)
    {
        var reports = runs.Select(r => EvalReport.Build(run, pages, r.Card)).ToList();
        var missed = reports
            .SelectMany(r => r.Missed)
            .GroupBy(m => m.LabelId, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new RepeatedMiss(g.OrderBy(m => m.Covered).First(), g.Count()))
            .ToList();

        // The same text can be flagged at several places in a document, so repeats are numbered within a run.
        var falsePositives = reports
            .SelectMany(r => r.FalsePositives
                .GroupBy(f => (f.DocumentId, f.Category, f.Kind, f.Text))
                .SelectMany(g => g.Select((f, i) => (Key: (g.Key, i), Item: f))))
            .GroupBy(f => f.Key)
            .Select(g => new RepeatedFalsePositive(g.First().Item, g.Count()))
            .OrderBy(f => f.Item.DocumentId, StringComparer.Ordinal)
            .ThenBy(f => f.Item.Category, StringComparer.Ordinal)
            .ThenBy(f => f.Item.Text, StringComparer.Ordinal)
            .ToList();

        return new LlmEvalReport(
            run,
            llm,
            EvalReport.Build(run, pages, rulesOnly).Summary,
            reports.Select((r, i) => new LlmRun(i + 1, r.Summary, runs[i].Stats)).ToList(),
            missed,
            falsePositives);
    }

    /// <summary>The mean and range of a metric over the runs; null when no run defines it.</summary>
    public Spread? Over(Func<Summary, double?> metric) => Spread.Of(Runs.Select(r => metric(r.Summary)));
}

internal sealed record Spread(double Mean, double Min, double Max)
{
    public static Spread? Of(IEnumerable<double?> values)
    {
        var defined = values.OfType<double>().ToList();
        return defined.Count == 0 ? null : new Spread(defined.Average(), defined.Min(), defined.Max());
    }
}
