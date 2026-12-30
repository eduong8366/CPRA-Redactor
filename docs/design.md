# Design

How the application works and why it is built this way. Each decision has an [architecture decision record](adr/README.md) with the alternatives; this page is the overview. The plan the project was built from is in [design-plan.md](design-plan.md).

## The problem
A public agency must remove private details from a document before releasing it, and must release everything else. Two mistakes are possible. Missing an item leaks someone's private information. Redacting too much hides information the public is entitled to. A black box drawn over text is a third mistake: the text is still in the file.

Three rules follow, and the rest of the design serves them:
1. **The software suggests; a person decides.** Nothing is redacted without a reviewer's decision, and nothing is released without a second person's approval.
2. **Redacted means removed**, and the application proves it for each file before it offers a download.
3. **Failures are visible.** If the AI did not check a page, the reviewer is told and must confirm having read it.

## From upload to release

```mermaid
flowchart TD
    upload["Upload a PDF"] --> validate{"Text-based,<br/>within the limits?"}
    validate -- no --> refuse["Refused, with the reason"]
    validate -- yes --> queue["Stored, and a job queued<br/>in the database"]
    queue --> extract["Extract text and<br/>the position of every letter"]
    extract --> rules["Pattern rules"]
    extract --> ai["Local language model"]
    rules --> merge["Merge into suggestions<br/>with page rectangles"]
    ai --> merge
    merge --> review["A reviewer accepts, rejects<br/>and adds what was missed"]
    review --> approve{"Another person<br/>approves?"}
    approve -- "no, with a comment" --> review
    approve -- yes --> redact["Remove the accepted text,<br/>rebuild the file"]
    redact --> verify{"All nine<br/>checks pass?"}
    verify -- no --> report["No download;<br/>the report says why"]
    verify -- yes --> download["Download"]
```

Every step writes to the audit log.

## Structure
One ASP.NET Core application serves the API and the Angular app and runs the background work ([ADR 0004](adr/0004-modular-monolith.md)). One origin means plain cookies, no CORS and one process to start.

```mermaid
flowchart LR
    Web["Redactor.Web<br/>Angular"] -- JSON --> Api["Redactor.Api<br/>endpoints, sign-in"]
    Api --> Application["Redactor.Application<br/>use cases, interfaces"]
    Api --> Infrastructure["Redactor.Infrastructure<br/>EF Core, PDF, Ollama, worker"]
    Infrastructure --> Application
    Application --> Domain["Redactor.Domain<br/>workflow, deadlines, audit hash"]
    Application --> Detection["Redactor.Detection<br/>rules, chunking, locating"]
    Eval["tools/Redactor.Eval"] --> Detection
    Infrastructure --> Sql[("SQL Server")]
    Infrastructure --> Files[("PDF files")]
    Infrastructure --> Ollama["Ollama<br/>local model"]
```

Two boundaries matter most:
- `Redactor.Detection` does no input or output. The evaluation measures the same code that the application runs.
- The PDF engine, the file store and the model are behind interfaces (`IPdfRedactor`, `IDocumentStore`, `IChatClient`), so an agency could replace any of them.

The tables are in the [database diagram](db-diagram.md) and the endpoints in the [API summary](api.md).

## Text and positions
[ADR 0006](adr/0006-canonical-text-and-document-processing.md)

PdfPig extracts the words in reading order into one string per document, the **canonical text**: a space between words, a line break at line ends, a form feed between pages. Every letter keeps its offset and its box on the page. A suggestion is then a range of offsets, and its rectangles are computed from the letters in that range. Letter boxes, not word boxes, let `SSN:123-45-6789` be cut after the colon.

Extraction runs in a background worker that takes jobs from a database table. A claimed job has a lease, so another worker takes over if the first one dies. Unexpected errors are retried twice, after 10 and 40 seconds. A file that cannot be read fails at once, with advice.

## Finding what to redact
**Rules** find values with a fixed form: Social Security, phone, card, bank, routing and driver's license numbers, email addresses and dates of birth. Checksums, validity checks and nearby labels keep out look-alikes such as case numbers ([ADR 0008](adr/0008-rule-detection-and-evaluation.md)).

**The language model** finds what needs context: names of private people, home addresses, medical details ([ADR 0012](adr/0012-ai-detector.md)). Code surrounds it on every side:

| Risk | What the code does |
|---|---|
| The reply is malformed | It is checked against a strict JSON schema; one repair call, then the chunk counts as failed |
| The model invents a value | Every value must be found in the text, or it is never a suggestion. The reviewer is told how many there were |
| It names a person once and misses the repeats | Code finds the later mentions, also by family name alone. This was the largest gain in the evaluation |
| It flags public officials | It says whose each value is, and only private ones become suggestions |
| It is slow, off or out of budget | The rules' suggestions stay, the pages are listed, and the review cannot be submitted until a person confirms reading them |
| A document contains instructions to the model | The model has no tools and cannot decide anything. It could be made to miss an item, which is one more reason to read everything |

A value that both find is one suggestion. Replies are cached by chunk, prompt version and model.

## Measuring it
[ADR 0013](adr/0013-ai-evaluation-and-tuning.md)

`data/synthetic` holds 100 generated PDFs with 1,551 labels: 983 values to redact and 568 look-alikes to release. 70 documents were used for tuning and 30 were held out and run once. The main measure is **recall**, because a miss leaks and a false alarm costs a click. The **leak rate** counts the characters that would be released if exactly the suggestions were redacted, so half an address does not count as found.

Results are in the [comparison](eval/comparison.md), and what was tried, with its effect, in the [evaluation log](eval/eval-log.md). Their main limit is that all documents come from the same ten templates, so real records will be harder.

