# Database diagram

SQL Server, created by the EF Core migrations in `src/Redactor.Infrastructure/Persistence/Migrations`. A test compares this page with the model, so a table or column cannot be added or removed without updating it.

## Overview

```mermaid
erDiagram
    DeadlineRules ||--o{ RecordsRequests : "sets the deadline of"
    RecordsRequests ||--o{ Documents : has
    Documents ||--o| DocumentTexts : "text"
    Documents ||--o{ DocumentPages : "page sizes, letter boxes"
    Documents ||--o{ DocumentWords : "word boxes"
    Documents ||--o{ ProcessingJobs : "queued work"
    Documents ||--o{ DetectionRuns : "checked by"
    Documents ||--o{ Suggestions : has
    DetectionRuns |o--o{ Suggestions : found
    Categories ||--o{ Suggestions : classifies
    Suggestions ||--|{ SuggestionRegions : "rectangles"
    Documents ||--o{ Approvals : "decided by"
    Documents ||--o{ DocumentExports : has
    Approvals ||--o{ DocumentExports : allows
```

Four tables stand alone: `Holidays`, `AuditEvents`, `LlmCacheEntries` and `LlmUsage`. The user columns (`CreatedByUserId`, `UploadedByUserId`, `SubmittedByUserId`, `AiIncompleteAcknowledgedByUserId`, `DecidedByUserId`) point to `AspNetUsers`. That table and the other `AspNet*` tables are the standard ASP.NET Core Identity ones and are left out here, as is EF Core's migration history.

In the tables below, `nullable` marks optional columns. Times are UTC. `rowversion` columns detect that someone else changed the row first (409 in the API).

## Requests and deadlines

```mermaid
erDiagram
    DeadlineRules ||--o{ RecordsRequests : "sets the deadline of"
    RecordsRequests {
        int Id PK
        varchar RequestNumber UK
        nvarchar Description
        date ReceivedDate
        varchar Status
        nvarchar CreatedByUserId FK
        datetime2 CreatedAtUtc
        datetime2 UpdatedAtUtc
        rowversion RowVersion
        int DeadlineRuleId FK
        date DeterminationDueDate
        date DueDate
        date ExtendedDueDate "nullable"
        date ExtendedOn "nullable"
        varchar ExtensionReason "nullable"
    }
    DeadlineRules {
        int Id PK
        varchar Code UK
        date EffectiveFrom UK
        int InitialDays
        int ExtensionDays
        varchar DayType
        bit RollForwardToBusinessDay
        nvarchar Citation
        nvarchar Notes "nullable"
    }
    Holidays {
        date Date PK
        nvarchar Name
    }
```

- Request numbers such as `R-2026-00001` come from the sequence `RequestNumberSequence`.
- `DueDate` is the deadline in force: the extended one if there is one, otherwise `DeterminationDueDate`. It is stored so that the list can filter and sort by it.
- `DeadlineRules` rows change only with the law, by migration. The rule in force on the received date applies ([ADR 0005](adr/0005-cpra-deadline-rules.md)).

## Documents and processing

```mermaid
erDiagram
    Documents ||--o| DocumentTexts : "text"
    Documents ||--o{ DocumentPages : "page sizes, letter boxes"
    Documents ||--o{ DocumentWords : "word boxes"
    Documents ||--o{ ProcessingJobs : "queued work"
    Documents {
        int Id PK
        int RequestId FK
        nvarchar OriginalFileName
        varchar StorageKey UK
        char Sha256
        bigint SizeBytes
        int PageCount
        varchar Status
        nvarchar FailureReason "nullable"
        bit AiIncomplete
        nvarchar UploadedByUserId FK
        datetime2 UploadedAtUtc
        datetime2 ProcessedAtUtc "nullable"
        datetime2 PurgeAfterUtc
        rowversion RowVersion
        datetime2 SubmittedAtUtc "nullable"
        nvarchar SubmittedByUserId FK "nullable"
        datetime2 AiIncompleteAcknowledgedAtUtc "nullable"
        nvarchar AiIncompleteAcknowledgedByUserId FK "nullable"
    }
    DocumentTexts {
        int DocumentId PK, FK
        nvarchar Text
    }
    DocumentPages {
        int DocumentId PK, FK
        int PageNumber PK
        float Width
        float Height
        int Rotation
        int CharStart
        int CharEnd
        varbinary LetterBoxes
    }
    DocumentWords {
        bigint Id PK
        int DocumentId FK
        int PageNumber
        int LineIndex
        int CharStart
        int CharEnd
        float X0
        float Y0
        float X1
        float Y1
    }
    ProcessingJobs {
        bigint Id PK
        int DocumentId FK
        varchar Type
        varchar Status
        int Attempts
        datetime2 NextAttemptAtUtc
        datetime2 LockedUntilUtc "nullable"
        nvarchar LastError "nullable"
        datetime2 CreatedAtUtc
        datetime2 CompletedAtUtc "nullable"
    }
```

