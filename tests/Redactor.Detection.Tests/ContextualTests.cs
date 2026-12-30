using System.Text.Json;
using Redactor.Detection.Contextual;
using Redactor.Detection.Text;
using static Redactor.Detection.Tests.Doc;

namespace Redactor.Detection.Tests;

public sealed class ChunkerTests
{
    private static ChunkingOptions Small(int maxTokens = 50, int overlap = 10) => new(maxTokens, overlap, CharsPerToken: 4);

    [Fact]
    public void A_short_document_is_one_chunk_covering_every_page()
    {
        var text = Pages(["Resident: Dana Whitfield", "Complaint about noise"], ["Second page line"]);
        var body = PageFurniture.BodyView(new TextLayout(text));

        var chunks = TextChunker.Chunk(body, text);

        chunks.Count.ShouldBe(1);
        chunks[0].FirstPage.ShouldBe(1);
        chunks[0].LastPage.ShouldBe(2);
        chunks[0].Text.ShouldBe(body.Text.Replace('\f', '\n'));
        chunks[0].Range.ShouldBe(new CharRange(0, text.Text.Length));
        chunks[0].EstimatedTokens.ShouldBe((int)Math.Ceiling(body.Text.Length / 4.0));
    }

    [Fact]
    public void Whole_pages_are_kept_together_and_the_next_chunk_repeats_the_end_of_the_previous_one()
    {
        // Each page is about 110 characters, so two do not fit in 50 tokens (200 characters): one page per chunk.
        // The words differ by page: lines repeated on every page would be taken for running headers.
        static string[] Page(string name) => [$"The {name} page starts with this line", $"The {name} page goes on here a while", $"And the {name} page ends with this"];
        var text = Pages(Page("first"), Page("second"), Page("third"));
        var body = PageFurniture.BodyView(new TextLayout(text));

        var chunks = TextChunker.Chunk(body, text, Small());

        chunks.Select(c => (c.FirstPage, c.LastPage)).ShouldBe([(1, 1), (2, 2), (3, 3)]);
        chunks[1].Text.ShouldStartWith("And the first page ends with this\n");
        chunks[1].Range.Start.ShouldBeLessThan(text.Pages[1].CharStart);
        chunks[0].Range.End.ShouldBe(text.Pages[0].CharEnd);
        chunks[^1].Range.End.ShouldBe(text.Text.Length);
    }

    [Fact]
    public void A_page_too_long_for_one_chunk_is_split_between_lines()
    {
        var lines = Enumerable.Range(1, 12).Select(i => $"Line number {i:00} of a long page").ToArray();
        var text = Pages(lines);
        var body = PageFurniture.BodyView(new TextLayout(text));

        var chunks = TextChunker.Chunk(body, text, Small(overlap: 0));

        chunks.Count.ShouldBeGreaterThan(1);
        chunks.ShouldAllBe(c => c.Text.Length <= 200);
        chunks.ShouldAllBe(c => c.FirstPage == 1 && c.LastPage == 1);
        string.Join("\n", chunks.Select(c => c.Text)).ShouldBe(body.Text);
    }

    [Fact]
    public void Running_headers_and_footers_are_left_out_of_the_chunk_text()
    {
        var text = Pages(
            ["City of Testville", "Resident Dana Whitfield called", "Page 1 of 2"],
            ["City of Testville", "She called again on Monday", "Page 2 of 2"]);
        var body = PageFurniture.BodyView(new TextLayout(text));

        var chunk = TextChunker.Chunk(body, text).Single();

        chunk.Text.ShouldBe("Resident Dana Whitfield called\nShe called again on Monday");
    }

    [Fact]
    public void Options_are_checked()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new ChunkingOptions(100, 100).Validate());
        Should.Throw<ArgumentOutOfRangeException>(() => new ChunkingOptions(10).Validate());
    }
}

public sealed class ContextualPromptTests
{
    [Fact]
    public void The_schema_is_strict_and_lists_every_category()
    {
        using var schema = JsonDocument.Parse(ContextualPrompt.JsonSchema);
        var item = schema.RootElement.GetProperty("properties").GetProperty("findings").GetProperty("items");

        schema.RootElement.GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        item.GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        item.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(item.GetProperty("properties").EnumerateObject().Select(p => p.Name), ignoreOrder: true);
        item.GetProperty("properties").GetProperty("category").GetProperty("enum").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(Categories.All.Select(c => c.Code), ignoreOrder: true);
    }

    [Fact]
    public void The_user_message_carries_the_pages_and_the_text_can_be_read_back()
    {
        var chunk = new TextChunk(0, "Dana Whitfield\nlives here", new CharRange(0, 25), 2, 3, 7);

        var message = ContextualPrompt.UserMessage(chunk);

        message.ShouldContain("pages 2 to 3");
        ContextualPrompt.ChunkTextOf(message).ShouldBe(chunk.Text);
        ContextualPrompt.ChunkTextOf("no markers").ShouldBeNull();
    }

