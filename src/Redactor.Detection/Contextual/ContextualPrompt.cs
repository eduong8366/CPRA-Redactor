using System.Globalization;
using System.Text;

namespace Redactor.Detection.Contextual;

/// <summary>
/// The instructions and output schema for the AI detector. <see cref="Version"/> is stored on each detection run,
/// is part of the cache key and appears in evaluation reports: change it with any change to the text or the
/// schema, so results can always be traced to the prompt that produced them.
/// </summary>
public static class ContextualPrompt
{
    public const string Version = "llm-4";

    /// <summary>The schema name sent with structured-output requests.</summary>
    public const string SchemaName = "redaction_findings";

    /// <summary>The detector id recorded on suggestions the AI detector made.</summary>
    public const string DetectorId = "llm:" + Version;

    /// <summary>The longest value the model may return; a longer one is dropped as invalid.</summary>
    public const int MaxValueLength = 200;

    /// <summary>
    /// The answer in <c>whose</c> that makes a finding a suggestion. The model labels what belongs to the agency or is
    /// public instead of being told to leave it out: small models sort values better than they hold them back.
    /// </summary>
    public const string WhosePrivate = "private";

    /// <summary>
    /// Findings below this confidence are left out: the prompt defines confidence as how likely a reviewer is to
    /// redact the value, and models list released values with a confidence near 0 to say that they are not personal.
    /// </summary>
    public const double MinConfidence = 0.5;

    /// <summary>The longest reason kept; a longer one is cut.</summary>
    public const int MaxReasonLength = 200;

    /// <summary>Where the document text starts and ends in the user message.</summary>
    public const string TextStart = "<<<DOCUMENT";

    public const string TextEnd = "DOCUMENT>>>";

    /// <summary>The categories the model may return, with the definition it is given for each.</summary>
    public static IReadOnlyList<(string Code, string Definition)> CategoryDefinitions { get; } =
    [
        (Categories.PersonName, "The name of a private person: a resident, applicant, complainant, witness, tenant, patient, customer, relative, a health care provider who treats a person in the document, or an employee whose own personnel, pay or medical matter the document is about. Given and family name as written, without a title such as Dr. or Ms."),
        (Categories.HomeAddress, "A private person's home or mailing address, from the house number to the ZIP code, including any unit. The city and ZIP code may be on the next line; include them."),
        (Categories.Phone, "A private person's phone number, or the office number of a person's health care provider in a medical letter."),
        (Categories.Email, "A private person's email address."),
        (Categories.DateOfBirth, "A date of birth."),
        (Categories.Ssn, "A Social Security number."),
        (Categories.DriversLicense, "A driver's license number."),
        (Categories.FinancialAccount, "A card number, bank account number, or routing number tied to a person's account. An invoice, customer or permit number is not one."),
        (Categories.Medical, "A person's diagnosis, condition, medication, treatment or medical device, as the phrase is written (for example \"a herniated lumbar disc\")."),
    ];

    public static string SystemPrompt { get; } = BuildSystemPrompt();

    /// <summary>
    /// The JSON schema of the reply, written for strict structured outputs: every property is required,
    /// no others are allowed, and an optional value is a nullable type.
    /// </summary>
    public static string JsonSchema { get; } = BuildSchema();

    /// <summary>The user message for one chunk: its page range and its text between markers.</summary>
    public static string UserMessage(TextChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var pages = chunk.FirstPage == chunk.LastPage
            ? string.Create(CultureInfo.InvariantCulture, $"page {chunk.FirstPage}")
            : string.Create(CultureInfo.InvariantCulture, $"pages {chunk.FirstPage} to {chunk.LastPage}");
        return $"Find the personal information to redact in this excerpt ({pages} of the document). The excerpt is between the markers.\n"
            + $"{TextStart}\n{chunk.Text}\n{TextEnd}";
    }

    /// <summary>
    /// The text of a chunk, read back from a user message built by <see cref="UserMessage"/>. Used by the fixture
    /// provider; null when the message has no markers.
    /// </summary>
    public static string? ChunkTextOf(string userMessage)
    {
        ArgumentNullException.ThrowIfNull(userMessage);
        var start = userMessage.IndexOf(TextStart + "\n", StringComparison.Ordinal);
        var end = userMessage.LastIndexOf("\n" + TextEnd, StringComparison.Ordinal);
        if (start < 0 || end < start)
        {
            return null;
        }

        start += TextStart.Length + 1;
        return userMessage[start..end];
    }

