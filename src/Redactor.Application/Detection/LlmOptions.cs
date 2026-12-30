namespace Redactor.Application.Detection;

public enum LlmProvider
{
    /// <summary>No AI detection: the rules run alone.</summary>
    None = 0,

    /// <summary>Answers from a fixture file of findings; free and deterministic, for tests and offline demos.</summary>
    Fake = 1,

    /// <summary>A local model served by Ollama: free local runs.</summary>
    Ollama = 2,
}

/// <summary>The AI detector (section <c>Llm</c>).</summary>
public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    public LlmProvider Provider { get; set; } = LlmProvider.None;

    /// <summary>The model name sent to the provider and recorded on each run, such as <c>qwen3:8b</c>.</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Text tokens in one chunk (the prompt and the reply come on top).</summary>
    public int ChunkTokens { get; set; } = 2000;

    public int OverlapTokens { get; set; } = 200;

    /// <summary>The largest reply asked for (a dense four-page document needs more than 2,000); also reserved from the budget before each call.</summary>
    public int MaxOutputTokens { get; set; } = 4000;

    /// <summary>The most tokens (prompt and reply) one document may use. Chunks past it are not sent.</summary>
    public int MaxTokensPerDocument { get; set; } = 150_000;

    /// <summary>The most tokens all documents together may use in one agency day.</summary>
    public long DailyTokenBudget { get; set; } = 2_000_000;

    /// <summary>Replies are reused for the same chunk text, prompt version and model.</summary>
    public bool CacheEnabled { get; set; } = true;

    /// <summary>US dollars per million prompt tokens, for the estimated cost on each run (0 for local models).</summary>
    public decimal InputCostPerMillionTokens { get; set; }

    public decimal OutputCostPerMillionTokens { get; set; }

    public OllamaOptions Ollama { get; set; } = new();

    public FakeLlmOptions Fake { get; set; } = new();
}

public sealed class OllamaOptions
{
    public Uri BaseUrl { get; set; } = new("http://localhost:11434");

    /// <summary>One attempt; a local model on a CPU can take minutes for a chunk.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>All attempts of one call together, retries and their waits included.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromMinutes(8);

    /// <summary>Retries after a failed attempt (timeout, 429, 5xx, refused connection), with exponential backoff.</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>The first backoff; a Retry-After header from the server is used instead when present.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The model's context window; Ollama's default (2,048 to 4,096) is too small for a chunk and the prompt.</summary>
    public int ContextTokens { get; set; } = 8192;

    /// <summary>Lets a reasoning model think before it answers. Thinking tokens count against <see cref="LlmOptions.MaxOutputTokens"/>.</summary>
    public bool Think { get; set; }
}

public sealed class FakeLlmOptions
{
    /// <summary>A JSON file of findings (relative paths are from the working folder).</summary>
    public string FixturePath { get; set; } = string.Empty;
}