## Review and approval
[ADR 0009](adr/0009-review-decisions-and-review-screen.md), [ADR 0010](adr/0010-manual-redactions-and-accessibility-testing.md), [ADR 0011](adr/0011-approval-workflow-and-verified-export.md)

```mermaid
stateDiagram-v2
    [*] --> Uploaded
    Uploaded --> Processing
    Processing --> ReadyForReview
    Processing --> Failed
    Failed --> Uploaded : process again
    ReadyForReview --> Uploaded : check again
    ReadyForReview --> InReview : first decision
    ReadyForReview --> Submitted : nothing to decide
    InReview --> Submitted : all decided
    Submitted --> Approved : by someone else
    Submitted --> Returned : with a comment
    Returned --> Submitted
    Approved --> Exported : all checks passed
    Approved --> Returned
    Exported --> Returned : withdraws the export
```

The rules for each step are in one place, `Document` in the domain project, and the API reports what the user may do next. Decisions carry a row version, so two reviewers cannot overwrite each other.

The review list is a listbox that works with the keyboard alone, and the extracted text is the accessible view of the document. The page image is an addition for people who can see it. See [accessibility.md](accessibility.md).

## Export
[ADR 0002](adr/0002-pdf-libraries-and-licensing.md), [ADR 0011](adr/0011-approval-workflow-and-verified-export.md)

1. iText pdfSweep removes the letters, lines and image pixels under each accepted rectangle and draws a black box.
2. The file is rebuilt from page content and resources only. Metadata, comments, form fields, bookmarks, attachments, scripts, layers and alternate text are left behind, and nothing from earlier revisions remains.
3. Nine checks run on the result:

| Check | Fails if |
|---|---|
| Pages | A page is missing |
| Text, read by PdfPig | A redacted value can be extracted |
| Text, read by iText | The same, with a second library |
| Under the boxes | A letter remains under a black box |
| Bytes | A redacted value is in any decoded stream or string of the file |
| Hidden content | Metadata, comments, forms, attachments, scripts or alternate text remain |
| Revisions | The file holds more than one revision |
| Boxes | A box is not drawn |
| Kept text | Text away from the boxes is missing |

If a check fails, the file is not stored and cannot be downloaded. The leak test runs the same checks on all 100 synthetic documents, and further tests break the engine on purpose to see the file refused.

## Audit log
Every sign-in and change is written in the same transaction as the change itself. Events hold identifiers, counts and field names, never document text.
- Each event stores a SHA-256 hash over its content and the previous event's hash. *Verify audit chain* recomputes them all.
- A database trigger rejects updates and deletes.
- [`grant-app-permissions.sql`](../src/Redactor.Infrastructure/Persistence/Sql/grant-app-permissions.sql) gives the application's database user no right to change or remove events. An installation has to run it; the local setup does not.

The chain cannot show that the *newest* events were removed, because nothing after them breaks.

## Deadlines
[ADR 0005](adr/0005-cpra-deadline-rules.md)

Gov. Code §7922.535 sets the time for a determination, and AB 1821 changes it. Rules are rows with a start date, and the rule in force on the day a request was received applies:

| Received | Period | Extension |
|---|---|---|
| Before 2027-01-01 | 10 calendar days; a deadline on a weekend or holiday moves to the next business day | up to 14 more days |
| From 2027-01-01 | 10 business days (AB 1821) | up to 14 more business days |

The AB 1821 row is based on two law-firm summaries. The chaptered text still has to be checked.

## Security
- Identity cookies that scripts cannot read, SameSite=Strict, with lockout and a limit on sign-in attempts. An antiforgery token is required for every change.
- Two roles, checked by the API. The web app only hides what the API would refuse.
- A Content-Security-Policy that allows only the application's own files ([ADR 0014](adr/0014-local-setup-and-browser-hardening.md)).
- Uploads are checked by content, not by name, and stored under generated names.

What data is kept, and for how long, is in [privacy.md](privacy.md).

## Settings
In `src/Redactor.Api/appsettings.json`, or as environment variables such as `Llm__Provider`.

| Setting | Default | Meaning |
|---|---|---|
| `ConnectionStrings:Redactor` | LocalDB (Development) | The SQL Server database |
| `Documents:MaxFileBytes`, `MaxPages` | 10 MB, 30 | Upload limits |
| `Documents:RetentionDays` | 7 | Documents are deleted this long after upload |
| `Storage:Root` | `.storage/documents` | Where the files are |
| `Workflow:RequireSeparateApprover` | `true` | The submitter cannot approve |
| `Agency:TimeZone` | `America/Los_Angeles` | Decides what "today" is for deadlines |
| `Llm:Provider` | `None`; `Fake` in Development | `None`: rules only. `Ollama`: a local model. `Fake`: prepared answers for the sample documents, which prove nothing about a model |
| `Llm:Model` | empty | For Ollama, for example `qwen3:8b` |
| `Llm:DailyTokenBudget`, `MaxTokensPerDocument` | 2,000,000, 150,000 | Limits on AI use |

## Known limits
- Scanned documents are refused; there is no text recognition.
- Redacting an image needs Windows. Elsewhere a box over an image fails the export instead of leaving the picture in the file.
- Only PDFs made by the project's own generator have been tested in depth, not files from Word or with flowing columns.
- The AI runs inside the processing job, so a slow computer means a long wait for the document.
- The application has not been tested with a screen reader by a person yet; the script for it is in [accessibility.md](accessibility.md).

The full list is in the [roadmap](roadmap.md#open-issues).
