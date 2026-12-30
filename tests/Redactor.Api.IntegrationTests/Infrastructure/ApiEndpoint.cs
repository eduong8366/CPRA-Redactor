using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Redactor.Domain.Security;

namespace Redactor.Api.IntegrationTests.Infrastructure;

/// <summary>An endpoint under <c>/api/v1</c> as the application registered it.</summary>
/// <param name="Path">The path after <c>/api/v1</c>, without route constraints, such as <c>/requests/{id}</c>.</param>
/// <param name="Who">Who may call it, in the words of docs/api.md.</param>
/// <param name="TakesForm">It takes a form (an upload) and does not match requests with a JSON body.</param>
public sealed partial record ApiEndpoint(string Method, string Path, string Who, bool TakesForm)
{
    public const string Anyone = "Anyone";
    public const string SignedIn = "Signed in";
    public const string Staff = "Staff";
    public const string Supervisor = "Supervisor";

    private const string Prefix = "/api/v1";

    /// <summary>A path that matches the route; the item need not exist.</summary>
    public string SamplePath => Prefix + Parameter().Replace(Path, m => m.Value == "{date}" ? "2027-01-18" : "1");

    public static IReadOnlyList<ApiEndpoint> All(IServiceProvider services) =>
        services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith(Prefix + "/", StringComparison.Ordinal) == true)
            .SelectMany(e => e.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(method => new ApiEndpoint(
                method,
                Constraint().Replace(e.RoutePattern.RawText![Prefix.Length..], "}").TrimEnd('/'),
                WhoMayCall(e),
                e.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("multipart/form-data") == true)))
            .ToList();

    private static string WhoMayCall(RouteEndpoint endpoint)
    {
        var rules = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        if (rules.Count == 0 || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return Anyone;
        }

        // The policies are named after the lowest role they let in; with several, all must pass.
        var policies = rules.Select(r => r.Policy).ToList();
        return policies.Contains(Roles.Supervisor) ? Supervisor : policies.Contains(Roles.Staff) ? Staff : SignedIn;
    }

    [GeneratedRegex(@":[^}]+\}")]
    private static partial Regex Constraint();

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();
}
