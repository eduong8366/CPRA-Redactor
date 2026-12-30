using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Polly.Timeout;
using Redactor.Application.Detection;
using Redactor.Detection;
using Redactor.Detection.Contextual;
using Redactor.Domain.Suggestions;
using Redactor.Infrastructure.Llm;

namespace Redactor.Llm.Tests;

public sealed class OllamaClientTests
{
    private const string OkBody = """
        {"model": "qwen3:8b", "message": {"role": "assistant", "content": "{\"findings\": []}"}, "done": true, "prompt_eval_count": 812, "eval_count": 9}
        """;

    /// <summary>The Ollama client through the same HttpClient pipeline as the application, with a fake server.</summary>
    private static (OllamaChatClient Client, FakeServer Server) Create(Func<int, HttpResponseMessage?> respond, Action<OllamaOptions>? configure = null)
    {
        var ollama = new OllamaOptions
        {
            BaseUrl = new Uri("http://ollama.test"),
            AttemptTimeout = TimeSpan.FromMilliseconds(300),
            TotalTimeout = TimeSpan.FromSeconds(10),
            MaxRetries = 2,
            RetryDelay = TimeSpan.FromMilliseconds(20),
        };
        configure?.Invoke(ollama);
        var server = new FakeServer(respond);
        var services = new ServiceCollection();
        services.AddHttpClient(LlmServices.OllamaHttpClient, c =>
            {
                c.BaseAddress = ollama.BaseUrl;
                c.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => server)
            .AddStandardResilienceHandler(o => LlmServices.ConfigureResilience(o, ollama));
        var http = services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient(LlmServices.OllamaHttpClient);
        return (new OllamaChatClient(http, "qwen3:8b", 8192), server);
    }

    private static ChatOptions Options() => new()
    {
        Temperature = 0,
        MaxOutputTokens = 2000,
        ResponseFormat = ChatResponseFormat.ForJsonSchema(System.Text.Json.JsonElement.Parse(ContextualPrompt.JsonSchema), ContextualPrompt.SchemaName),
    };

    private static ChatMessage[] Messages() => [new(ChatRole.System, "system"), new(ChatRole.User, "user")];

    [Fact]
    public async Task The_request_carries_the_schema_as_format_and_the_options_and_usage_is_read_back()
    {
        var (client, server) = Create(_ => Json(OkBody));

        var response = await client.GetResponseAsync(Messages(), Options());

        response.Text.ShouldBe("""{"findings": []}""");
        response.Usage!.InputTokenCount.ShouldBe(812);
        response.Usage.OutputTokenCount.ShouldBe(9);
        var body = server.Bodies.Single();
        server.Paths.Single().ShouldBe("/api/chat");
        body["model"]!.GetValue<string>().ShouldBe("qwen3:8b");
        body["stream"]!.GetValue<bool>().ShouldBeFalse();
        body["think"]!.GetValue<bool>().ShouldBeFalse();
        body["format"]!["required"]![0]!.GetValue<string>().ShouldBe("findings");
        body["options"]!["temperature"]!.GetValue<double>().ShouldBe(0);
        body["options"]!["num_predict"]!.GetValue<int>().ShouldBe(2000);
        body["options"]!["num_ctx"]!.GetValue<int>().ShouldBe(8192);
        body["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()).ShouldBe(["system", "user"]);
        client.GetService<ChatClientMetadata>()!.ProviderName.ShouldBe(OllamaChatClient.ProviderName);
    }

    [Fact]
    public async Task Too_many_requests_is_retried_after_the_retry_after_header()
    {
        var (client, server) = Create(attempt => attempt == 1 ? TooManyRequests(TimeSpan.FromSeconds(1)) : Json(OkBody));
        var timer = Stopwatch.StartNew();

        var response = await client.GetResponseAsync(Messages(), Options());

        response.Text.ShouldNotBeEmpty();
        server.Attempts.ShouldBe(2);
        timer.Elapsed.ShouldBeGreaterThan(TimeSpan.FromMilliseconds(900));
    }

    [Fact]
    public async Task A_server_that_keeps_failing_fails_the_call_after_the_retries()
    {
        var (client, server) = Create(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        await Should.ThrowAsync<HttpRequestException>(() => client.GetResponseAsync(Messages(), Options()));
        server.Attempts.ShouldBe(3);
    }

    [Fact]
    public async Task A_slow_attempt_times_out_and_is_retried()
    {
        // null: the fake server hangs until the attempt is cancelled.
        var (client, server) = Create(_ => null);

        await Should.ThrowAsync<TimeoutRejectedException>(() => client.GetResponseAsync(Messages(), Options()));
        server.Attempts.ShouldBe(3);
    }

    [Fact]
    public async Task Through_the_detector_a_provider_that_is_down_flags_the_document_instead_of_throwing()
    {
        var (client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var text = Docs.Pages(["Complainant: Dana Whitfield"]);

        var result = await Docs.Detector(client).DetectAsync(Docs.Request(text));

        result.Provider.ShouldBe(OllamaChatClient.ProviderName);
        result.Chunks.Single().Status.ShouldBe(ChunkStatus.CallFailed);
        result.Incomplete.ShouldBeTrue();
        result.FailedPages.ShouldBe([1]);
        result.FailureReasons.ShouldBe([AiFailureReason.NoAnswer]);
    }

    [Fact]
    public async Task A_model_that_was_never_pulled_is_reported_as_missing_without_retries()
    {
        var (client, server) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var result = await Docs.Detector(client).DetectAsync(Docs.Request(Docs.Pages(["Complainant: Dana Whitfield"])));

        server.Attempts.ShouldBe(1);
        result.FailureReasons.ShouldBe([AiFailureReason.ModelNotFound]);
    }

    [Fact]
    public async Task A_model_reply_with_findings_is_located_end_to_end()
    {
        var content = ScriptedChatClient.Reply((Categories.PersonName, "Dana Whitfield"));
        var body = new JsonObject { ["model"] = "qwen3:8b", ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content }, ["prompt_eval_count"] = 900, ["eval_count"] = 40 };
        var (client, _) = Create(_ => Json(body.ToJsonString()));
        var text = Docs.Pages(["Complainant: Dana Whitfield"]);

        var result = await Docs.Detector(client).DetectAsync(Docs.Request(text));

        result.Spans.Single().Category.ShouldBe(Categories.PersonName);
        result.InputTokens.ShouldBe(900);
        result.OutputTokens.ShouldBe(40);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage TooManyRequests(TimeSpan retryAfter)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(retryAfter);
        return response;
    }

    private sealed class FakeServer(Func<int, HttpResponseMessage?> respond) : HttpMessageHandler
    {
        private int attempts;

        public int Attempts => attempts;

        public List<JsonNode> Bodies { get; } = [];

        public List<string> Paths { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var attempt = Interlocked.Increment(ref attempts);
            Paths.Add(request.RequestUri!.AbsolutePath);
            Bodies.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!);
            var response = respond(attempt);
            if (response is null)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return response!;
        }
    }
}
