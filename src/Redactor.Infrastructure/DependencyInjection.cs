using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Redactor.Application.Audit;
using Redactor.Application.Common;
using Redactor.Application.Deadlines;
using Redactor.Application.Documents;
using Redactor.Application.Exports;
using Redactor.Application.Requests;
using Redactor.Application.Suggestions;
using Redactor.Application.Workflow;
using Redactor.Infrastructure.Audit;
using Redactor.Infrastructure.Common;
using Redactor.Infrastructure.Deadlines;
using Redactor.Infrastructure.Documents;
using Redactor.Infrastructure.Exports;
using Redactor.Infrastructure.Identity;
using Redactor.Infrastructure.Llm;
using Redactor.Infrastructure.Persistence;
using Redactor.Infrastructure.Requests;
using Redactor.Infrastructure.Suggestions;
using Redactor.Infrastructure.Workflow;

namespace Redactor.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Redactor";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not configured. See README: Run locally.");

        // No EnableRetryOnFailure: it requires wrapping the explicit transactions used by the audit log
        // in an execution strategy, and a local SQL Server has no transient network errors to retry.
        services.AddDbContext<RedactorDbContext>(options => options.UseSqlServer(connectionString));

        var timeZoneId = configuration["Agency:TimeZone"] ?? "America/Los_Angeles";
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IAgencyClock>(sp =>
            new AgencyClock(sp.GetRequiredService<TimeProvider>(), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)));

        services.Configure<DemoUsersOptions>(configuration.GetSection(DemoUsersOptions.SectionName));
        services.AddScoped<DatabaseInitializer>();

        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<IAuditReader, AuditReader>();
        services.AddScoped<IDeadlineService, DeadlineService>();
        services.AddScoped<IRecordsRequestService, RecordsRequestService>();
        services.AddScoped<ISuggestionService, SuggestionService>();
        services.Configure<WorkflowOptions>(configuration.GetSection(WorkflowOptions.SectionName));
        services.AddScoped<IWorkflowService, WorkflowService>();
        services.AddSingleton<IPdfRedactor, PdfSweepRedactor>();
        services.AddSingleton<IExportVerifier, ExportVerifier>();
        services.AddScoped<IExportService, ExportService>();

        AddDocuments(services, configuration);
        services.AddLlm(configuration);

        return services;
    }

    private static void AddDocuments(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<DocumentOptions>(configuration.GetSection(DocumentOptions.SectionName));
        services.Configure<ProcessingOptions>(configuration.GetSection(ProcessingOptions.SectionName));

        // Relative to the working folder, which is the API project's folder under dotnet run.
        var storageRoot = configuration["Storage:Root"] ?? Path.Combine(".storage", "documents");
        services.AddSingleton<IDocumentStore>(_ => new FileSystemDocumentStore(storageRoot));
        services.AddSingleton<IPdfExtractor, PdfPigExtractor>();
        services.AddSingleton<JobSignal>();

        services.AddScoped<DocumentService>();
        services.AddScoped<IDocumentService>(sp => sp.GetRequiredService<DocumentService>());
        services.AddScoped<DocumentJobProcessor>();
        services.AddHostedService<DocumentProcessingWorker>();
    }
}
