using Redactor.Detection.Contextual;
using Redactor.Detection.Rules;
using Redactor.Detection.Text;
using static Redactor.Detection.Tests.Doc;

namespace Redactor.Detection.Tests;

public sealed class RepeatFinderTests
{
    private static List<string> Found(CanonicalText text, string category, string value)
    {
        var body = PageFurniture.BodyView(new TextLayout(text));
        var first = SpanLocator.Locate(body, value);
        first.Found.ShouldBeTrue();
        var span = new DetectedSpan(category, first.Segments, 0.8, ContextualPrompt.DetectorId, "AI: a private person.");

        var merged = SpanMerger.Merge(RepeatFinder.WithRepeats(body, [span]));

        merged.ShouldAllBe(s => s.Category == category && s.DetectorId == span.DetectorId && s.Reason == span.Reason);
        return merged.Select(s => string.Join('|', s.Segments.Select(g => text.Text[g.Start..g.End].Replace('\n', ' ')))).ToList();
    }

    [Fact]
    public void Every_repeat_of_a_value_is_added_once_on_any_page()
    {
        var text = Pages(["Dana Whitfield called.", "Staff met Dana Whitfield."], ["Signed: Dana", "Whitfield"]);

        Found(text, Categories.PersonName, "Dana Whitfield").ShouldBe(["Dana Whitfield", "Dana Whitfield", "Dana Whitfield"]);
    }

    [Fact]
    public void A_family_name_used_alone_is_a_repeat_but_part_of_a_word_or_lower_case_is_not()
    {
        var text = Lines("Lavinia Price reported it.", "Price said the price was fair.", "Mr. Pricewell disagreed with Price's account.");

        Found(text, Categories.PersonName, "Lavinia Price").ShouldBe(["Lavinia Price", "Price", "Price"]);
    }

    [Fact]
    public void A_hyphenated_family_name_is_searched_whole_and_a_short_one_is_not_searched_alone()
    {
        Found(Lines("Omar Hernandez-Reyes left.", "Hernandez-Reyes returned. Reyes Street is closed."), Categories.PersonName, "Omar Hernandez-Reyes")
            .ShouldBe(["Omar Hernandez-Reyes", "Hernandez-Reyes"]);
        Found(Lines("Amy Ng left.", "Ng returned."), Categories.PersonName, "Amy Ng").ShouldBe(["Amy Ng"]);
    }

    [Fact]
    public void Only_names_are_shortened()
    {
        Found(Lines("Treated for chronic asthma.", "The asthma clinic is closed."), Categories.Medical, "chronic asthma").ShouldBe(["chronic asthma"]);
    }
}
