# CPRA Redaction Assistant

[![CI](https://github.com/eduong8366/CPRA-Redactor/actions/workflows/ci.yml/badge.svg)](https://github.com/eduong8366/CPRA-Redactor/actions/workflows/ci.yml)

A review tool for California Public Records Act (CPRA) responses. Staff upload a document, the tool flags likely sensitive items, a person accepts or rejects each one, a supervisor approves, and the exported PDF has the accepted items **permanently removed**, not just covered with a black box.

> **The software suggests; a person decides.** Nothing is redacted or released without human approval. Suggestions are not legal advice. This is a portfolio project that uses **synthetic data only** and is not affiliated with any agency.

![Reviewing a police incident report with the keyboard only. Each key press accepts or rejects a suggestion, the marks on the page change, and the caption shows what a screen reader is told.](docs/media/keyboard-review.gif)

**[Watch the demo (72 seconds, no sound)](docs/media/demo.webm)**: upload, review, approval by a supervisor, a verified export, and the exported file opened again to show that the text is gone.

## Does the AI help?
Measured on 30 held-out synthetic documents with a local open model (`qwen3:8b`), mean of three runs:

| | Rules only | Rules plus AI |
|---|---:|---:|
| Sensitive values suggested (recall) | 41.3% | **97.6%** |
| Characters that would leak if exactly the suggestions were redacted | 60.1% | **2.6%** |
| Suggestions that are right (precision) | 67.2% | 76.1% |

Pattern rules find numbers and email addresses. They cannot find names, home addresses or medical details, and that is where the AI adds the most:

| Recall by category | Sensitive values | Rules only | Rules plus AI |
|---|---:|---:|---:|
| Names of private people | 129 | 0.0% | 96.9% |
| Home or mailing addresses | 31 | 0.0% | 100.0% |
| Medical information | 12 | 0.0% | 75.0% |
| Phone numbers, emails, dates of birth, ID and account numbers | 121 | 100.0% | 100.0% |

**It is not good enough to skip the reading.** In one of the 30 documents the AI missed a patient's name at every mention. The held-out documents also come from the same ten templates as those used for tuning, so real records will be harder. The [comparison](docs/eval/comparison.md) lists what was missed and what was flagged by mistake.

Most of the improvement came from studying the errors, not from the model. Two steps from the [evaluation log](docs/eval/eval-log.md), on the tuning documents:

| Problem found | Change | Effect |
|---|---|---|
| The model named a person once and skipped the later mentions | Code finds the repeats, also by family name alone | Main part of recall 71.3% → 99.1% |
| It flagged city staff | The model also says whose each value is, and code keeps the private ones | Released names flagged: 37.0% → 20.4% (20-document check) |

## Try to get the text back
The text layer of a synthetic police report, read with `pdftotext` before and after:

```text
Before   The victim, Lavinia Price, reported the incident in person and identified
         themself with California driver's license Y4563923. Price said the property ...

After    The victim,        , reported the incident in person and identified
         themself with California driver's license          .   said the property ...
```

Each export is checked nine ways before it can be downloaded: two PDF libraries and a scan of the raw bytes must not find any removed value, and no metadata or earlier revision may remain. If a check fails, there is no download.

![The verification report of an export. Nine checks, each marked Passed in words, with details such as "Checked 12 distinct values; none found", above them the download button.](docs/media/verification.png)

## Screens

**Review.** Every suggestion has a number, a category and a decision, in the list and on the page, never shown by color alone. The blue outline is the keyboard focus.

![The review screen. On the left a list of suggestions, eight or more accepted and the next one focused, with its details below. On the right the page with a labeled mark on each item.](docs/media/review.png)

**Requests** with their statutory deadlines: weekends, holidays, extensions and the rule change on January 1, 2027 are handled.

![The list of records requests. Due dates have labels such as "8 days left", "Due in 1 day" and "Overdue by 9 days", and one is marked extended.](docs/media/requests.png)

**Audit log.** Each event is linked to the one before it by a hash, so tampering shows. It never contains document text.

![The audit log. A message says "Chain intact. All 36 events verified", above a table of events such as Downloaded export, Exported document and Approved review.](docs/media/audit-log.png)

## Run locally
On Windows, with these installed:

| Needed | Install |
|---|---|
| .NET 10 SDK | `winget install Microsoft.DotNet.SDK.10` |
| Node.js 24 LTS (24.15 or later) or 26 | `winget install OpenJS.NodeJS.LTS` |
| SQL Server LocalDB | Comes with Visual Studio, or [install it alone](https://learn.microsoft.com/sql/database-engine/configure-windows/sql-server-express-localdb) |
| Ollama, for AI detection (optional) | `winget install Ollama.Ollama`, then `ollama pull qwen3:8b` (about 5 GB) |

One command from the repository's folder does the rest:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
```

It checks the list above, builds, creates the database, chooses passwords for the two demo accounts, uploads four synthetic documents and opens http://localhost:5288. The passwords are shown at the end. Press Ctrl+C to stop, and run the same command to start again; your data and passwords are kept.

Without Ollama, the pattern rules still run and the script says so. Names, home addresses and medical details are then not suggested. `-Ai Fake` shows the AI screens without a model, using prepared answers that fit only the sample documents. `Get-Help scripts\setup.ps1 -Detailed` lists every option.

Demo accounts:

| Email | Role | Can |
|---|---|---|
| `staff@demo.test` | Staff | Create and edit records requests, see deadlines and preview them, upload PDFs, review suggestions, submit a review for approval and download an approved export |
| `supervisor@demo.test` | Supervisor | Everything Staff can, plus approve or return a review, export the redacted PDF, extend a deadline, change the holiday calendar, delete documents, and view the audit log and verify its hash chain |

### Without the script
On other systems, or to run the parts yourself, set `ConnectionStrings:Redactor` to a SQL Server 2022 or later (LocalDB is the default) and run:

```bash
# Passwords for the demo accounts: at least 12 characters with upper case, lower case, a digit and a symbol.
dotnet user-secrets set "DemoUsers:StaffPassword" "<choose one>" --project src/Redactor.Api
dotnet user-secrets set "DemoUsers:SupervisorPassword" "<choose one>" --project src/Redactor.Api

# Build the Angular app into the API's wwwroot.
cd src/Redactor.Web
npm ci
npm run build

# Run the API, which also serves the UI. In Development it applies migrations and creates the demo accounts.
cd ../..
dotnet run --project src/Redactor.Api --launch-profile http
```

Started this way, the AI gives prepared answers for the sample documents. For a real model, install Ollama and add `-- --Llm:Provider=Ollama --Llm:Model=qwen3:8b` to the last command. All settings are in the [design](docs/design.md#settings).

**Redacting images needs Windows.** The redaction engine clears image pixels with System.Drawing, which .NET supports only there. On other systems text is redacted as usual, but a box over an image fails the export instead of leaving the picture in the file.

For front-end development with live reload, run the API as above and start `npm start` in `src/Redactor.Web`, then open http://localhost:4200 (API calls are proxied).

Uploaded files and exports are stored under `src/Redactor.Api/.storage/documents` (gitignored).

To change the schema: `dotnet tool restore`, then
`dotnet ef migrations add <Name> --project src/Redactor.Infrastructure --startup-project src/Redactor.Api --output-dir Persistence/Migrations`.

## How it works

```mermaid
flowchart LR
    pdf["PDF"] --> text["Text with the position<br/>of every letter"]
    text --> rules["Pattern rules"]
    text --> ai["Local language model"]
    rules --> review["A person reviews"]
    ai --> review
    review --> approve["A supervisor approves"]
    approve --> export["Text removed,<br/>file rebuilt"]
    export --> verify["Nine checks"]
    verify --> download["Download"]
```

C# / ASP.NET Core (.NET 10), Entity Framework Core and SQL Server, Angular 22, PdfPig and iText pdfSweep for PDF, and a local model through Ollama behind an interface that can be swapped. No cloud service is used and nothing costs money to run.

| Read | For |
|---|---|
| [User guide](docs/user-guide.md) | Using it, as staff or supervisor |
| [Design](docs/design.md) | How it works and why, settings, known limits |
| [Decision records](docs/adr/README.md) | The alternatives behind each choice |
| [Database diagram](docs/db-diagram.md), [API](docs/api.md) | Tables and endpoints |
| [Privacy](docs/privacy.md) | What is stored and for how long, the role of the AI, what an agency would need |
| [Accessibility](docs/accessibility.md) | What is checked, keyboard shortcuts, the manual test script |
| [Evaluation](docs/eval/comparison.md), [labeling guide](docs/labeling-guide.md) | The measurements and how the documents were labeled |
| [Roadmap](docs/roadmap.md), [plan](docs/design-plan.md) | What was built when, and open issues |

## Accessibility
The target is WCAG 2.1 AA. The review works with the keyboard alone, status changes are announced to screen readers, and axe runs on every page in CI with zero violations allowed. A manual pass with the NVDA screen reader has **not been done yet**; its script is in [docs/accessibility.md](docs/accessibility.md).

## Tests
```bash
dotnet test                      # backend: unit, PDF leak and API integration tests
cd src/Redactor.Web
npm run lint && npm run test:ci  # frontend
```

- **Leak tests** redact every sensitive item in all 100 synthetic documents and try to extract the values again. Others break the redaction engine on purpose and check that no file is offered.
- **API tests** run against a real SQL Server: LocalDB on Windows, a Testcontainers container elsewhere, or the server in `REDACTOR_TEST_SQL` (a connection string, or `container` to force Docker).
- **End-to-end tests** (Playwright and axe) cover review, approval and export in a browser. [docs/accessibility.md](docs/accessibility.md) says how to run them.
- **Documentation tests** compare the API and database pages with the code.

### Synthetic data and evaluation
`data/synthetic` holds 100 generated PDFs and 1,551 labels: 983 values to redact and 568 look-alikes to release. Every name, number and address is made up.

```bash
dotnet run --project tools/Redactor.SyntheticData -- --count 100 --seed 42   # regenerate (byte-identical for the same seed)
dotnet run --project tools/Redactor.SyntheticData -- verify                  # re-extract every PDF and check every label
dotnet run --project tools/Redactor.SyntheticData -- show dev-010            # a document's text with its labels marked
dotnet run --project tools/Redactor.Eval -- --split dev                      # measure the rules
dotnet run --project tools/Redactor.Eval -- --mode rules+llm --model qwen3:8b --split dev   # with the AI: needs Ollama, about 20 minutes on an RTX 4090
```

To change the database schema: `dotnet tool restore`, then
`dotnet ef migrations add <Name> --project src/Redactor.Infrastructure --startup-project src/Redactor.Api --output-dir Persistence/Migrations`.

## License
[AGPL-3.0](LICENSE), because the redaction engine (iText pdfSweep) is. An agency could buy a commercial iText license or put another engine behind the same interface; see [ADR 0002](docs/adr/0002-pdf-libraries-and-licensing.md).
