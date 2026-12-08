using System.Text;
using System.Text.Json;

namespace Consultologist.CopilotAgent.Core.Engine;

/// <summary>
/// The sentence the agent posts when a consult run ends. A 5–30 job carries its
/// verdict (<c>Success</c>) and its text (<c>AssembledDocument(s)</c>) on the job
/// body. A 31 job (record storage 12+) carries neither: the engine sets
/// <c>Success</c> from completed sections, which a 31 run never has, so the
/// verdict comes from the job's status and the text from its deliverable rows.
/// </summary>
public static class ConsultOutcome
{
    /// <summary>The first record storage with rows (the engine's <c>RecordSealer.SealedFrom</c>).</summary>
    public const int RowsFromSchemaVersion = 12;

    /// <summary>Above this, a run with several released deliverables posts their labels
    /// and sends the clinician to the web app rather than one oversized message.</summary>
    public const int MaxMessageChars = 20_000;

    internal const string Released = "released";

    /// <summary>True when the job keeps its results as rows (specVersion 31).</summary>
    public static bool HasRows(ConsultGenerationJobResponse job) =>
        job.SchemaVersion is >= RowsFromSchemaVersion;

    /// <summary>The keys of the released deliverables, in the listing's (key) order: the rows to fetch.</summary>
    public static IReadOnlyList<string> ReleasedDeliverableKeys(IReadOnlyList<RecordRowRef> rows) =>
        Deliverables(rows).Where(row => State(row.Row) == Released).Select(row => row.Key).ToList();

    /// <summary>A 5–30 job's outcome, from the job body.</summary>
    public static string Describe(ConsultGenerationJobResponse job)
    {
        if (job.Success)
        {
            if (!string.IsNullOrEmpty(job.AssembledDocument))
            {
                return job.AssembledDocument + HashLine(job);
            }

            if (job.AssembledDocuments is { Count: > 0 })
            {
                var labels = string.Join(", ", job.AssembledDocuments.Select(d => d.Label));
                return $"Generated {job.AssembledDocuments.Count} deliverable(s): {labels}.{HashLine(job)}";
            }

            return "The consult completed." + HashLine(job);
        }

        return Failed(job) ?? $"The consult failed: {job.Status}";
    }

    /// <summary>
    /// A 31 job's outcome. <paramref name="rows"/> is its <c>Rows</c> listing;
    /// <paramref name="fetched"/> the released deliverables fetched by key (a key
    /// absent or null when the fetch found no row).
    /// </summary>
    public static string DescribeRows(
        ConsultGenerationJobResponse job,
        IReadOnlyList<RecordRowRef> rows,
        IReadOnlyDictionary<string, RecordRowText?> fetched)
    {
        if (!string.Equals(job.Status, JobStatus.Completed, StringComparison.OrdinalIgnoreCase))
        {
            return Failed(job)
                ?? (string.Equals(job.Status, JobStatus.Cancelled, StringComparison.OrdinalIgnoreCase)
                    ? "The consult was cancelled."
                    : "The consult failed.");
        }

        var deliverables = Deliverables(rows).ToList();
        if (deliverables.Count == 0)
        {
            return "The consult completed." + HashLine(job);
        }

        var texts = new List<(string Label, string Text)>();
        var notes = new List<string>();
        foreach (var row in deliverables)
        {
            var label = Label(row);
            var state = State(row.Row);
            if (state != Released)
            {
                var reason = Member(row.Row, "stateReason");
                notes.Add(reason is null ? $"{label}: {state ?? "no state"}." : $"{label}: {state ?? "no state"} ({reason}).");
                continue;
            }

            fetched.TryGetValue(row.Key, out var text);
            var content = text is { TextDeleted: false, Text: { ValueKind: JsonValueKind.Object } owed }
                && owed.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String
                    ? c.GetString()
                    : null;
            if (string.IsNullOrEmpty(content))
            {
                notes.Add(text is { TextDeleted: true }
                    ? $"{label}: released; its text has been deleted."
                    : $"{label}: released; its text couldn't be read here. Open it in the web app.");
                continue;
            }

            texts.Add((label, content));
        }

        var message = new StringBuilder();
        if (texts.Count == 1)
        {
            message.Append(texts[0].Text);
        }
        else if (texts.Count > 1)
        {
            var joined = string.Join("\n\n", texts.Select(t => $"**{t.Label}**\n\n{t.Text}"));
            message.Append(joined.Length <= MaxMessageChars
                ? joined
                : $"Generated {texts.Count} deliverable(s): {string.Join(", ", texts.Select(t => t.Label))}. They are too long to post here; open them in the web app.");
        }

        if (notes.Count > 0)
        {
            if (message.Length > 0)
            {
                message.Append("\n\n");
            }
            else
            {
                message.Append("The consult completed, but no deliverable could be posted here.\n\n");
            }

            message.Append(string.Join("\n", notes.Select(n => "- " + n)));
        }

        return message + HashLine(job);
    }

    private static IEnumerable<RecordRowRef> Deliverables(IReadOnlyList<RecordRowRef> rows) =>
        rows.Where(row => string.Equals(row.Section, "deliverable", StringComparison.Ordinal));

    private static string? Failed(ConsultGenerationJobResponse job)
    {
        var error = job.RuntimeFailureError ?? job.StartFailure ?? job.AnalysisError;
        return string.IsNullOrWhiteSpace(error) ? null : $"The consult failed: {error}";
    }

    private static string HashLine(ConsultGenerationJobResponse job) =>
        job.EffectiveInputHash is null ? "" : $"\n\nEffective-input hash: `{job.EffectiveInputHash}`";

    private static string Label(RecordRowRef row) => Member(row.Row, "label") ?? row.Key;

    private static string? State(JsonElement row) => Member(row, "state");

    private static string? Member(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object
        && row.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;
}
