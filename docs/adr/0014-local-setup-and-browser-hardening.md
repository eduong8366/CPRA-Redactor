# ADR 0014: Local setup instead of a deployment, and browser hardening

- **Status:** Accepted
- **Date:** 2026-12-29

## Context
The application is not deployed: no free hosting tier can run the language model at no cost. People who want to try it have to run it themselves, so setup has to be short and has to say clearly what is missing. Without a deployment there is also no gateway or hosting platform to add security headers, so the application sends its own.

## Decisions

### One setup script
- `scripts/setup.ps1` checks the prerequisites, builds, creates the database, adds sample documents and starts the application. It runs in Windows PowerShell 5.1, which every supported Windows has. It installs no programs: it names the missing one and the command that installs it.
- **Passwords are generated**, one per demo account, and kept in .NET user-secrets. A password printed in the README would be the same on every computer that runs the application.
- **Samples go through the public API**, signed in as the Staff account. They pass the same upload checks as any file and appear in the audit log, and the application needs no seeding code. A second run finds them by the request's description and adds only what is missing. Documents are deleted after 7 days, so a later run uploads them again.
- **The AI falls back to the rules, never to the Fake provider.** Prepared answers would look like a working model. The Fake provider has to be asked for (`-Ai Fake`), and the System status page then says that no model is in use.
- The script loads the model before the application starts. The first load can take minutes, close to the application's own time limit.
- CI runs the script twice on a Windows runner.

### When the AI is not available
- Each AI run stores why pages were missed: no answer, model not installed, unusable reply, or token budget used up. The review screen says which, and what to do about it. The rules' suggestions are there in every case.
- `GET /api/v1/llm/status` (signed in) asks Ollama for its installed models, with a 3-second limit and no document text. The System status page shows the result.
- While nobody has decided a suggestion yet, the document can be checked again. Later it cannot, because processing replaces the suggestions and the decisions with them.

### Content-Security-Policy
- Everything comes from the application's own origin: `default-src 'self'`, with scripts and the pdf.js worker limited to the same. Plugins and framing are blocked. If text from a document were ever rendered as HTML by mistake, it could not run as a script or send data to another site.
- **`style-src` allows `'unsafe-inline'`.** Angular adds component styles as `<style>` elements at run time. The alternative is a nonce written into `index.html` for each response, which means generating a page that is now a static file. An injected style cannot run code, and it can load nothing from another site under this policy.
- Critical-CSS inlining is off in the Angular build, because it relies on an inline event handler.
- `ng serve` does not send the policy. The end-to-end tests run against the API, which does.

### Removed
The Azure Blob document store and its two packages. It was never used or tested against Azure.

## Consequences
- Setup is scripted for Windows only. Other systems need the manual steps in the README and a SQL Server, and there a redaction box over an image fails the export (ADR 0011).
- A file that cannot be deleted is logged and stays on disk. The Blob lifecycle rule in earlier plans would have removed it.
- A new script, font or image from another origin needs a change to the policy. An end-to-end test fails if the review screen breaks it.
