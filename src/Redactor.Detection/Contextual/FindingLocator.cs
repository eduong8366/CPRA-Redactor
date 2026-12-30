using System.Text.RegularExpressions;
using Redactor.Detection.Rules;
using Redactor.Detection.Text;

namespace Redactor.Detection.Contextual;

/// <summary>What the model's findings for one chunk became.</summary>
/// <param name="Spans">Findings located in the chunk, as offsets.</param>
/// <param name="Unlocatable">Findings whose value is not in the chunk, even fuzzily: a hallucination or a paraphrase. Never shown as suggestions.</param>
/// <param name="Fuzzy">Located findings that needed the fuzzy match (counted for the evaluation).</param>
public sealed record LocatedFindings(IReadOnlyList<DetectedSpan> Spans, int Unlocatable, int Fuzzy);

/// <summary>
/// Turns the model's findings for a chunk into detections: each value is located with <see cref="SpanLocator"/>
/// inside the chunk's range only, so the model cannot point at text it was not shown. The reason is kept only
/// when it does not repeat a value or a number (it is stored with the suggestion and shown to reviewers).
/// </summary>
public static partial class FindingLocator
{
    public static LocatedFindings Locate(TextView body, TextChunk chunk, IReadOnlyList<ContextualFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(chunk);
        ArgumentNullException.ThrowIfNull(findings);

        var values = findings.Select(f => SpanLocator.Normalize(f.Text)).Where(v => v.Length > 0).ToList();
        var spans = new List<DetectedSpan>();
        var unlocatable = 0;
        var fuzzy = 0;
        foreach (var finding in findings.Where(f => f.Whose == ContextualPrompt.WhosePrivate && f.Confidence >= ContextualPrompt.MinConfidence))
        {
            if (!Categories.IsKnown(finding.Category))
            {
                unlocatable++;
                continue;
            }

            var location = SpanLocator.Locate(body, finding.Text, finding.ContextBefore, chunk.Range);
            if (!location.Found || location.Segments.Count == 0)
            {
                unlocatable++;
                continue;
            }

            fuzzy += location.Method == LocateMethod.Fuzzy ? 1 : 0;
            spans.Add(new DetectedSpan(
                finding.Category,
                location.Segments,
                Math.Clamp(finding.Confidence, 0, 1),
                ContextualPrompt.DetectorId,
                Reason(finding, values)));
        }

        return new LocatedFindings(spans, unlocatable, fuzzy);
    }

    /// <summary>
    /// The model's reason, prefixed so reviewers know who wrote it, or a fixed sentence when the reason is empty
    /// or might quote the document: it contains one of the values found in the chunk, or three digits in a row.
    /// </summary>
    public static string Reason(ContextualFinding finding, IReadOnlyCollection<string> normalizedValues)
    {
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentNullException.ThrowIfNull(normalizedValues);
        var reason = SpanLocator.Normalize(finding.Reason).Trim();
        var quotes = normalizedValues.Any(v => reason.Contains(v, StringComparison.OrdinalIgnoreCase)) || Digits().IsMatch(reason);
        if (reason.Length == 0 || quotes)
        {
            return DefaultReason(finding.Category);
        }

        if (reason.Length > ContextualPrompt.MaxReasonLength)
        {
            reason = reason[..(ContextualPrompt.MaxReasonLength - 1)].TrimEnd() + "\u2026";
        }

        return "AI: " + reason;
    }

    public static string DefaultReason(string category) => "AI: " + category switch
    {
        Categories.PersonName => "looks like the name of a private person.",
        Categories.HomeAddress => "looks like a home or mailing address.",
        Categories.Phone => "looks like a personal phone number.",
        Categories.Email => "looks like a personal email address.",
        Categories.DateOfBirth => "looks like a date of birth.",
        Categories.Ssn => "looks like a Social Security number.",
        Categories.DriversLicense => "looks like a driver's license number.",
        Categories.FinancialAccount => "looks like a bank, routing or card number.",
        Categories.Medical => "looks like medical information.",
        _ => "looks like personal information.",
    };

    [GeneratedRegex(@"\d{3}")]
    private static partial Regex Digits();
}
