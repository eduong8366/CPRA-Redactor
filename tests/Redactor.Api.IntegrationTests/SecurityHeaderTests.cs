using Redactor.Api.IntegrationTests.Infrastructure;

namespace Redactor.Api.IntegrationTests;

[Collection(ApiTestGroup.Name)]
public sealed class SecurityHeaderTests(ApiFactory factory)
{
    [Theory]
    [InlineData("/api/v1/ping")]
    [InlineData("/api/v1/requests")] // 401
    [InlineData("/api/v1/does-not-exist")] // 404
    public async Task Every_response_carries_the_security_headers(string path)
    {
        using var client = factory.CreateApiClient();

        var response = await client.GetAsync(path);

        var policy = response.Headers.GetValues("Content-Security-Policy").Single().Split("; ");
        policy.ShouldContain("default-src 'self'");
        policy.ShouldContain("script-src 'self'");
        policy.ShouldContain("worker-src 'self'");
        policy.ShouldContain("object-src 'none'");
        policy.ShouldContain("frame-ancestors 'none'");
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
    }
}
