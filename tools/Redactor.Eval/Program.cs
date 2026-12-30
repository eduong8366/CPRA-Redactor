using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Redactor.Application.Detection;
using Redactor.Infrastructure.Llm;

namespace Redactor.Eval;

/// <summary>
/// Measures detection on the synthetic dataset and writes Markdown and JSON reports.
/// <code>
/// dotnet run --project tools/Redactor.Eval -- [--split dev] [--name rules-only-dev] [--dir data/synthetic] [--out docs/eval]
/// dotnet run --project tools/Redactor.Eval -- --mode rules+llm --provider ollama --model &lt;tag&gt; [--runs 3]
/// </code>
/// The test split is held out for the final measurement (S11) and needs <c>--allow-test</c>.
/// </summary>
internal static class Program
{
    private const string Usage = """
        Usage: [--split dev] [--name <report name>] [--dir <dataset dir>] [--out <report dir>] [--allow-test]
          --split       dev (default) or test. The test split is held out; running on it needs --allow-test.
          --name        Report file name without extension (default: rules-only-<split>).
          --dir         Dataset directory (default: data/synthetic in the repository).
          --out         Report directory (default: docs/eval in the repository).
          --mode        rules-only (default) or rules+llm, which adds the AI detector and also scores the rules alone.
        With --mode rules+llm:
          --provider    ollama (default). The Fake provider answers from the dev labels, so it is refused.
          --model       The installed model's tag, for example qwen3:8b (required).
          --runs        How many times to run the model over the split (default: 3).
          --url         The Ollama server (default: http://localhost:11434).
          --max-output  The reply limit in tokens (default: the application's).
          --limit       Only the first N documents of dev: a quick check while tuning (10 covers every template once).
          --trace       A file that gets every excerpt and reply, for error analysis on the synthetic data.
        """;

    private static readonly string[] LlmOnly = ["provider", "model", "runs", "url", "max-output", "limit", "trace"];

    internal static readonly JsonSerializerOptions TraceOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Dictionary<string, string?> options;
        try
        {
            options = Options(args);
        }
        catch (ArgumentException ex)
        {
            return Fail($"{ex.Message}\n\n{Usage}");
        }

        var split = options.GetValueOrDefault("split") ?? "dev";
        if (!Dataset.Splits.Contains(split))
        {
            return Fail($"Unknown split '{split}'.\n\n{Usage}");
        }

        if (split == "test" && !options.ContainsKey("allow-test"))
        {
            return Fail("The test split is held out for the final evaluation (S11). Pass --allow-test to run on it anyway.");
        }

        var mode = options.GetValueOrDefault("mode") ?? EvalRunner.RulesOnly;
        if (mode is not (EvalRunner.RulesOnly or LlmEvalRunner.RulesPlusLlm))
        {
            return Fail($"Unknown mode '{mode}'.\n\n{Usage}");
        }

        if (mode == EvalRunner.RulesOnly && LlmOnly.FirstOrDefault(options.ContainsKey) is { } extra)
        {
            return Fail($"--{extra} needs --mode {LlmEvalRunner.RulesPlusLlm}.");
        }

        var root = Dataset.FindRepositoryRoot(Directory.GetCurrentDirectory()) ?? Dataset.FindRepositoryRoot(AppContext.BaseDirectory);
        var datasetDir = options.GetValueOrDefault("dir") ?? (root is null ? null : Path.Combine(root, "data", "synthetic"));
        var outDir = options.GetValueOrDefault("out") ?? (root is null ? null : Path.Combine(root, "docs", "eval"));
        if (datasetDir is null || outDir is null)
        {
            return Fail("Run inside the repository, or pass --dir and --out.");
        }

        if (mode == LlmEvalRunner.RulesPlusLlm)
        {
            return await RunLlmAsync(options, split, datasetDir, outDir, root ?? datasetDir);
        }

        var name = options.GetValueOrDefault("name") ?? $"{EvalRunner.RulesOnly}-{split}";
        Console.WriteLine($"Evaluating {EvalRunner.RulesOnly} on {split} from {datasetDir}");

        var dataset = Dataset.Open(datasetDir);
        var report = EvalRunner.Run(dataset, split, name, root ?? datasetDir);

        await WriteAsync(outDir, name, report, MarkdownReport.Write(report));