    [Fact]
    public void The_system_prompt_names_every_category_and_the_released_cases()
    {
        foreach (var category in Categories.All)
        {
            ContextualPrompt.SystemPrompt.ShouldContain(category.Code + ":");
        }

        ContextualPrompt.SystemPrompt.ShouldContain("acting in their role");
        ContextualPrompt.SystemPrompt.ShouldContain("Do not repeat the value");
    }
}

public sealed class ContextualResponseTests
{
    private const string Valid = """
        {"findings": [
          {"category": "PERSON_NAME", "text": " Dana Whitfield ", "context_before": "Resident:", "whose": "private", "reason": "A resident who complained.", "confidence": 0.92},
          {"category": "MEDICAL", "text": "asthma", "context_before": null, "whose": "private", "reason": "A health condition.", "confidence": 0.8}
        ]}
        """;

    [Fact]
    public void A_valid_reply_is_parsed_and_values_are_trimmed()
    {
        var parsed = ContextualResponse.Parse(Valid);

        parsed.Usable.ShouldBeTrue();
        parsed.Findings.Count.ShouldBe(2);
        parsed.Findings[0].ShouldBe(new ContextualFinding("PERSON_NAME", "Dana Whitfield", "Resident:", "A resident who complained.", 0.92));
        parsed.Findings[1].ContextBefore.ShouldBeNull();
    }

    [Fact]
    public void A_code_fence_around_the_json_is_tolerated()
    {
        ContextualResponse.Parse("```json\n" + Valid + "\n```").Findings.Count.ShouldBe(2);
    }

    [Fact]
    public void An_empty_list_is_a_valid_reply()
    {
        var parsed = ContextualResponse.Parse("""{"findings": []}""");

        parsed.Usable.ShouldBeTrue();
        parsed.Findings.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("Sure! Here are the findings: Dana Whitfield", "not valid JSON")]
    [InlineData("""{"findings": [{"category": "PERSON_NAME", "text": "Dana Whitfield"}]}""", "required")]
    [InlineData("""{"findings": [{"category": "NICKNAME", "text": "Dana", "context_before": null, "whose": "private", "reason": "x", "confidence": 0.5}]}""", "enum")]
    [InlineData("""{"findings": [{"category": "PHONE", "text": "555-0100", "context_before": null, "whose": "private", "reason": "x", "confidence": 1.5}]}""", "maximum")]
    [InlineData("""{"findings": [], "notes": "Dana Whitfield"}""", "additionalProperties")]
    [InlineData("""[{"category": "PHONE"}]""", "type")]
    public void Malformed_replies_are_refused_with_a_problem_that_does_not_quote_them(string reply, string expected)
    {
        var parsed = ContextualResponse.Parse(reply);

        parsed.Usable.ShouldBeFalse();
        parsed.Problem.ShouldNotBeNull();
        parsed.Problem.ShouldContain(expected);
        parsed.Problem.ShouldNotContain("Dana");
        parsed.Problem.ShouldNotContain("555");
        parsed.Findings.ShouldBeEmpty();
    }

    [Fact]
    public void Empty_and_overlong_values_are_dropped_one_by_one()
    {
        var reply = JsonSerializer.Serialize(new
        {
            findings = new object[]
            {
                new { category = "PERSON_NAME", text = "  ", context_before = (string?)null, whose = "private", reason = "x", confidence = 0.5 },
                new { category = "MEDICAL", text = new string('a', ContextualPrompt.MaxValueLength + 1), context_before = (string?)null, whose = "private", reason = "x", confidence = 0.5 },
                new { category = "EMAIL", text = "dana@example.com", context_before = (string?)null, whose = "private", reason = "x", confidence = 0.5 },
            },
        });

        var parsed = ContextualResponse.Parse(reply);

        parsed.Usable.ShouldBeTrue();
        parsed.Invalid.ShouldBe(2);
        parsed.Findings.Single().Text.ShouldBe("dana@example.com");
    }
}

public sealed class FindingLocatorTests
{
    private static (TextView Body, TextChunk Chunk, CanonicalText Text) Setup(params string[][] pages)
    {
        var text = Pages(pages);
        var body = PageFurniture.BodyView(new TextLayout(text));
        return (body, TextChunker.Chunk(body, text).Single(), text);
    }

    private static ContextualFinding Finding(string category, string value, string? context = null, string reason = "A private resident.", double confidence = 0.9) =>
        new(category, value, context, reason, confidence);

    [Fact]
    public void Located_values_become_offsets_with_the_detector_id_and_a_marked_reason()
    {
        var (body, chunk, text) = Setup(["Complainant: Dana Whitfield", "She has asthma and works nights"]);

        var located = FindingLocator.Locate(body, chunk, [Finding(Categories.PersonName, "Dana Whitfield"), Finding(Categories.Medical, "asthma", reason: "A health condition.")]);

        located.Unlocatable.ShouldBe(0);
        located.Spans.Select(s => Slice(text, s.Segments)).ShouldBe(["Dana Whitfield", "asthma"]);
        located.Spans[0].DetectorId.ShouldBe(ContextualPrompt.DetectorId);
        located.Spans[0].Reason.ShouldBe("AI: A private resident.");
        located.Spans[0].Confidence.ShouldBe(0.9);
    }

