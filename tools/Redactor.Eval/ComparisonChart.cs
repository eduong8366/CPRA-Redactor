using System.Globalization;
using System.Text;

namespace Redactor.Eval;

/// <summary>
/// A bar chart (SVG) of recall by category, rules alone against rules plus AI. The bars are labeled with their
/// values and told apart by position and legend as well as color; the report's tables hold the same numbers.
/// </summary>
internal static class ComparisonChart
{
    private const int Width = 760;
    private const int Left = 230;
    private const int PlotWidth = 440;
    private const int Top = 92;
    private const int RowHeight = 48;
    private const int BarHeight = 14;

    public static string Write(LlmEvalReport report)
    {
        var rows = report.RulesOnly.Categories
            .Select(c => (c.Name, c.Metrics.Labels, Rules: c.Metrics.Recall, Ai: report.Over(s => s.Categories.Single(x => x.Code == c.Code).Metrics.Recall)))
            .Where(r => r.Labels > 0)
            .Prepend(("All categories", report.RulesOnly.AllCategories.Labels, report.RulesOnly.AllCategories.Recall, report.Over(s => s.AllCategories.Recall)))
            .ToList();
        var bottom = Top + (rows.Count * RowHeight);
        var height = bottom + 40;
        var svg = new StringBuilder();
        Line(svg, $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {Width} {height}" width="{Width}" height="{height}" role="img" aria-labelledby="title desc" font-family="system-ui, 'Segoe UI', sans-serif" font-size="13">""");
        Line(svg, $"""<title id="title">Recall by category on the {report.Run.Split} split: rules only and rules plus AI</title>""");
        var words = rows.Select(r => $"{r.Item1}: {Percent(r.Item3 ?? 0)} with rules only, {Percent(r.Item4?.Mean ?? 0)} with rules plus AI");
        Line(svg, $"""<desc id="desc">{string.Join("; ", words)}.</desc>""");
        Line(svg, $"""<rect width="{Width}" height="{height}" fill="#ffffff"/>""");
        Line(svg, $"""<text x="20" y="28" font-size="16" font-weight="600" fill="#191919">Share of sensitive values found (recall)</text>""");
        Line(svg, $"""<text x="20" y="48" fill="#666666">{report.Run.Split} split, {report.Llm.Model}, mean of {report.Runs.Count} {(report.Runs.Count == 1 ? "run" : "runs")}; number of values in parentheses</text>""");
        Line(svg, $"""<rect x="20" y="62" width="12" height="12" rx="2" fill="#257de0"/><text x="38" y="73" fill="#666666">Rules only (upper bar)</text>""");
        Line(svg, $"""<rect x="200" y="62" width="12" height="12" rx="2" fill="#f47230"/><text x="218" y="73" fill="#666666">Rules plus AI (lower bar)</text>""");
        foreach (var tick in new[] { 0, 25, 50, 75, 100 })
        {
            var x = Left + (PlotWidth * tick / 100);
            Line(svg, $"""<path d="M{x} {Top}V{bottom}" stroke="{(tick == 0 ? "#c2c2c2" : "#e7e7e7")}"/><text x="{x}" y="{bottom + 20}" text-anchor="middle" fill="#666666">{tick}%</text>""");
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var (name, labels, rules, ai) = rows[i];
            var y = Top + (i * RowHeight) + 9;
            Line(svg, $"""<text x="{Left - 10}" y="{y + 19}" text-anchor="end" fill="#191919"{(i == 0 ? " font-weight=\"600\"" : string.Empty)}>{name} ({labels})</text>""");
            Bar(svg, y, rules ?? 0, "#257de0");
            Bar(svg, y + BarHeight + 2, ai?.Mean ?? 0, "#f47230");
        }

        svg.AppendLine("</svg>");
        return svg.ToString().ReplaceLineEndings("\n");
    }

    private static void Bar(StringBuilder svg, int y, double value, string color)
    {
        var width = value * PlotWidth;
        if (width >= 4)
        {
            Line(svg, $"""<path d="M{Left} {y}h{width - 4:0.#}a4 4 0 0 1 4 4v{BarHeight - 8}a4 4 0 0 1 -4 4h-{width - 4:0.#}z" fill="{color}"/>""");
        }

        Line(svg, $"""<text x="{Left + width + 6:0.#}" y="{y + 11}" font-size="12" fill="#191919">{Percent(value)}</text>""");
    }

    private static string Percent(double value) => (value * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static void Line(StringBuilder svg, FormattableString text) => svg.AppendLine(text.ToString(CultureInfo.InvariantCulture));
}
