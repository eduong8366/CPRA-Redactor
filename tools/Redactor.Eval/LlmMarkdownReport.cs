using System.Globalization;
using System.Text;

namespace Redactor.Eval;

/// <summary>Writes an <see cref="LlmEvalReport"/> as Markdown: rules alone against rules plus AI, mean and range.</summary>
internal static class LlmMarkdownReport
{
    public static string Write(LlmEvalReport report)
    {
        var r = report.Run;
        var llm = report.Llm;
        var rules = report.RulesOnly;
        var md = new StringBuilder();
        Line(md, $"# Evaluation: {r.Name}");
        md.AppendLine();
        md.AppendLine("Written by `tools/Redactor.Eval`. The documents and labels are synthetic ([labeling guide](../labeling-guide.md)); the labels follow a dataset convention, not a legal ruling. The results are for the local open model named below, not for a hosted one.");
        md.AppendLine();
        md.AppendLine("| Run | |");
        md.AppendLine("|---|---|");
        Line(md, $"| Mode | {r.Mode}, rule set `{r.RulesVersion}`, prompt `{llm.PromptVersion}`, {report.Runs.Count} runs |");
        Line(md, $"| Model | `{llm.Model}` ({llm.ParameterSize}, {llm.Quantization}), digest `{llm.ModelDigest}` |");
        Line(md, $"| Server | Ollama {llm.ServerVersion}, temperature 0, context {llm.ContextTokens} tokens, reply limit {llm.MaxOutputTokens} tokens, chunks of {llm.ChunkTokens} tokens with {llm.OverlapTokens} of overlap |");
        Line(md, $"| Split | `{r.Split}`: {rules.Documents} documents, {rules.Pages} pages, {rules.SensitiveLabels} sensitive and {rules.ReleasedLabels} released labels |");
        Line(md, $"| Dataset SHA-256 | `{r.DatasetSha256}` |");
        Line(md, $"| Commit | `{r.GitCommit}`{(r.GitDirty ? " with uncommitted changes" : string.Empty)} |");
        Line(md, $"| Extractor | {r.Extractor} |");
        Line(md, $"| Date | {r.CreatedUtc:yyyy-MM-dd HH:mm} UTC |");
        md.AppendLine();
        md.AppendLine(r.Split == "dev"
            ? "The rules and the prompt were developed while looking at this split, so these numbers are optimistic. The held-out `test` split is the fair measure."
            : "This split was held out: neither the rules nor the prompt was changed after looking at it. It comes from the same templates as `dev`, with other values, so it says little about new kinds of document.");
        md.AppendLine();
        md.AppendLine("Cells with a range show the mean over the runs, then the lowest and highest run in parentheses. A single value means every run gave the same result.");
        md.AppendLine();

        md.AppendLine("## Summary");
        md.AppendLine();
        md.AppendLine("| Measure (all categories) | Rules only | Rules plus AI |");
        md.AppendLine("|---|---:|---:|");
        Row("Recall", s => s.AllCategories.Recall, percent: true);
        Row("Precision", s => s.AllCategories.Precision, percent: true);
        Row("F2", s => s.AllCategories.F2, percent: false);
        Row("Character leak rate", s => s.AllCategories.LeakRate, percent: true);
        Row("Released values flagged", s => s.Released.FlaggedRate, percent: true);
        md.AppendLine();

        Line(md, $"![Bar chart of recall by category, rules only and rules plus AI. The table below has the same numbers.]({r.Name}.svg)");
        md.AppendLine();
        md.AppendLine("## By category");
        md.AppendLine();
        md.AppendLine("| Category | Sensitive | Recall, rules only | Recall, rules plus AI | Precision, rules only | Precision, rules plus AI | F2, rules plus AI | Leak rate, rules plus AI | Released flagged, rules plus AI |");
        md.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var c in rules.Categories)
        {
            CategoryRow Of(Summary s) => s.Categories.Single(x => x.Code == c.Code);
            Line(md, $"| `{c.Code}` {c.Name} | {c.Metrics.Labels} | {Pct(c.Metrics.Recall)} | {Range(report.Over(s => Of(s).Metrics.Recall), true)} | {Pct(c.Metrics.Precision)} | {Range(report.Over(s => Of(s).Metrics.Precision), true)} | {Range(report.Over(s => Of(s).Metrics.F2), false)} | {Range(report.Over(s => Of(s).Metrics.LeakRate), true)} | {Range(report.Over(s => Of(s).Released.FlaggedRate), true)} |");
        }

        md.AppendLine();
        md.AppendLine("## Hard cases by tag");
        md.AppendLine();
        md.AppendLine("| Tag | Sensitive | Recall, rules only | Recall, rules plus AI | Released | Released flagged, rules only | Released flagged, rules plus AI |");
        md.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        foreach (var t in rules.Tags)
        {
            TagRow Of(Summary s) => s.Tags.Single(x => x.Tag == t.Tag);
            Line(md, $"| `{t.Tag}` | {Count(t.Sensitive?.Labels)} | {Pct(t.Sensitive?.Recall)} | {Range(report.Over(s => Of(s).Sensitive?.Recall), true)} | {Count(t.Released?.Labels)} | {Pct(t.Released?.FlaggedRate)} | {Range(report.Over(s => Of(s).Released?.FlaggedRate), true)} |");
        }

