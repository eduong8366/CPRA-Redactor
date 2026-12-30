using System.Globalization;
using System.Text.Json;
using Json.Schema;

namespace Redactor.Detection.Contextual;

/// <summary>One value the model named. <see cref="Text"/> is the model's copy of the value, still to be located.</summary>
public sealed record ContextualFinding(string Category, string Text, string? ContextBefore, string Reason, double Confidence, string Whose = ContextualPrompt.WhosePrivate);

/// <summary>
/// A parsed reply. <see cref="Problem"/> is set when the reply as a whole cannot be used (not JSON, or not the
/// schema); it describes what was wrong by position and rule, never by quoting the reply, which holds document text.
/// </summary>
/// <param name="Invalid">Findings dropped one by one: an empty or over-long value.</param>
public sealed record ParsedResponse(IReadOnlyList<ContextualFinding> Findings, int Invalid, string? Problem)
{
    public bool Usable => Problem is null;
}

/// <summary>
/// Reads the model's reply: JSON, then the schema (validated again in code even when the provider enforces it),
/// then per-finding checks the schema cannot express.
/// </summary>
public static class ContextualResponse
{
    private static readonly JsonSchema Schema = JsonSchema.FromText(ContextualPrompt.JsonSchema);

    private static readonly EvaluationOptions Evaluation = new() { OutputFormat = OutputFormat.List };

    public static ParsedResponse Parse(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return Fail("the reply was empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(StripCodeFence(reply));
        }
        catch (JsonException)
        {
            return Fail("the reply was not valid JSON.");
        }

        using (document)
        {
            var results = Schema.Evaluate(document.RootElement, Evaluation);
            if (!results.IsValid)
            {
                return Fail($"it does not match the schema ({Describe(results)}).");
            }

            var findings = new List<ContextualFinding>();
            var invalid = 0;
            foreach (var item in document.RootElement.GetProperty("findings").EnumerateArray())
            {
                var text = item.GetProperty("text").GetString()!.Trim();
                if (text.Length == 0 || text.Length > ContextualPrompt.MaxValueLength)
                {
                    invalid++;
                    continue;
                }

                var context = item.GetProperty("context_before") is { ValueKind: JsonValueKind.String } c ? c.GetString() : null;
                findings.Add(new ContextualFinding(
                    item.GetProperty("category").GetString()!,
                    text,
                    string.IsNullOrWhiteSpace(context) ? null : context,
                    item.GetProperty("reason").GetString()!.Trim(),
                    item.GetProperty("confidence").GetDouble(),
                    item.GetProperty("whose").GetString()!));
            }

            return new ParsedResponse(findings, invalid, null);
        }
    }

    private static ParsedResponse Fail(string problem) => new([], 0, problem);

    /// <summary>Some models wrap JSON in a Markdown code fence even when told not to.</summary>
    private static string StripCodeFence(string reply)
    {
        var trimmed = reply.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var firstLineEnd = trimmed.IndexOf('\n', StringComparison.Ordinal);
        var closing = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        return firstLineEnd > 0 && closing > firstLineEnd ? trimmed[(firstLineEnd + 1)..closing] : trimmed;
    }

    /// <summary>
    /// Up to three failures as "location: keyword", which name the rule broken but not the value. The deepest
    /// come first, and keywords that only pass on a failure below them ("properties", "items") are left out.
    /// </summary>
    private static string Describe(EvaluationResults results)
    {
        var all = (results.Details ?? [])
            .Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Keys.Select(keyword => (Location: d.InstanceLocation.ToString(), Keyword: keyword)))
            .Distinct()
            .OrderByDescending(f => f.Location.Count(c => c == '/'))
            .ThenBy(f => f.Location, StringComparer.Ordinal)
            .ToList();
        var leaves = all.Where(f => f.Keyword is not ("properties" or "items")).ToList();
        var failures = leaves.Count > 0 ? leaves : all;
        if (failures.Count == 0)
        {
            return "no details";
        }

        var shown = failures.Take(3).Select(f => string.Create(CultureInfo.InvariantCulture, $"{(f.Location.Length == 0 ? "/" : f.Location)}: {f.Keyword}"));
        var more = failures.Count > 3 ? string.Create(CultureInfo.InvariantCulture, $", and {failures.Count - 3} more") : string.Empty;
        return string.Join("; ", shown) + more;
    }
}
