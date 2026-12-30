using Redactor.Domain.Documents;
using Redactor.Domain.Suggestions;
using Shouldly;

namespace Redactor.Domain.Tests;

/// <summary>Pages the AI detector missed must be confirmed as read before the review can be submitted.</summary>
public sealed class AiIncompleteTests
{
    private static readonly DateTime Now = new(2027, 1, 20, 18, 0, 0, DateTimeKind.Utc);

    private static Document Extracted(bool aiIncomplete)
    {
        var document = Document.Create(7, "memo.pdf", "documents/abc.pdf", new string('a', 64), 1234, 3, "user-1", Now, TimeSpan.FromDays(7));
        document.StartProcessing();
        document.CompleteExtraction(3, Now, aiIncomplete);
        return document;
    }

    [Fact]
    public void A_document_with_missed_pages_cannot_be_submitted_until_a_reviewer_confirms()
    {
        var document = Extracted(aiIncomplete: true);

        document.NeedsAiAcknowledgement.ShouldBeTrue();
        Should.Throw<WorkflowException>(() => document.Submit(0, "staff", Now)).Message.ShouldContain("AI detection did not check every page");

        document.AcknowledgeAiIncomplete("staff", Now).ShouldBeTrue();
        document.AiIncompleteAcknowledgedByUserId.ShouldBe("staff");
        document.AiIncompleteAcknowledgedAtUtc.ShouldBe(Now);
        document.NeedsAiAcknowledgement.ShouldBeFalse();

        document.Submit(0, "staff", Now);
        document.Status.ShouldBe(DocumentStatus.Submitted);
    }

    [Fact]
    public void Confirming_twice_changes_nothing()
    {
        var document = Extracted(aiIncomplete: true);
        document.AcknowledgeAiIncomplete("staff", Now);

        document.AcknowledgeAiIncomplete("other", Now.AddHours(1)).ShouldBeFalse();
        document.AiIncompleteAcknowledgedByUserId.ShouldBe("staff");
    }

    [Fact]
    public void A_complete_run_needs_no_confirmation_and_refuses_one()
    {
        var document = Extracted(aiIncomplete: false);

        document.NeedsAiAcknowledgement.ShouldBeFalse();
        Should.Throw<WorkflowException>(() => document.AcknowledgeAiIncomplete("staff", Now));
        document.Submit(0, "staff", Now);
    }

    [Fact]
    public void A_submitted_document_cannot_be_confirmed()
    {
        var document = Extracted(aiIncomplete: true);
        document.AcknowledgeAiIncomplete("staff", Now);
        document.Submit(0, "staff", Now);

        Should.Throw<WorkflowException>(() => document.AcknowledgeAiIncomplete("staff", Now));
    }

    [Fact]
    public void Processing_again_clears_the_flag_and_the_confirmation()
    {
        var document = Extracted(aiIncomplete: true);
        document.AcknowledgeAiIncomplete("staff", Now);

        document.Requeue();

        document.AiIncomplete.ShouldBeFalse();
        document.AiIncompleteAcknowledgedAtUtc.ShouldBeNull();
        document.StartProcessing();
        document.CompleteExtraction(3, Now, aiIncomplete: true);
        document.NeedsAiAcknowledgement.ShouldBeTrue();
    }

    [Fact]
    public void An_ai_run_records_its_statistics_and_sorted_pages()
    {
        var run = DetectionRun.CompletedLlm(
            5,
            "llm-1",
            "ollama",
            "qwen3:8b",
            new LlmRunStatistics(4, 3, 1, 1, 2400, 120, 0m, 2, [3, 2, 3], [1], [AiFailureReason.OverBudget, AiFailureReason.NoAnswer, AiFailureReason.OverBudget]),
            Now,
            Now.AddSeconds(30));

        run.Kind.ShouldBe(DetectionRunKind.Llm);
        run.Version.ShouldBe("llm-1");
        run.Incomplete.ShouldBeTrue();
        run.FailedPages.ShouldBe([2, 3]);
        run.UnlocatablePages.ShouldBe([1]);
        Should.Throw<ArgumentOutOfRangeException>(() => DetectionRun.CompletedLlm(5, "llm-1", "x", "y", new LlmRunStatistics(0, 1, 2, 0, 0, 0, null, 0, [], [], []), Now, Now));
    }
}
