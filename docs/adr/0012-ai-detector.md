# ADR 0012: The AI detector (chunking, validation, cost controls and the incomplete-review guard)

- **Status:** Accepted, amended by [ADR 0013](0013-ai-evaluation-and-tuning.md) (S11): the prompt is `llm-4` with a `whose` field, code finds repeats, findings under 0.5 confidence are dropped, a rule outranks the AI, and no Azure OpenAI provider was added
- **Date:** 2026-12-29

## Context
The rules (ADR 0008) find fixed-format values. They cannot find names of private people, home addresses or medical details, which were 40.9% of the dev labels the rules-only baseline missed. ADR 0003 chose `IContextualDetector` on Microsoft.Extensions.AI `IChatClient`, with Azure OpenAI, Ollama and a Fake provider, structured output, validation in code, and the rule that a failed chunk is never silent. S10 builds it. Azure OpenAI comes in S11. Suggestions hold offsets, not text, and logs and the audit log never hold document text.

## Decisions

### Where the code lives
- **Pure, in `Redactor.Detection.Contextual`** (reused by the evaluation harness): `TextChunker`, `ContextualPrompt` (prompt text, JSON schema, version), `ContextualResponse` (parsing and validation) and `FindingLocator` (values to offsets).
- **`Redactor.Application.Detection`**: `IContextualDetector` with its request and result types, `ILlmCache`, `ILlmBudget` and `LlmOptions` (section `Llm`).
- **`Redactor.Infrastructure.Llm`**: `ChatContextualDetector` (the orchestration), the two providers, the cache and budget tables, and `LlmServices` (registration and resilience).

### Prompt and output
- `ContextualPrompt.Version` is **`llm-1`**. It is stored on the detection run, is part of the cache key and goes into evaluation reports. Any change to the text or the schema needs a new version.
- The system prompt gives the nine categories with the labeling guide's definitions and the release rules (officials in their role, department contacts, public places, violation and permit sites, meeting speakers, case numbers shaped like SSNs). It says that the AI only suggests and that it gives no legal advice. It asks for every occurrence, for the value copied exactly, for up to five words of context before it, and for a reason that does not repeat document text. The prompt is general, not written around the templates, so the held-out test split stays a fair test.
- The reply is `{"findings": [{category, text, context_before, reason, confidence}]}` under a **strict** schema: every property required, no extra properties, `context_before` nullable, category an enum, confidence from 0 to 1. Calls use temperature 0 and `ChatResponseFormat.ForJsonSchema`.

### Chunks
- Chunks are cut from the **body view**, so running headers and footers are left out, the same view the rules read. Whole pages are packed into a chunk while they fit about 2,000 tokens. A longer page is split between lines. Each chunk after the first repeats about 200 tokens of the previous one, at line boundaries. Tokens are estimated at 4 characters each. Page breaks are shown to the model as line breaks.
- Each chunk keeps its canonical range, and values are located **only inside that range**: the model cannot point at text it was not shown. A value found in two overlapping chunks becomes one suggestion: same-category overlaps are merged by offset (`SpanMerger`).
- A dataset test checks that every dev label lies whole inside at least one chunk, both at the default size and at 120 tokens with 40 of overlap (every document then splits).

### Validation, repair and locating
1. **Parse and validate.** The reply is parsed as JSON (a Markdown code fence is tolerated) and validated against the same schema with JsonSchema.Net, even when the provider enforces it. A failure is described by position and keyword ("/findings/0/category: enum"), never by quoting the reply, which holds document text.
2. **Repair.** An unusable reply gets **one repair call** in the same conversation: the assistant's reply, then a message saying what was wrong. If the repaired reply is still unusable, the chunk is marked `Malformed`.
3. **Per-finding checks.** An empty value, or one over 200 characters, is dropped and counted as invalid.
4. **Locating.** `SpanLocator` (ADR 0008) finds each value: exact after normalization, then ignoring case, then within an edit distance of 10%, with `context_before` choosing between repeats. A value that is not found is **unlocatable**. It is counted, its chunk's pages are recorded, and the reviewer is warned ("The AI named 2 items that could not be found in the text… Check pages 1, 3 by hand"). It never becomes a suggestion.
5. **Reasons.** The model's reason is shown to reviewers and stored with the suggestion, prefixed "AI: ". It is replaced with a fixed sentence per category if it contains any value found in the chunk or three digits in a row, which could be part of a number. It is cut at 200 characters. That check is a heuristic. The reason is purged with the document like everything else derived from it.
- Building this found a bug in `SpanLocator`: a context that starts at offset 0 was never matched, so the first occurrence was always chosen. It is fixed and tested.

### Rules and AI together
- The rules run first, then the AI, then one merge. A value both found is **one suggestion** with both detector ids (`rule:phone+llm:llm-1`). It is stored as a rule suggestion on the rules' run, and the screen says "Found by: Rules and AI". The rest are `Llm` suggestions on an `Llm` detection run. A different-category overlap is kept, so the reviewer decides (ADR 0008).
- The `Llm` run records the provider, model, prompt version, chunks, failed and cached chunks, input and output tokens, estimated cost (`Llm:InputCostPerMillionTokens` and `OutputCostPerMillionTokens`; 0 for local models), unlocatable count, failed pages and unlocatable pages. Migration `LlmDetection`.

