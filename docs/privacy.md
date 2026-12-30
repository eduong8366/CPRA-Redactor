# Privacy

This is a demonstration that uses **synthetic data only**. Do not upload real records. This page says what the application keeps, where, and for how long, and what an agency would have to settle before using it with real documents.

## Where documents go
Nowhere outside the computer that runs the application, as it is set up here:
- The database, the files and the language model are local. Ollama runs the model on the same computer, so prompts and replies do not leave it.
- The web app loads nothing from other sites, and its Content-Security-Policy blocks it from doing so.
- There is no telemetry or analytics in the application.

`Llm:Ollama:BaseUrl` can point to another computer. Document text would then travel there, and over plain HTTP unless that server offers HTTPS.

## What is kept

| Data | Where | Deleted |
|---|---|---|
| Uploaded PDF | File on disk | 7 days after upload, or when a supervisor deletes it |
| Extracted text and word positions | Database | With the document |
| Suggestions and decisions: positions, category, reason | Database | With the document |
| Supervisors' comments | Database | With the document |
| Exported PDF and its verification report | File on disk, database | With the document |
| Model replies, which quote the document | Database (cache) | 7 days after they were made, **also if the document is deleted earlier** |
| Requests: description, dates, status | Database | Never; there is no delete function |
| Audit events | Database | Never, by design |
| Accounts: email, password hash | Database | By an administrator |

An hourly job deletes what has expired while the application runs. `Documents:RetentionDays` changes the period, and `Llm:CacheEnabled=false` turns the cache off. If a file cannot be deleted, that is logged and the file stays, so an administrator should watch for that warning.

Files and database are not encrypted by the application. That is left to disk and database encryption.

## What is never recorded
- **The audit log** holds identifiers, categories, counts, dates, page numbers and field names. It holds no document text, no request description, no comment and no file name. An email address typed at a failed sign-in is not recorded either, because people sometimes type a password there.
- **The application's log** holds identifiers, counts, timings and error types for each document. When processing a document fails, the error's message is left out, because it can quote the text.
- **Suggestions** store positions, not the text they cover. Verification reports name suggestions by number.

One weak spot: the AI writes a short reason for each suggestion. A reason that quotes a found value or has three digits in a row is replaced, but a paraphrase of something private would be kept until the document is deleted.

## The role of the AI
- It suggests. It cannot accept, approve or export anything.
- A person decides each item, reads the whole document and submits it. Someone else approves it.
- Each suggestion says whether a rule or the AI found it, and why. The screen names the model and the prompt version.
- When the AI did not check a page, the reviewer is told and has to confirm reading it.
- Its measured error rate is [published](eval/comparison.md), including the document in which it missed a patient's name completely.
- Nothing here is legal advice. Whether an exemption applies is for the agency and its counsel.

This follows the City of Sacramento's requirement that a person review the output of generative AI.

## Before an agency could use it
- **Retention.** Seven days suits a demonstration. An agency must keep what its records schedule requires, which may include the original, the redacted copy and the reasons for each redaction.
- **Accounts.** The two demo accounts would be replaced by the agency's sign-in, and access limited to the people working on a request. Today every signed-in user sees every request.
- **Hosting.** HTTPS, encryption of disks, database and backups, and the restricted database user from [`grant-app-permissions.sql`](../src/Redactor.Infrastructure/Persistence/Sql/grant-app-permissions.sql).
- **Evaluation** on the agency's own kinds of documents. The published numbers come from synthetic ones.
- **A hosted model**, if one were used instead of the local one, would send document text to a company. Its terms on training, retention and human review need checking first. Azure OpenAI, for example, can by default keep prompts and replies for a time to monitor abuse, and an exception must be approved by Microsoft.
- **Licensing.** The redaction engine is AGPL; see [ADR 0002](adr/0002-pdf-libraries-and-licensing.md).
