using Redactor.Detection.Text;

namespace Redactor.Detection.Contextual;

/// <summary>
/// A piece of the document sent to the AI detector in one call.
/// </summary>
/// <param name="Index">0-based position in the document.</param>
/// <param name="Text">What the model reads: the body text (running headers and footers left out) of <paramref name="Range"/>.</param>
/// <param name="Range">The canonical range the text covers, overlap included. Values are located inside it.</param>
/// <param name="FirstPage">The page the chunk's own text starts on (the overlap with the previous chunk is not counted).</param>
/// <param name="LastPage">The page the chunk ends on.</param>
/// <param name="EstimatedTokens">The chunk's size in tokens, estimated from its length.</param>
public sealed record TextChunk(int Index, string Text, CharRange Range, int FirstPage, int LastPage, int EstimatedTokens);

/// <summary>
/// Splits a document's body text into page-aligned chunks for the AI detector: whole pages are packed into a
/// chunk while they fit the token budget, and a page too long for one chunk is split between lines. Each chunk
/// after the first repeats the last lines of the previous one (about <see cref="ChunkingOptions.OverlapTokens"/>),
/// so a value at a boundary is seen whole at least once; duplicates from the overlap are merged by offset later.
/// Tokens are estimated at <see cref="ChunkingOptions.CharsPerToken"/> characters each, which is close for
/// English text and errs on the large side for the short words of forms and tables.
/// </summary>
public static class TextChunker
{
    public static IReadOnlyList<TextChunk> Chunk(TextView body, CanonicalText text, ChunkingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(text);
        options ??= ChunkingOptions.Default;
        options.Validate();

        var lines = Lines(body, text);
        if (lines.Count == 0)
        {
            return [];
        }

        var maxChars = options.MaxTokens * options.CharsPerToken;
        var overlapChars = options.OverlapTokens * options.CharsPerToken;

        // Groups of whole lines: whole pages while they fit, then the lines of a page that does not.
        var groups = new List<(int First, int Last)>();
        var start = 0;
        while (start < lines.Count)
        {
            var end = start;
            while (end + 1 < lines.Count && Length(lines, start, end + 1) <= maxChars)
            {
                end++;
            }

            // Prefer to end at a page boundary when the chunk holds more than one page.
            if (end + 1 < lines.Count && lines[end + 1].Page == lines[end].Page && lines[start].Page != lines[end].Page)
            {
                var lastPageStart = end;
                while (lines[lastPageStart - 1].Page == lines[end].Page)
                {
                    lastPageStart--;
                }

                end = lastPageStart - 1;
            }

            groups.Add((start, end));
            start = end + 1;
        }

        var chunks = new List<TextChunk>(groups.Count);
        for (var g = 0; g < groups.Count; g++)
        {
            var (first, last) = groups[g];
            var from = first;
            while (g > 0 && from > groups[g - 1].First && Length(lines, from - 1, first - 1) <= overlapChars)
            {
                from--;
            }

            var viewStart = lines[from].ViewStart;
            var viewEnd = lines[last].ViewEnd;
            // A page break is shown as a line break: the model needs no form feeds, and the length stays the same.
            var chunkText = body.Text[viewStart..viewEnd].Replace(CanonicalText.PageSeparator, CanonicalText.LineSeparator);
            chunks.Add(new TextChunk(
                g,
                chunkText,
                new CharRange(lines[from].CanonicalStart, lines[last].CanonicalEnd),
                lines[first].Page,
                lines[last].Page,
                (int)Math.Ceiling(chunkText.Length / (double)options.CharsPerToken)));
        }

        return chunks;
    }

    /// <summary>Characters from the start of line <paramref name="first"/> to the end of line <paramref name="last"/>.</summary>
    private static int Length(List<Line> lines, int first, int last) => lines[last].ViewEnd - lines[first].ViewStart;

    /// <summary>The view's lines with text, each with its page and canonical extent.</summary>
    private static List<Line> Lines(TextView body, CanonicalText text)
    {
        var lines = new List<Line>();
        var view = body.Text;
        var i = 0;
        while (i < view.Length)
        {
            var lineStart = i;
            while (i < view.Length && view[i] is not (CanonicalText.LineSeparator or CanonicalText.PageSeparator))
            {
                i++;
            }

            AddLine(lines, body, text, lineStart, i);
            i++;
        }

        return lines;
    }

    private static void AddLine(List<Line> lines, TextView body, CanonicalText text, int start, int end)
    {
        int first = -1, last = -1;
        for (var k = start; k < end; k++)
        {
            var c = body.ToCanonical(k);
            if (c == TextView.Inserted || char.IsWhiteSpace(text.Text[c]))
            {
                continue;
            }

            first = first < 0 ? c : first;
            last = c;
        }

        if (first >= 0)
        {
            lines.Add(new Line(start, end, first, last + 1, PageOf(text, first)));
        }
    }

    private static int PageOf(CanonicalText text, int offset)
    {
        foreach (var page in text.Pages)
        {
            if (offset < page.CharEnd || page.PageNumber == text.Pages[^1].PageNumber)
            {
                return page.PageNumber;
            }
        }

        return 1;
    }

    private readonly record struct Line(int ViewStart, int ViewEnd, int CanonicalStart, int CanonicalEnd, int Page);
}

/// <param name="MaxTokens">The most text tokens in one chunk (about 2,000 by the design plan).</param>
/// <param name="OverlapTokens">How much of the previous chunk is repeated at the start of the next.</param>
/// <param name="CharsPerToken">The estimate used to turn characters into tokens.</param>
public sealed record ChunkingOptions(int MaxTokens = 2000, int OverlapTokens = 200, int CharsPerToken = 4)
{
    public static ChunkingOptions Default { get; } = new();

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxTokens, 50, nameof(MaxTokens));
        ArgumentOutOfRangeException.ThrowIfNegative(OverlapTokens, nameof(OverlapTokens));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(OverlapTokens, MaxTokens, nameof(OverlapTokens));
        ArgumentOutOfRangeException.ThrowIfLessThan(CharsPerToken, 1, nameof(CharsPerToken));
    }
}
