using Redactor.Detection.Rules;
using Redactor.Detection.Text;

namespace Redactor.Detection.Contextual;

/// <summary>
/// Finds the other places where a value the AI detector named appears in the document. Models tend to report a
/// value once and pass over its repeats, and finding an exact repeat needs no model. A person's family name used
/// alone after the full name was given counts as a repeat too. The search is exact (letter case included) and on
/// word boundaries, over the whole body, so a repeat in another chunk is found as well.
/// </summary>
public static class RepeatFinder
{
    /// <summary>Family names shorter than this are not searched for alone: too many are also initials or codes.</summary>
    public const int MinFamilyNameLength = 3;

    /// <summary>The given spans and one more for each repeat, with the reason and confidence of the span it repeats.</summary>
    public static IReadOnlyList<DetectedSpan> WithRepeats(TextView body, IReadOnlyList<DetectedSpan> spans)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(spans);
        var result = new List<DetectedSpan>(spans);
        var searched = new HashSet<(string Category, string Value)>();
        foreach (var span in spans.OrderByDescending(s => s.Confidence))
        {
            var value = SpanLocator.Normalize(string.Join(' ', span.Segments.Select(s => body.Canonical[s.Start..s.End])));
            Add(span, value);
            if (span.Category == Categories.PersonName && FamilyName(value) is { } familyName)
            {
                Add(span, familyName);
            }
        }

        return result;

        void Add(DetectedSpan span, string value)
        {
            if (searched.Add((span.Category, value)))
            {
                result.AddRange(SpanLocator.LocateAll(body, value).Select(segments => span with { Segments = segments }));
            }
        }
    }

    /// <summary>The last word of a name of two or more words; null for a single word, or when it is too short.</summary>
    private static string? FamilyName(string name)
    {
        var lastSpace = name.LastIndexOf(' ');
        return lastSpace > 0 && name.Length - lastSpace - 1 >= MinFamilyNameLength ? name[(lastSpace + 1)..] : null;
    }
}