        var s = report.Summary;
        Console.WriteLine($"Rule categories: recall {s.RuleCategories.Recall:P1}, precision {s.RuleCategories.Precision:P1}, F2 {s.RuleCategories.F2:0.000}, leak {s.RuleCategories.LeakRate:P1}");
        Console.WriteLine($"All categories:  recall {s.AllCategories.Recall:P1}, leak {s.AllCategories.LeakRate:P1}");
        Console.WriteLine($"Released values flagged: {s.Released.Flagged} of {s.Released.Labels}");
        return 0;
    }

    private static async Task<int> RunLlmAsync(Dictionary<string, string?> options, string split, string datasetDir, string outDir, string repositoryRoot)
    {
        var provider = options.GetValueOrDefault("provider") ?? OllamaChatClient.ProviderName;
        if (provider != OllamaChatClient.ProviderName)
        {
            return Fail($"Provider '{provider}' cannot be evaluated. Use {OllamaChatClient.ProviderName}: the Fake provider answers from the labels and measures nothing.");
        }

        if (options.GetValueOrDefault("model") is not { Length: > 0 } model)
        {
            return Fail($"--mode {LlmEvalRunner.RulesPlusLlm} needs --model.");
        }

        if (!TryPositive(options, "runs", out var runs) || !TryPositive(options, "max-output", out var maxOutput) || !TryPositive(options, "limit", out var limit))
        {
            return Fail("--runs, --max-output and --limit take a whole number above 0.");
        }

        if (split == "test" && limit is not null)
        {
            return Fail("--limit is for tuning on dev; the test split is measured whole.");
        }

        Uri? url = null;
        if (options.GetValueOrDefault("url") is { } text && !Uri.TryCreate(text, UriKind.Absolute, out url))
        {
            return Fail($"'{text}' is not a URL.");
        }

        await using var services = LlmEvalRunner.OllamaServices(model, url, maxOutput);
        var settings = services.GetRequiredService<IOptions<LlmOptions>>().Value;
        LlmInfo info;
        try
        {
            info = await LlmEvalRunner.DescribeAsync(services.GetRequiredService<IHttpClientFactory>().CreateClient(LlmServices.OllamaHttpClient), settings);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Fail($"Ollama at {settings.Ollama.BaseUrl} is not ready: {ex.Message}");
        }

        var name = options.GetValueOrDefault("name") ?? $"rules-llm-{split}";
        Console.WriteLine($"Evaluating {LlmEvalRunner.RulesPlusLlm} with {model} ({info.PromptVersion}) on {split} from {datasetDir}");
        IChatClient chat = services.GetRequiredService<IChatClient>();
        using var tracing = options.GetValueOrDefault("trace") is { } trace ? new TracingChatClient(chat, trace) : null;
        var report = await LlmEvalRunner.RunAsync(
            Dataset.Open(datasetDir),
            split,
            name,
            repositoryRoot,
            tracing ?? chat,
            settings,
            info,
            runs ?? 3,
            limit,
            (run, done, all) =>
            {
                if (done % 10 == 0 || done == all)
                {
                    Console.WriteLine($"Run {run}: {done} of {all} documents");
                }
            });

        await WriteAsync(outDir, name, report, LlmMarkdownReport.Write(report));
        await File.WriteAllTextAsync(Path.Combine(outDir, name + ".svg"), ComparisonChart.Write(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        string Show(Func<Summary, double?> metric) => LlmMarkdownReport.Range(report.Over(metric), percent: true);
        Console.WriteLine($"Rules only:    recall {report.RulesOnly.AllCategories.Recall:P1}, precision {report.RulesOnly.AllCategories.Precision:P1}, leak {report.RulesOnly.AllCategories.LeakRate:P1}");
        Console.WriteLine($"Rules plus AI: recall {Show(s => s.AllCategories.Recall)}, precision {Show(s => s.AllCategories.Precision)}, leak {Show(s => s.AllCategories.LeakRate)}");
        return 0;
    }

    private static bool TryPositive(Dictionary<string, string?> options, string key, out int? value)
    {
        value = null;
        if (options.GetValueOrDefault(key) is not { } text)
        {
            return true;
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number == 0)
        {
            return false;
        }

        value = number;
        return true;
    }

    private static async Task WriteAsync<T>(string outDir, string name, T report, string markdown)
    {
        Directory.CreateDirectory(outDir);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var jsonPath = Path.Combine(outDir, name + ".json");
        var mdPath = Path.Combine(outDir, name + ".md");
        await File.WriteAllTextAsync(jsonPath, JsonSerializer.Serialize(report, JsonOptions).ReplaceLineEndings("\n") + "\n", utf8);
        await File.WriteAllTextAsync(mdPath, markdown, utf8);
        Console.WriteLine($"Wrote {mdPath} and {jsonPath}");
    }

    private static Dictionary<string, string?> Options(string[] args)
    {
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unexpected argument '{args[i]}'.");
            }

            var key = args[i][2..];
            if (key == "allow-test")
            {
                options[key] = null;
                continue;
            }

            if ((key is not ("split" or "name" or "dir" or "out" or "mode") && !LlmOnly.Contains(key)) || i + 1 >= args.Length)
            {
                throw new ArgumentException($"Unknown option or missing value: '{args[i]}'.");
            }

            options[key] = args[++i];
        }

        return options;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