        md.AppendLine();
        md.AppendLine("## Runs");
        md.AppendLine();
        md.AppendLine("| Run | Recall | Precision | F2 | Leak rate | Chunks | Failed | Repaired | Unlocatable values | Invalid values | Tokens in | Tokens out | Seconds |");
        md.AppendLine("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var run in report.Runs)
        {
            var all = run.Summary.AllCategories;
            var s = run.Stats;
            Line(md, $"| {run.Number} | {Pct(all.Recall)} | {Pct(all.Precision)} | {Num(all.F2)} | {Pct(all.LeakRate)} | {s.Chunks} | {s.FailedChunks} | {s.RepairedChunks} | {s.Unlocatable} | {s.Invalid} | {s.InputTokens} | {s.OutputTokens} | {s.Seconds} |");
        }

        md.AppendLine();
        md.AppendLine("The model runs locally, so the cost is $0. A failed chunk's values count as missed; in the application its pages are flagged for manual reading.");

        md.AppendLine();
        md.AppendLine("## Missed items");
        md.AppendLine();
        md.AppendLine("Sensitive labels that no suggestion of their category overlaps, or that are only partly covered, in at least one run.");
        md.AppendLine();
        if (report.Missed.Count == 0)
        {
            md.AppendLine("None.");
        }
        else
        {
            md.AppendLine("| Label | Category | Text | Tags | Covered characters (worst run) | Runs |");
            md.AppendLine("|---|---|---|---|---:|---:|");
            foreach (var (m, runs) in report.Missed)
            {
                Line(md, $"| {m.LabelId} | `{m.Category}`{(m.FlaggedAsOtherCategory ? " (flagged as another category)" : string.Empty)} | {Cell(m.Text)} | {string.Join(", ", m.Tags)} | {m.Covered} of {m.Characters} | {runs} of {report.Runs.Count} |");
            }
        }

        md.AppendLine();
        md.AppendLine("## False positives");
        md.AppendLine();
        md.AppendLine("Suggestions that do not overlap a sensitive label of their category, in at least one run. *HardNegative*: a labeled value that is released under the guide. *Unlabeled*: text with no label. *WrongCategory*: a sensitive value, named as another category. The rules' own false positives are counted here and listed in the rules-only report.");
        md.AppendLine();
        md.AppendLine("| Kind | Category | Found by rules | Added by AI |");
        md.AppendLine("|---|---|---:|---:|");
        foreach (var group in report.FalsePositives.GroupBy(f => (f.Item.Kind, f.Item.Category)).OrderBy(g => g.Key.Kind, StringComparer.Ordinal).ThenBy(g => g.Key.Category, StringComparer.Ordinal))
        {
            Line(md, $"| {group.Key.Kind} | `{group.Key.Category}` | {group.Count(f => FromRules(f.Item))} | {group.Count(f => !FromRules(f.Item))} |");
        }

        var added = report.FalsePositives.Where(f => !FromRules(f.Item)).ToList();
        if (added.Count > 0)
        {
            md.AppendLine();
            md.AppendLine("Added by the AI:");
            md.AppendLine();
            md.AppendLine("| Document | Kind | Category | Text | Labels | Runs |");
            md.AppendLine("|---|---|---|---|---|---:|");
            foreach (var (f, runs) in added)
            {
                Line(md, $"| {f.DocumentId} | {f.Kind} | `{f.Category}` | {Cell(f.Text)} | {string.Join(", ", f.LabelIds)} | {runs} of {report.Runs.Count} |");
            }
        }

        md.AppendLine();
        md.AppendLine("The measures are defined in [the rules-only report](rules-only-dev.md#definitions). Reproduce with:");
        md.AppendLine();
        md.AppendLine("```");
        Line(md, $"ollama pull {llm.Model}");
        Line(md, $"dotnet run --project tools/Redactor.Eval -- --mode {r.Mode} --provider {llm.Provider} --model {llm.Model} --runs {report.Runs.Count} --split {r.Split}{(r.Split == "test" ? " --allow-test" : string.Empty)}");
        md.AppendLine("```");
        return md.ToString().ReplaceLineEndings("\n");

        void Row(string label, Func<Summary, double?> metric, bool percent) =>
            Line(md, $"| {label} | {(percent ? Pct(metric(rules)) : Num(metric(rules)))} | {Range(report.Over(metric), percent)} |");
    }

    internal static string Range(Spread? spread, bool percent)
    {
        if (spread is null)
        {
            return "–";
        }

        string Show(double v) => percent ? Pct(v) : Num(v);
        var (low, high) = (Show(spread.Min), Show(spread.Max));
        return low == high ? low : $"{Show(spread.Mean)} ({low} to {high})";
    }

    private static bool FromRules(FalsePositive f) => f.Detector.Contains("rule:", StringComparison.Ordinal);

    private static void Line(StringBuilder md, FormattableString text) => md.AppendLine(text.ToString(CultureInfo.InvariantCulture));

    private static string Pct(double? value) => value is { } v ? (v * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "–";

    private static string Num(double? value) => value is { } v ? v.ToString("0.000", CultureInfo.InvariantCulture) : "–";

    private static string Count(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "–";

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal);
}