### Failures are never silent
- A chunk fails if its reply stays malformed (`Malformed`), if the call fails after the resilience pipeline gives up (`CallFailed`, recording only the exception type), or if it is not sent because of the budget (`OverBudget`). The other chunks still run. Cancellation by shutdown is not a chunk failure: the job is claimed again later.
- Any failed chunk sets `Document.AiIncomplete`. The review screen then shows **"⚠ AI detection incomplete for pages 2–3: review manually"**, says why and that the rules did run on every page, and offers **"I have read pages 2–3"** (`POST /documents/{id}/ai-incomplete/acknowledge`, Staff, audited as `document.acknowledge_ai_incomplete` with the run id and pages). **Submitting is refused until someone confirms**, in the domain (`Document.Submit`) and in the workflow state (`needsAiAcknowledgement`, `canSubmit`). The confirmation lasts until the document is processed again. The banner is a section with a heading, not an alert: it is there when the page loads. After the confirmation, focus moves to the banner's heading, so it is not lost with the button, and the live region announces the confirmation.
- When no provider is configured (`Llm:Provider` = `None`, the default outside Development), there is no `Llm` run. The screen says that AI detection did not run, and nothing blocks submission: a rules-only deployment works as it did in S9.

### Resilience
- The Ollama `HttpClient` uses the standard resilience handler (`Microsoft.Extensions.Http.Resilience`): a per-attempt timeout (3 minutes by default, since a local model on a CPU is slow), a total timeout (8 minutes), 3 retries with exponential backoff and jitter that **wait for `Retry-After`** when the server sends it (429, 503), and a circuit breaker (half the calls failing over 6 minutes, at least 4 calls, opens for 30 seconds), so the remaining chunks fail fast and the document is flagged instead of waiting. Tests run the real pipeline against a fake server: 429 with Retry-After, 503 until the retries run out, and a hanging server.
- The processing job renews its lease before each model call, so a slow model does not let another worker claim the job (ADR 0006 leases are 5 minutes). The AI runs inside the extraction job, before the save transaction, so the document stays "Processing" until rules and AI are both done, and the reviewer never sees a half-finished list. A retry after a crash is cheap, because finished chunks are cached.

### Cost controls
- **Cache:** `LlmCacheEntries`, keyed by SHA-256 of prompt version, provider, model and chunk text. Only usable replies are stored. A cached chunk costs no tokens and is counted on the run. The reply quotes document text, so **entries are deleted once they are older than the document retention period** (7 days), by the same purge that deletes documents. Deleting one document early does not delete cache entries for its chunks, because chunks are not linked to documents. That is acceptable for synthetic data; an agency that needs it can set `Llm:CacheEnabled` to false.
- **Daily budget:** `LlmUsage` has one row per agency day. Before each call the detector reserves the estimated prompt tokens plus `MaxOutputTokens` with one conditional `UPDATE … WHERE Tokens + @n <= @limit`, so instances running at the same time cannot overspend together. After the call the reservation is replaced with the tokens actually used. A failed call keeps its whole reservation, because it may have been billed. A repair call can take a document slightly past the reservation; the next reservation sees it.
- **Per-document cap:** `MaxTokensPerDocument` (150,000). Chunks past it are not sent and the document is flagged.
- `GET /llm/usage` (Supervisor) shows the provider, the budget and the last 7 days.

### Providers
- **Fake** (`FixtureChatClient`): answers each chunk with the fixture's values that appear in it, one finding per occurrence with the words before it as context, as a model is asked to. A chunk that contains a word listed in `fail_when_chunk_contains` fails as if the provider were down, so the incomplete path can be shown and tested offline. The committed fixture (`data/llm/fake-findings.json`) lists the sensitive names, home addresses and medical details of the **dev** split, and makes dev-008 fail. Its model name is `fixture-` plus a hash of the fixture, so an edited fixture is not answered from the cache. **It measures nothing about a real model** and must never be used for evaluation numbers. Development uses it by default. The end-to-end tests use a smaller fixture, so the S8 keyboard demo still redacts a name that neither detector found.
- **Ollama** (`OllamaChatClient`): a small `IChatClient` over `/api/chat` with `stream: false`, the schema as `format`, `temperature`, `num_predict` and `num_ctx` (8,192 by default; Ollama's default context window is too small for a chunk and the prompt), and usage from `prompt_eval_count` and `eval_count`. It is written here because OllamaSharp 5.5.7, the maintained Ollama client, depends on Microsoft.Extensions.AI 11.1, and this repository stays on the .NET 10 line (Microsoft.Extensions.AI.Abstractions 10.11.1). It is about 100 lines and tested against a fake server.
- **Azure OpenAI**: S11, through `Microsoft.Extensions.AI.OpenAI` with Entra authentication. S11 must check that strict mode accepts `minimum`/`maximum` on `confidence`. If it does not, those keywords can move to the code-side schema only.

### Privacy
- Logs hold the document id, chunk number, status, whether the reply was cached or repaired, token counts, the exception type and the time taken. They never hold the prompt, the reply, a value or an exception message. A smoke run against the real API with dev-010 and dev-008 was searched for names, conditions, phone numbers and email domains: none were found.
- The audit event for the run (`document.detect`, kind `Llm`) holds counts per category, `alsoFoundByRules`, chunks, failed and cached chunks, unlocatable count, tokens and failed pages.

## Consequences
- The review screen shows rule and AI suggestions together, says who found each one, and gives the AI's reason and confidence. A document whose AI check did not finish cannot reach a supervisor until a person confirms reading the pages it missed.
- The same detector runs in the evaluation harness with in-memory cache and budget implementations (S11 adds the `--mode rules+llm` option).
- No real model has been run yet: Ollama is not installed on the development machine. The prompt's quality is unmeasured until S11. The plumbing (chunking, locating, failure handling) is tested on all 70 dev documents with the Fake provider.
- An LLM suggestion's reason is model-written text kept in the database for the document's lifetime. The sanitizing rule reduces, but cannot rule out, a reason that paraphrases private details.
