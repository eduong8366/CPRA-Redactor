# API

The web app uses this JSON API, served by the same ASP.NET Core application. This page is a summary. In Development the application also serves the full OpenAPI document, with every request and response schema, at `http://localhost:5288/openapi/v1.json`.

A test compares the tables below with the running application: the method, the path and who may call it.

## Conventions
- All paths start with `/api/v1`.
- **Signing in** sets an HttpOnly, SameSite=Strict session cookie. There are no tokens in browser storage. The session ends after an hour without use.
- **Every change needs an antiforgery token.** `GET /auth/antiforgery` sets the cookie `XSRF-TOKEN`; send its value in the header `X-XSRF-TOKEN` with each POST, PUT, PATCH and DELETE. The token belongs to the user, so it changes on signing in and out.
- **Errors** are [problem details](https://www.rfc-editor.org/rfc/rfc9457) (`application/problem+json`). Validation errors list messages by field in `errors`.
- **Editing** a request or a suggestion sends back the `rowVersion` from the last read. If someone else changed it first, the answer is 409.
- **Lists** of requests and audit events take `page` and `pageSize` and return `items`, `page`, `pageSize` and `total`.
- Every change is recorded in the audit log, in the same transaction. A test checks that no changing endpoint is without an audit action.

**Who** in the tables:

| Value | Meaning |
|---|---|
| Anyone | No sign-in needed |
| Signed in | Any signed-in user |
| Staff | The Staff or the Supervisor role |
| Supervisor | The Supervisor role only |

Common status codes: 400 for invalid input or a missing antiforgery token, 401 when not signed in, 403 for the wrong role, 404 when the item does not exist, 409 when the step is not possible now or the item changed.

## Sign-in

| Method | Path | Who | Purpose |
|---|---|---|---|
| GET | `/auth/antiforgery` | Anyone | Sets the antiforgery cookie |
| GET | `/auth/me` | Anyone | The signed-in user and roles, or that nobody is signed in |
| POST | `/auth/login` | Anyone | Signs in. Ten attempts a minute per address (429), and a 15-minute lockout after five wrong passwords |
| POST | `/auth/logout` | Signed in | Signs out |

## Requests and deadlines

| Method | Path | Who | Purpose |
|---|---|---|---|
| GET | `/requests` | Staff | The list. Filters: `status` (`Open`, `InProgress`, `Closed`) and `deadline` (`DueSoon`, `Overdue`) |
| POST | `/requests` | Staff | Creates a request and calculates its deadline |
| GET | `/requests/{id}` | Staff | One request |
| PUT | `/requests/{id}` | Staff | Changes the description, date received or status |
| GET | `/requests/{id}/deadline-preview` | Staff | The deadline calculation, and whether it can be extended |
| POST | `/requests/{id}/extension` | Supervisor | Extends the deadline once, with a reason from §7922.535(c) |
| GET | `/deadlines/preview` | Staff | The deadline for a `receivedDate`, and the holidays it skips |
| GET | `/deadlines/rules` | Staff | The statutory rules and when each took effect |
| GET | `/deadlines/holidays` | Staff | The holidays of a `year` |
| POST | `/deadlines/holidays` | Supervisor | Adds a holiday |
| DELETE | `/deadlines/holidays/{date}` | Supervisor | Removes a holiday |

## Documents

| Method | Path | Who | Purpose |
|---|---|---|---|
| GET | `/requests/{requestId}/documents` | Staff | The documents of a request |
| POST | `/requests/{requestId}/documents` | Staff | Uploads a PDF (`multipart/form-data`, field `file`) and queues it for processing |
| GET | `/documents/{id}` | Staff | Status and details. Poll it until the status is `ReadyForReview` or `Failed` |
| GET | `/documents/{id}/file` | Staff | The original PDF |
| GET | `/documents/{id}/text` | Staff | The extracted text with page and word positions |
| POST | `/documents/{id}/reprocess` | Staff | Processes it again: after a failure, or before the first decision |
| DELETE | `/documents/{id}` | Supervisor | Deletes the document and everything derived from it |

## Review

| Method | Path | Who | Purpose |
|---|---|---|---|
| GET | `/documents/{id}/suggestions` | Staff | Suggestions as text offsets and page rectangles, progress, and what the AI run did |
| POST | `/documents/{id}/suggestions` | Staff | Adds a redaction: text `ranges`, or an `area` on a page |
| PATCH | `/suggestions/{id}` | Staff | Sets `Accepted`, `Rejected` or `Pending` (undo) |
| POST | `/suggestions/{id}/accept-all-occurrences` | Staff | Accepts the pending repeats of the same value |
| DELETE | `/suggestions/{id}` | Staff | Removes a redaction that a reviewer added. Detected suggestions are rejected instead |
| POST | `/documents/{id}/ai-incomplete/acknowledge` | Staff | Confirms that a person read the pages the AI missed |
| GET | `/categories` | Staff | The categories for a redaction added by hand |

## Approval and export

| Method | Path | Who | Purpose |
|---|---|---|---|
| GET | `/documents/{id}/workflow` | Staff | Status, history, exports and what the caller may do next |
| POST | `/documents/{id}/submit` | Staff | Submits a finished review for approval |
| POST | `/documents/{id}/approve` | Supervisor | Approves it. Refused for the person who submitted it |
| POST | `/documents/{id}/return` | Supervisor | Returns it with a comment, and withdraws any export |
| POST | `/documents/{id}/exports` | Supervisor | Redacts, rebuilds and checks the file. Answers 201 even when a check fails; read `verificationPassed` |
| GET | `/exports/{id}` | Staff | An export with its verification report |
| GET | `/exports/{id}/file` | Staff | The redacted PDF: only the latest export that passed, while the document is `Exported` |

## Audit log and AI

| Method | Path | Who | Purpose |
|---|---|---|---|
| GET | `/audit` | Supervisor | Events, newest first. Filters: `requestId`, `documentId`, `from`, `to` |
| GET | `/audit/verify-chain` | Supervisor | Recomputes every hash and names the first broken event |
| GET | `/llm/status` | Staff | Whether the AI is available now. Sends no document text |
| GET | `/llm/usage` | Supervisor | Tokens used in the last seven days against the daily budget |

## Health

| Method | Path | Who | Purpose |
|---|---|---|---|
| GET | `/ping` | Anyone | Answers `{"status":"ok"}` |

`GET /health/live` and `GET /health/ready` are outside `/api/v1`. The first says that the process runs, the second that the database is reachable.
