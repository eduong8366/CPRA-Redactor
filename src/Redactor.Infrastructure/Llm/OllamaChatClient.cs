using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace Redactor.Infrastructure.Llm;

/// <summary>
/// A minimal <see cref="IChatClient"/> for Ollama's <c>/api/chat</c>: one non-streaming request with the JSON
/// schema as <c>format</c> (structured output), temperature and token limits as options, and the prompt and
/// reply token counts as usage. Written here instead of using a client library so the Microsoft.Extensions.AI
/// version stays on the .NET 10 line (ADR 0012). Resilience (timeouts, retries honoring Retry-After, the
/// circuit breaker) sits in the <see cref="HttpClient"/> pipeline, configured in <see cref="LlmServices"/>.
/// </summary>
public sealed class OllamaChatClient(HttpClient http, string model, int contextTokens, bool think = false) : IChatClient
{
    public const string ProviderName = "ollama";

    private readonly ChatClientMetadata metadata = new(ProviderName, http.BaseAddress, model);

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var body = new JsonObject
        {
            ["model"] = options?.ModelId ?? model,
            ["stream"] = false,

            // Reasoning models think by default, which would use up the reply's token limit before the JSON starts.
            ["think"] = think,
            ["messages"] = new JsonArray(messages.Select(m => (JsonNode)new JsonObject
            {
                ["role"] = m.Role.Value,
                ["content"] = m.Text,
            }).ToArray()),
            ["options"] = Options(options),
        };

        if (options?.ResponseFormat is ChatResponseFormatJson { Schema: { } schema })
        {
            body["format"] = JsonNode.Parse(schema.GetRawText());
        }
        else if (options?.ResponseFormat is ChatResponseFormatJson)
        {
            body["format"] = "json";
        }

        using var response = await http.PostAsJsonAsync(new Uri("api/chat", UriKind.Relative), body, cancellationToken);
        response.EnsureSuccessStatusCode();
        var reply = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken)
            ?? throw new InvalidDataException("Ollama returned an empty body.");

        var content = reply["message"]?["content"]?.GetValue<string>() ?? string.Empty;
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, content))
        {
            ModelId = reply["model"]?.GetValue<string>() ?? model,
            Usage = new UsageDetails
            {
                InputTokenCount = reply["prompt_eval_count"]?.GetValue<long>(),
                OutputTokenCount = reply["eval_count"]?.GetValue<long>(),
            },
        };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The AI detector does not stream.");

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(metadata) ? metadata
            : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
            : null;
    }

    public void Dispose()
    {
        // The HttpClient belongs to the factory.
    }

    private JsonObject Options(ChatOptions? options)
    {
        var result = new JsonObject { ["num_ctx"] = contextTokens };
        if (options?.Temperature is { } temperature)
        {
            result["temperature"] = temperature;
        }

        if (options?.MaxOutputTokens is { } maxTokens)
        {
            result["num_predict"] = maxTokens;
        }

        if (options?.Seed is { } seed)
        {
            result["seed"] = seed;
        }

        return result;
    }
}