    [Fact]
    public void A_finding_the_model_doubts_or_says_is_not_private_is_left_out_and_is_not_unlocatable()
    {
        var (body, chunk, text) = Setup(["Records Unit: 916-555-0110", "Resident: Dana Whitfield"]);

        var located = FindingLocator.Locate(body, chunk,
        [
            Finding(Categories.Phone, "916-555-0110", confidence: 0),
            Finding(Categories.Phone, "916-555-0110") with { Whose = "agency" },
            Finding(Categories.PersonName, "Dana Whitfield", confidence: ContextualPrompt.MinConfidence),
        ]);

        located.Spans.Select(s => Slice(text, s.Segments)).ShouldBe(["Dana Whitfield"]);
        located.Unlocatable.ShouldBe(0);
    }

    [Fact]
    public void A_hallucinated_value_or_an_unknown_category_is_unlocatable()
    {
        var (body, chunk, _) = Setup(["Complainant: Dana Whitfield"]);

        var located = FindingLocator.Locate(body, chunk, [Finding(Categories.PersonName, "Jordan Mitchell"), Finding("NICKNAME", "Dana")]);

        located.Spans.ShouldBeEmpty();
        located.Unlocatable.ShouldBe(2);
    }

    [Fact]
    public void A_value_wrapped_across_lines_and_a_small_typo_are_still_found()
    {
        var (body, chunk, text) = Setup(["Mail to 7897 Willowbrook", "Drive, Riverbend, CA 95898 today"]);

        var located = FindingLocator.Locate(body, chunk,
        [
            Finding(Categories.HomeAddress, "7897 Willowbrook Drive, Riverbend, CA 95898"),
            Finding(Categories.HomeAddress, "7897 Wilowbrook Drive"),
        ]);

        located.Spans.Select(s => Slice(text, s.Segments)).ShouldBe(["7897 Willowbrook\nDrive, Riverbend, CA 95898", "7897 Willowbrook\nDrive"]);
        located.Fuzzy.ShouldBe(1);
    }

    [Fact]
    public void The_context_picks_the_right_repeat()
    {
        var (body, chunk, text) = Setup(["Inspector Lee visited.", "The tenant Lee said the heater was broken."]);

        var located = FindingLocator.Locate(body, chunk, [Finding(Categories.PersonName, "Lee", context: "The tenant")]);

        located.Spans.Single().Start.ShouldBe(text.Text.IndexOf("tenant Lee", StringComparison.Ordinal) + "tenant ".Length);
    }

    [Fact]
    public void A_value_outside_the_chunk_is_not_found_even_if_it_is_elsewhere_in_the_document()
    {
        var text = Lines("Dana Whitfield called", "about the fence");
        var body = PageFurniture.BodyView(new TextLayout(text));
        var secondLine = new TextChunk(1, "about the fence", new CharRange(22, text.Text.Length), 1, 1, 4);

        FindingLocator.Locate(body, secondLine, [Finding(Categories.PersonName, "Dana Whitfield")]).Unlocatable.ShouldBe(1);
    }

    [Theory]
    [InlineData("Dana Whitfield filed the complaint.")]
    [InlineData("Her number ends in 0123.")]
    [InlineData("   ")]
    public void A_reason_that_may_quote_the_document_is_replaced(string reason)
    {
        var (body, chunk, _) = Setup(["Complainant: Dana Whitfield"]);

        var located = FindingLocator.Locate(body, chunk, [Finding(Categories.PersonName, "Dana Whitfield", reason: reason)]);

        located.Spans.Single().Reason.ShouldBe("AI: looks like the name of a private person.");
    }

    [Fact]
    public void A_long_reason_is_cut()
    {
        var reason = FindingLocator.Reason(Finding(Categories.Medical, "asthma", reason: new string('x', 400)), []);

        reason.Length.ShouldBe("AI: ".Length + ContextualPrompt.MaxReasonLength);
        reason.ShouldEndWith("\u2026");
    }

    [Fact]
    public void Confidence_is_clamped()
    {
        var (body, chunk, _) = Setup(["Complainant: Dana Whitfield"]);

        FindingLocator.Locate(body, chunk, [Finding(Categories.PersonName, "Dana Whitfield", confidence: 3)]).Spans.Single().Confidence.ShouldBe(1);
    }
}

public sealed class SpanLocatorContextTests
{
    [Fact]
    public void A_context_that_starts_at_the_beginning_of_the_text_picks_the_second_repeat()
    {
        var text = Lines("Dana Whitfield called.", "Later Dana Whitfield wrote.");

        var location = SpanLocator.Locate(new TextLayout(text), "Dana Whitfield", "Dana Whitfield called. Later");

        location.Segments.Single().Start.ShouldBe(text.Text.LastIndexOf("Dana Whitfield", StringComparison.Ordinal));
        location.Candidates.ShouldBe(2);
    }
}