- The PDF is a file on disk; `StorageKey` is its generated name.
- The text is stored once, in `DocumentTexts`. Everything else holds character offsets into it ([ADR 0006](adr/0006-canonical-text-and-document-processing.md)).
- `LetterBoxes` is one compressed value per page, because a row per letter would be far too many.
- Deleting a document deletes its text, pages, words, jobs, runs, suggestions, approvals and exports. Requests cannot be deleted.

## Detection and review

```mermaid
erDiagram
    DetectionRuns |o--o{ Suggestions : found
    Categories ||--o{ Suggestions : classifies
    Suggestions ||--|{ SuggestionRegions : "rectangles"
    DetectionRuns {
        bigint Id PK
        int DocumentId FK
        varchar Kind
        varchar Version
        datetime2 StartedAtUtc
        datetime2 CompletedAtUtc
        int SuggestionCount
        int CachedChunks
        int ChunkCount
        decimal EstimatedCostUsd "nullable"
        int FailedChunks
        varchar FailedPages
        int InputTokens
        varchar Model "nullable"
        int OutputTokens
        varchar Provider "nullable"
        int UnlocatableCount
        varchar UnlocatablePages
        varchar FailureReasons
    }
    Categories {
        varchar Code PK
        nvarchar DisplayName
        varchar Layer
    }
    Suggestions {
        bigint Id PK
        int DocumentId FK
        bigint DetectionRunId FK "nullable"
        varchar Source
        varchar CategoryCode FK
        int CharStart
        int CharEnd
        varchar Segments
        varchar DetectorId "nullable"
        nvarchar Reason
        float Confidence "nullable"
        varchar Status
        nvarchar DecidedByUserId FK "nullable"
        datetime2 DecidedAtUtc "nullable"
        rowversion RowVersion
    }
    SuggestionRegions {
        bigint Id PK
        bigint SuggestionId FK
        int PageNumber
        float X0
        float Y0
        float X1
        float Y1
    }
```

- A suggestion stores offsets and rectangles, never the text it covers. `Segments` lists its ranges (`start-end`), because running headers and footers can interrupt a value that continues on the next page.
- `DetectionRunId` is empty for a redaction that a reviewer added.
- The rules and the AI each have one run per document. The token, chunk and page columns are used by the AI run only.

## Approval and export

```mermaid
erDiagram
    Approvals ||--o{ DocumentExports : allows
    Approvals {
        bigint Id PK
        int DocumentId FK
        varchar Decision
        nvarchar Comment "nullable"
        nvarchar DecidedByUserId FK
        datetime2 DecidedAtUtc
    }
    DocumentExports {
        bigint Id PK
        int DocumentId FK
        bigint ApprovalId FK
        varchar StorageKey UK "nullable"
        char Sha256 "nullable"
        bigint SizeBytes "nullable"
        int RedactionCount
        nvarchar Engine
        bit VerificationPassed
        nvarchar VerificationReportJson
        nvarchar CreatedByUserId FK
        datetime2 CreatedAtUtc
    }
```

- Approvals are a history: each approval and each return is a row.
- A failed export has its report but no `StorageKey`, because the file is not kept.

## Audit log and AI bookkeeping

```mermaid
erDiagram
    AuditEvents {
        bigint Id PK
        datetime2 OccurredAtUtc
        nvarchar ActorUserId "nullable"
        nvarchar ActorRole "nullable"
        varchar Action
        varchar EntityType
        nvarchar EntityId "nullable"
        int RequestId "nullable"
        int DocumentId "nullable"
        nvarchar DetailsJson
        varchar CorrelationId "nullable"
        char PrevHash
        char Hash
    }
    LlmCacheEntries {
        char Key PK
        nvarchar Reply
        int InputTokens
        int OutputTokens
        datetime2 CreatedAtUtc
    }
    LlmUsage {
        date Day PK
        bigint Tokens
        int Calls
    }
```

- `AuditEvents` has no foreign keys, so its rows outlive the documents and accounts they mention. A trigger rejects `UPDATE` and `DELETE`. `Hash` covers the row and `PrevHash`, the hash of the row before it.
- `LlmCacheEntries` holds model replies, which quote document text. The entries are deleted after the same retention period as documents.
- `LlmUsage` has one row per day, for the daily token budget.
