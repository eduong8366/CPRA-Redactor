using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Redactor.Api.IntegrationTests.Infrastructure;
using Redactor.Application.Audit;
using Redactor.Infrastructure.Persistence;

namespace Redactor.Api.IntegrationTests;

/// <summary>Keeps the documentation true: it is compared with the application it describes.</summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class DocumentationTests(ApiFactory factory)
{
    private static readonly string Root = FindRoot();

    [Fact]
    public void The_api_page_lists_every_endpoint_and_who_may_call_it()
    {
        var documented = EndpointRow().Matches(Read("docs/api.md"))
            .Select(m => $"{m.Groups["method"].Value} {m.Groups["path"].Value} {m.Groups["who"].Value}");

        var actual = ApiEndpoint.All(factory.Services).Select(e => $"{e.Method} {e.Path} {e.Who}");

        documented.Order(StringComparer.Ordinal).ShouldBe(actual.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_database_page_shows_every_table_and_column()
    {
        var documented = Entity().Matches(Read("docs/db-diagram.md"))
            .SelectMany(m => m.Groups["columns"].Value
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => $"{m.Groups["table"].Value}.{line.Split(' ')[1]}{(line.Contains("\"nullable\"", StringComparison.Ordinal) ? "?" : "")}"));

        using var scope = factory.Services.CreateScope();
        var actual = scope.ServiceProvider.GetRequiredService<RedactorDbContext>().Model.GetEntityTypes()
            .Where(t => t.GetTableName()?.StartsWith("AspNet", StringComparison.Ordinal) == false)
            .SelectMany(t => t.GetProperties().Select(p =>
                $"{t.GetTableName()}.{p.GetColumnName(StoreObjectIdentifier.Table(t.GetTableName()!, t.GetSchema()))}{(p.IsNullable ? "?" : "")}"));

        documented.Order(StringComparer.Ordinal).ShouldBe(actual.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_audit_page_has_a_label_for_every_action()
    {
        var labels = Read("src/Redactor.Web/src/app/pages/audit/audit.service.ts");

        typeof(AuditActions).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetRawConstantValue()!)
            .Where(action => !labels.Contains($"'{action}':", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    [Fact]
    public void Links_between_the_pages_work()
    {
        var pages = Directory.GetFiles(Path.Combine(Root, "docs"), "*.md", SearchOption.AllDirectories)
            .Append(Path.Combine(Root, "README.md"));

        var broken = new List<string>();
        foreach (var page in pages)
        {
            foreach (var target in Link().Matches(File.ReadAllText(page)).Select(m => m.Groups["target"].Value))
            {
                if (target.Contains("://", StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = target.Split('#', 2);
                var file = parts[0].Length == 0 ? page : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(page)!, parts[0]));
                var found = (File.Exists(file) || Directory.Exists(file))
                    && (parts.Length == 1 || Heading().Matches(File.ReadAllText(file)).Any(h => Anchor(h.Groups["text"].Value) == parts[1]));
                if (!found)
                {
                    broken.Add($"{Path.GetRelativePath(Root, page)}: {target}");
                }
            }
        }

        broken.ShouldBeEmpty();
    }

    /// <summary>The anchor GitHub gives a heading.</summary>
    private static string Anchor(string heading) =>
        new(heading.Trim().ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').Select(c => c == ' ' ? '-' : c).ToArray());

    private static string Read(string path) => File.ReadAllText(Path.Combine(Root, path)).ReplaceLineEndings("\n");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Redactor.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found.");
    }

    [GeneratedRegex(@"^\| (?<method>[A-Z]+) \| `(?<path>[^`]+)` \| (?<who>[^|]+?) \|", RegexOptions.Multiline)]
    private static partial Regex EndpointRow();

    [GeneratedRegex(@"^    (?<table>\w+) \{\n(?<columns>[^}]*)\}", RegexOptions.Multiline)]
    private static partial Regex Entity();

    [GeneratedRegex(@"\]\((?<target>[^)\s]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"^#+ (?<text>[^\r\n]+)", RegexOptions.Multiline)]
    private static partial Regex Heading();
}
