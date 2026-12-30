using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Redactor.Api.IntegrationTests.Infrastructure;
using Redactor.Application.Exports;
using Redactor.Infrastructure.Exports;
using static Redactor.Api.IntegrationTests.WorkflowTests;

namespace Redactor.Api.IntegrationTests;

public enum EngineBehavior
{
    Works,

    /// <summary>Hands back the original, as an engine that missed everything would.</summary>
    RemovesNothing,

    /// <summary>Cannot process the file.</summary>
    Refuses,
}

/// <summary>The API with a redaction engine that a test can break.</summary>
public sealed class BrokenEngineApiFactory : ApiFactory
{
    protected override string DatabasePrefix => "RedactorExportTests";

    public EngineBehavior Engine { get; set; }

    public int StoredExports
    {
        get
        {
            var folder = Path.Combine(StorageRoot, "exports");
            return Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IPdfRedactor>(new BreakableRedactor(this)));
    }

    private sealed class BreakableRedactor(BrokenEngineApiFactory factory) : IPdfRedactor
    {
        private readonly PdfSweepRedactor inner = new();

        public string Engine => inner.Engine;

        public byte[] Redact(byte[] pdf, IReadOnlyList<RedactionBox> boxes) => factory.Engine switch
        {
            EngineBehavior.RemovesNothing => pdf,
            EngineBehavior.Refuses => throw new PdfRedactionException("This file cannot be redacted."),
            _ => inner.Redact(pdf, boxes),
        };
    }
}

/// <summary>The project's main promise: a file that was not redacted properly can never be downloaded.</summary>
public sealed class FailedExportTests(BrokenEngineApiFactory factory) : IClassFixture<BrokenEngineApiFactory>
{
    private const string Ssn = "123-45-6789";

    [Fact]
    public async Task An_export_that_still_holds_a_redacted_value_is_reported_and_never_offered()
    {
        using var staff = await factory.CreateStaffClientAsync();
        using var supervisor = await factory.CreateSupervisorClientAsync();
        var (documentId, list) = await ApprovedAsync(staff, supervisor);
        var ssnId = list.Suggestions.Single(s => s.Category == "SSN").Id;
        var storedBefore = factory.StoredExports;

        factory.Engine = EngineBehavior.RemovesNothing;
        var export = await PostCreatedAsync<ExportResponse>(supervisor, $"/api/v1/documents/{documentId}/exports");

        export.VerificationPassed.ShouldBeFalse();
        export.CanDownload.ShouldBeFalse();
        export.Sha256.ShouldBeNull();
        var leak = export.Report.Checks.Single(c => c.Id == "text.pdfpig");
        leak.Passed.ShouldBeFalse();
        leak.SuggestionIds.ShouldNotBeNull().ShouldContain(ssnId);
        export.Report.Checks.ShouldAllBe(c => !c.Detail.Contains(Ssn));

        // Nobody can get the file: it was not kept, and the document is not marked as exported.
        factory.StoredExports.ShouldBe(storedBefore);
        (await supervisor.GetAsync($"/api/v1/exports/{export.Id}/file")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await staff.GetJsonAsync<DocumentResponse>($"/api/v1/documents/{documentId}")).Status.ShouldBe("Approved");

        var audited = (await supervisor.GetJsonAsync<PagedResponse<AuditEventResponse>>($"/api/v1/audit?documentId={documentId}"))
            .Items.Single(e => e.Action == "export.create");
        audited.DetailsJson.ShouldContain("\"passed\":false");
        audited.DetailsJson.ShouldContain("text.pdfpig");
        audited.DetailsJson.ShouldNotContain(Ssn);
    }

    [Fact]
    public async Task A_file_the_engine_refuses_is_reported_and_can_be_exported_later()
    {
        using var staff = await factory.CreateStaffClientAsync();
        using var supervisor = await factory.CreateSupervisorClientAsync();
        var (documentId, _) = await ApprovedAsync(staff, supervisor);

        factory.Engine = EngineBehavior.Refuses;
        var refused = await PostCreatedAsync<ExportResponse>(supervisor, $"/api/v1/documents/{documentId}/exports");

        refused.VerificationPassed.ShouldBeFalse();
        refused.Report.Checks.ShouldHaveSingleItem().Id.ShouldBe("engine");
        (await supervisor.GetAsync($"/api/v1/exports/{refused.Id}/file")).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        factory.Engine = EngineBehavior.Works;
        var export = await PostCreatedAsync<ExportResponse>(supervisor, $"/api/v1/documents/{documentId}/exports");

        export.CanDownload.ShouldBeTrue();
        (await staff.GetAsync($"/api/v1/exports/{export.Id}/file")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_failed_export_does_not_withdraw_an_earlier_verified_one()
    {
        using var staff = await factory.CreateStaffClientAsync();
        using var supervisor = await factory.CreateSupervisorClientAsync();
        var (documentId, _) = await ApprovedAsync(staff, supervisor);
        var good = await PostCreatedAsync<ExportResponse>(supervisor, $"/api/v1/documents/{documentId}/exports");

        factory.Engine = EngineBehavior.RemovesNothing;
        var bad = await PostCreatedAsync<ExportResponse>(supervisor, $"/api/v1/documents/{documentId}/exports");

        (await staff.GetAsync($"/api/v1/exports/{bad.Id}/file")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await staff.GetAsync($"/api/v1/exports/{good.Id}/file")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Missing_files_are_explained_instead_of_failing()
    {
        using var staff = await factory.CreateStaffClientAsync();
        using var supervisor = await factory.CreateSupervisorClientAsync();
        var (documentId, _) = await ApprovedAsync(staff, supervisor);
        var export = await PostCreatedAsync<ExportResponse>(supervisor, $"/api/v1/documents/{documentId}/exports");

        Directory.Delete(factory.StorageRoot, recursive: true);

        (await staff.GetAsync($"/api/v1/exports/{export.Id}/file")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var again = await supervisor.PostAsync($"/api/v1/documents/{documentId}/exports");
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await again.Content.ReadAsStringAsync()).ShouldContain("original file is missing");
    }

    /// <summary>A reviewed and approved document, with a working engine to start from.</summary>
    private async Task<(int DocumentId, SuggestionListResponse List)> ApprovedAsync(TestApiClient staff, TestApiClient supervisor)
    {
        factory.Engine = EngineBehavior.Works;
        var decided = await DecidedAsync(staff);
        await PostOkAsync<WorkflowResponse>(staff, $"/api/v1/documents/{decided.DocumentId}/submit");
        await PostOkAsync<WorkflowResponse>(supervisor, $"/api/v1/documents/{decided.DocumentId}/approve", new { });
        return decided;
    }
}