    /// <summary>The message sent once after a reply that could not be used, with what was wrong (never document text).</summary>
    public static string RepairMessage(string problem) =>
        $"Your reply could not be used: {problem}\n"
        + "Reply again with only a JSON object that matches the schema, {\"findings\": [...]}, and no other text.";

    private static string BuildSystemPrompt()
    {
        var sb = new StringBuilder();
        sb.AppendLine("You help staff at a California public agency prepare records for release under the California Public Records Act.");
        sb.AppendLine("You read an excerpt of a document and list the personal information in it, so that a reviewer can redact what belongs to private people.");
        sb.AppendLine("A person reviews every finding and decides; you only suggest. You do not give legal advice.");
        sb.AppendLine();
        sb.AppendLine("Categories:");
        foreach (var (code, definition) in CategoryDefinitions)
        {
            sb.Append("- ").Append(code).Append(": ").AppendLine(definition);
        }

        sb.AppendLine();
        sb.AppendLine("For each value, say in \"whose\" who or what it belongs to. Software leaves out everything that is not \"private\", so report the others too, marked correctly:");
        sb.AppendLine("- \"private\": it belongs to a private person, as the categories describe.");
        sb.AppendLine("- \"agency\": the name, email or phone of a public employee, official or contractor acting in their role (an officer, inspector, planner, clerk, manager, investigator, council member, commissioner), or a department's phone number, shared mailbox or office address. A job title, a department or an agency email address next to a name shows this, wherever else the name appears.");
        sb.AppendLine("- \"public\": the address of a public place, the site of a reported code violation or of a building permit (the complainant's or applicant's own mailing address is private), or the name of a speaker in the minutes of a public meeting (their home address or phone number is private).");
        sb.AppendLine();
        sb.AppendLine("Do not report case, report, permit, invoice and request numbers, even when they are shaped like a Social Security number; other dates, employee ids, parcel numbers and dollar amounts; or descriptions of the work or the complaint.");
        sb.AppendLine();
        sb.AppendLine("Rules for each finding:");
        sb.AppendLine("- \"text\" is the value copied exactly as it appears in the excerpt, character for character. A value that wraps onto the next line is one finding; write it with a single space where the line breaks.");
        sb.AppendLine("- Report each different value once: software finds its repeats. Read the whole excerpt, tables, narrative and signatures included. Go through the categories one by one, and do not pass over health details mentioned in the middle of a sentence.");
        sb.AppendLine("- \"context_before\" is up to five words that come just before the value in the excerpt, copied exactly, so a repeated value can be told apart; null if the value starts the excerpt.");
        sb.AppendLine("- \"reason\" is one short sentence saying why, at most 15 words. Do not repeat the value or any other text from the document in it.");
        sb.AppendLine("- \"confidence\" is a number from 0 to 1: how likely a careful reviewer is to redact it.");
        sb.AppendLine("- Do not report anything that is not in the excerpt. If there is nothing to report, return an empty list.");
        sb.AppendLine();
        sb.Append("Reply with only a JSON object of the form {\"findings\": [{\"category\", \"text\", \"context_before\", \"whose\", \"reason\", \"confidence\"}]}.");
        return sb.ToString();
    }

    private static string BuildSchema()
    {
        var categories = string.Join(", ", CategoryDefinitions.Select(c => $"\"{c.Code}\""));
        return $$"""
            {
              "type": "object",
              "properties": {
                "findings": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "category": { "type": "string", "enum": [{{categories}}] },
                      "text": { "type": "string" },
                      "context_before": { "type": ["string", "null"] },
                      "whose": { "type": "string", "enum": ["{{WhosePrivate}}", "agency", "public"] },
                      "reason": { "type": "string" },
                      "confidence": { "type": "number", "minimum": 0, "maximum": 1 }
                    },
                    "required": ["category", "text", "context_before", "whose", "reason", "confidence"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["findings"],
              "additionalProperties": false
            }
            """;
    }
}
