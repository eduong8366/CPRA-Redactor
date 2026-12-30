using System.Net;
using Redactor.Api.IntegrationTests.Infrastructure;

namespace Redactor.Api.IntegrationTests;

/// <summary>Who can call what. docs/api.md lists the expected role of each endpoint, and DocumentationTests compares the two.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class AuthorizationTests(ApiFactory factory)
{
    /// <summary>Every endpoint of the running application, so a new one is covered without being listed here.</summary>
    private IEnumerable<ApiEndpoint> Endpoints => ApiEndpoint.All(factory.Services);

    [Fact]
    public async Task Anonymous_callers_get_401_from_every_protected_endpoint()
    {
        using var client = factory.CreateApiClient();
        await client.EnsureAntiforgeryAsync();

        var open = await CallAsync(client, Endpoints.Where(e => e.Who != ApiEndpoint.Anyone), HttpStatusCode.Unauthorized);

        open.ShouldBeEmpty();
    }

    [Fact]
    public async Task Staff_get_403_from_every_supervisor_endpoint()
    {
        using var client = await factory.CreateStaffClientAsync();

        var open = await CallAsync(client, Endpoints.Where(e => e.Who == ApiEndpoint.Supervisor), HttpStatusCode.Forbidden);

        open.ShouldBeEmpty();
    }

    /// <summary>Calls each endpoint and returns the ones that did not answer as expected.</summary>
    private static async Task<List<string>> CallAsync(TestApiClient client, IEnumerable<ApiEndpoint> endpoints, HttpStatusCode expected)
    {
        var list = endpoints.ToList();
        list.ShouldNotBeEmpty();
        var unexpected = new List<string>();
        foreach (var endpoint in list)
        {
            using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), new Uri(endpoint.SamplePath, UriKind.Relative));
            if (endpoint.Method is "POST" or "PUT" or "PATCH")
            {
                request.Content = endpoint.TakesForm ? new MultipartFormDataContent() : System.Net.Http.Json.JsonContent.Create(new { });
            }

            using var response = await client.Http.SendAsync(request);
            if (response.StatusCode != expected)
            {
                unexpected.Add($"{endpoint.Method} {endpoint.Path}: {(int)response.StatusCode}");
            }
        }

        return unexpected;
    }

    [Theory]
    [InlineData("/api/v1/audit")]
    [InlineData("/api/v1/audit/verify-chain")]
    [InlineData("/api/v1/llm/usage")]
    public async Task Supervisors_can_call_supervisor_endpoints(string path)
    {
        using var client = await factory.CreateSupervisorClientAsync();

        (await client.GetAsync(path)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Supervisors_can_also_work_on_requests()
    {
        using var client = await factory.CreateSupervisorClientAsync();

        var response = await client.PostAsync("/api/v1/requests", new { description = "Fleet maintenance logs.", receivedDate = "2026-12-01" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Mutating_request_without_antiforgery_header_is_rejected_even_when_signed_in()
    {
        using var client = await factory.CreateStaffClientAsync();
        client.SendXsrfHeader = false;

        var response = await client.PostAsync("/api/v1/requests", new { description = "Anything.", receivedDate = "2026-12-01" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
