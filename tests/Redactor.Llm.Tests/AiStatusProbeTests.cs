using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Redactor.Application.Detection;
using Redactor.Infrastructure.Llm;

namespace Redactor.Llm.Tests;

public sealed class AiStatusProbeTests
{
    private const string Installed = """{"models": [{"name": "qwen3:8b"}, {"name": "mistral:latest"}]}""";

    [Theory]
    [InlineData(LlmProvider.None, AiAvailability.Off)]
    [InlineData(LlmProvider.Fake, AiAvailability.SampleAnswers)]
    public async Task Providers_without_a_service_are_not_called(LlmProvider provider, AiAvailability expected)
    {
        var status = await Probe(provider, "", () => throw new InvalidOperationException("No call expected.")).CheckAsync();

        status.Availability.ShouldBe(expected);
        status.Model.ShouldBeNull();
    }

    [Theory]
    [InlineData("qwen3:8b", AiAvailability.Ready)]
    [InlineData("mistral", AiAvailability.Ready)]
    [InlineData("qwen3:14b", AiAvailability.ModelNotFound)]
    [InlineData("qwen3", AiAvailability.ModelNotFound)]
    public async Task Ollama_is_ready_only_with_the_configured_model(string model, AiAvailability expected)
    {
        var status = await Probe(LlmProvider.Ollama, model, () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(Installed, Encoding.UTF8, "application/json"),
        }).CheckAsync();

        status.Availability.ShouldBe(expected);
        status.Model.ShouldBe(model);
    }

    [Fact]
    public async Task Ollama_that_refuses_or_fails_is_unreachable()
    {
        var refused = await Probe(LlmProvider.Ollama, "qwen3:8b", () => throw new HttpRequestException("refused")).CheckAsync();
        var broken = await Probe(LlmProvider.Ollama, "qwen3:8b", () => new HttpResponseMessage(HttpStatusCode.InternalServerError)).CheckAsync();

        refused.Availability.ShouldBe(AiAvailability.Unreachable);
        broken.Availability.ShouldBe(AiAvailability.Unreachable);
    }

    private static AiStatusProbe Probe(LlmProvider provider, string model, Func<HttpResponseMessage> respond) =>
        new(new Factory(respond), Options.Create(new LlmOptions { Provider = provider, Model = model }));

    private sealed class Factory(Func<HttpResponseMessage> respond) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            name.ShouldBe(AiStatusProbe.HttpClientName);
            return new HttpClient(new Handler(respond)) { BaseAddress = new Uri("http://ollama.test") };
        }
    }

    private sealed class Handler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond());
    }
}
