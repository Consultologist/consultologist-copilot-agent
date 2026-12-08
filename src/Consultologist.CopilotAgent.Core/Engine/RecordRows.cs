using System.Text.Json;

namespace Consultologist.CopilotAgent.Core.Engine;

// A specVersion 31 job (record storage 12 and later) keeps its results as rows,
// not on the job body: AssembledDocument(s) stay null and Success stays false.
// Mirrors the engine's RecordRoutes (src/Consultologist.Api/V31/RecordRoutes.cs),
// which answers camelCase:
//   GET ConsultGenerationJobs/{jobId}/Rows          → { rows: [ { key, section, row } ] }, key order, no text
//   GET ConsultGenerationJobs/{jobId}/Rows?key=<k>  → { key, section, row, text, textDeleted }

/// <summary>The <c>Rows</c> listing: every row of a 31 job, in key order, without text.</summary>
public sealed record RecordRowsListing(IReadOnlyList<RecordRowRef>? Rows);

/// <summary>One stored row: its key, its section (<c>node</c>, <c>check</c>,
/// <c>decision</c>, <c>deliverable</c> or <c>delivery</c>) and the row object.</summary>
public sealed record RecordRowRef(string Key, string Section, JsonElement Row);

/// <summary>One row fetched by its key. <see cref="Text"/> holds the named texts
/// the row is still owed (<c>content</c> is a deliverable's composed text); null
/// once the retention sweep dropped them (<see cref="TextDeleted"/>).</summary>
public sealed record RecordRowText(string Key, string Section, JsonElement Row, JsonElement? Text, bool TextDeleted);
