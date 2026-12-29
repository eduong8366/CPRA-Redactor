using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Redactor.Application.Common;
using Redactor.Application.Detection;
using Redactor.Detection;
using Redactor.Detection.Contextual;
using Redactor.Detection.Text;
using Redactor.Infrastructure.Documents;
using Redactor.Infrastructure.Llm;

namespace Redactor.Eval.Tests;

/// <summary>
/// The AI pipeline's plumbing on the real synthetic documents (dev split): chunk boundaries and locating, not
/// model quality. The Fake provider's fixture lists the dev values, so every one of them must come back as a
/// suggestion over its exact characters, wrapped, hyphen-broken and page-spanning ones included.
/// </summary>
public sealed class ContextualDatasetTests
{
    private static readonly string RepositoryRoot =
        Dataset.FindRepositoryRoot(AppContext.BaseDirectory) ?? throw new InvalidOperationException("Repository root not found.");

    private static readonly Dataset Data = Dataset.Open(Path.Combine(RepositoryRoot, "data", "synthetic"));

    private static readonly string[] FixtureCategories = [Categories.PersonName, Categories.HomeAddress, Categories.Medical];

    public static TheoryData<int, int> ChunkSizes => new() { { 2000, 200 }, { 120, 40 } };

    [Theory]
    [MemberData(nameof(ChunkSizes))]
    public void Every_labeled_value_lies_whole_inside_at_least_one_chunk(int maxTokens, int overlapTokens)
    {
        var extractor = new PdfPigExtractor();
        var labels = Data.Labels("dev").ToLookup(l => l.DocumentId, StringComparer.Ordinal);
        var outside = new List<string>();
        var multiChunk = 0;

        foreach (var doc in Data.Manifest.Documents.Where(d => d.Split == "dev"))
        {
            var text = extractor.Extract(File.ReadAllBytes(Data.PdfPath(doc)));
            var chunks = TextChunker.Chunk(PageFurniture.BodyView(new TextLayout(text)), text, new ChunkingOptions(maxTokens, overlapTokens));
            multiChunk += chunks.Count > 1 ? 1 : 0;
            outside.AddRange(labels[doc.Id]
                .Where(l => !chunks.Any(c => l.Segments.All(s => c.Range.Start <= s.Start && s.End <= c.Range.End)))
                .Select(l => l.LabelId));
        }

        outside.ShouldBeEmpty();
        if (maxTokens < 500)
        {
            multiChunk.ShouldBe(70, "small chunks split every document");
        }
    }

    [Fact]
    public async Task The_fake_provider_locates_every_fixture_value_on_its_exact_characters()
    {
        var detector = new ChatContextualDetector(
            FixtureChatClient.FromFile(Path.Combine(RepositoryRoot, "data", "llm", "fake-findings.json")),
            new NoCache(),
            new NoBudget(),
            new Clock(),
            Options.Create(new LlmOptions { Provider = LlmProvider.Fake }),
            NullLogger<ChatContextualDetector>.Instance);
        var extractor = new PdfPigExtractor();
        var labels = Data.Labels("dev").Where(l => l.Sensitive && FixtureCategories.Contains(l.Category)).ToLookup(l => l.DocumentId, StringComparer.Ordinal);
        var missed = new List<string>();
        var incomplete = new List<string>();

        foreach (var doc in Data.Manifest.Documents.Where(d => d.Split == "dev"))
        {
            var text = extractor.Extract(File.ReadAllBytes(Data.PdfPath(doc)));
            var result = await detector.DetectAsync(new ContextualDetectionRequest(null, text, PageFurniture.BodyView(new TextLayout(text))));
            if (result.Incomplete)
            {
                incomplete.Add(doc.Id);
                continue;
            }

            foreach (var label in labels[doc.Id])
            {
                var covered = result.Spans.Any(s => s.Category == label.Category && label.Segments.All(g => s.Segments.Any(r => r.Start <= g.Start && g.End <= r.End)));
                if (!covered)
                {
                    missed.Add($"{label.LabelId} ({label.Category}, {string.Join(",", label.Tags)})");
                }
            }
        }

        missed.ShouldBeEmpty();

        // The fixture makes the medical letter dev-008 fail on purpose, to show the AI-incomplete banner.
        incomplete.ShouldBe(["dev-008"]);
    }

    private sealed class NoCache : ILlmCache
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task SetAsync(string key, string reply, int inputTokens, int outputTokens, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoBudget : ILlmBudget
    {
        public Task<bool> TryReserveAsync(int tokens, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task SettleAsync(int reserved, int used, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<LlmUsageDto>> RecentAsync(int days, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<LlmUsageDto>>([]);
    }

    private sealed class Clock : IAgencyClock
    {
        public DateTime UtcNow => DateTime.UtcNow;

        public DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    }
}
