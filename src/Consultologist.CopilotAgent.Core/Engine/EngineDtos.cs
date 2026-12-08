using System.Text.Json;
using System.Text.Json.Serialization;

namespace Consultologist.CopilotAgent.Core.Engine;

// The engine DTOs the agent needs, mirrored on the client side. Field names
// match the engine records so System.Text.Json binds them by name; only the
// members the agent actually sends or reads are modelled. Sources (engine repo
// Consultologist/Consultologist-Blazor):
//   - ConsultGenerationRequest, InputFilePayload, ConsultGenerationJobStartResponse
//       src/Consultologist.Api/Models/ConsultGenerationRequest.cs
//   - DocumentExtractionResponse
//       src/Consultologist.Api/Documents/DocumentExtractions.cs
//   - WorkflowPackage* responses
//       src/Consultologist.Api/Workflow/WorkflowPackageModels.cs

/// <summary>
/// The body of <c>POST ConsultGenerationJobs</c>. The agent assembles only the
/// three fields the intake flow fills: the typed <see cref="Inputs"/> map, the
/// document <see cref="InputFiles"/>, and the <see cref="WorkflowPackage"/> ref
/// it discovered. The engine computes extraction, canonicalisation, the
/// effective-input hash and provenance itself at job start — the agent never
/// supplies them (the verifiability boundary).
/// </summary>
public sealed record ConsultGenerationRequest
{
    /// <summary>The typed named-input map (declared id → value).</summary>
    public Dictionary<string, ConsultInputValue>? Inputs { get; init; }

    /// <summary>Slots filled by documents; per slot a list in supplied order.</summary>
    public Dictionary<string, List<InputFilePayload>>? InputFiles { get; init; }

    /// <summary>The package ref (e.g. <c>name@vYYYY.MM.N</c>); null lets the
    /// engine use the account's pin. The agent echoes the ref it discovered.</summary>
    public string? WorkflowPackage { get; init; }
}

/// <summary>
/// A document supplied for an input slot. System.Text.Json serialises
/// <see cref="Content"/> as base64, so it rides the JSON body — no multipart.
/// No filename: it can itself be PHI and the engine dispatches on content.
/// </summary>
public sealed record InputFilePayload(string ContentType, byte[] Content);

/// <summary>The result of <c>POST DocumentExtractions</c> (preview).</summary>
public sealed record DocumentExtractionResponse(string Text, string Extractor, int? PageCount);

/// <summary>The <c>202</c> body of <c>POST ConsultGenerationJobs</c>.</summary>
public sealed record ConsultGenerationJobStartResponse(string JobId, string StatusUrl);

/// <summary>
/// The poll result of <c>GET ConsultGenerationJobs/{jobId}</c> — only the
/// members the agent surfaces to the clinician. The engine record is larger.
/// </summary>
public sealed record ConsultGenerationJobResponse
{
    public string Status { get; init; } = "";

    /// <summary>5–30 only: the engine sets it from completed sections, which a 31 run
    /// never has. Read <see cref="ConsultOutcome"/>, not this, for a verdict.</summary>
    public bool Success { get; init; }

    /// <summary>The record storage version; 12 and later keep results as rows (specVersion 31).</summary>
    public int? SchemaVersion { get; init; }

    /// <summary>The single rendered deliverable (Completed single-result jobs).</summary>
    public string? AssembledDocument { get; init; }

    /// <summary>The per-deliverable documents (v7+ multi-result packages).</summary>
    public IReadOnlyList<ConsultGenerationResultDocumentResponse>? AssembledDocuments { get; init; }

    /// <summary>The engine's effective-input hash — proof the agent surfaces, never supplies.</summary>
    public string? EffectiveInputHash { get; init; }

    public string? WorkflowPackage { get; init; }

    public string? PackageTitle { get; init; }

    // Progress + the error fields the agent reports on a failed run.
    public int? TotalBlockCount { get; init; }

    public int? CompletedBlockCount { get; init; }

    public int? FailedBlockCount { get; init; }

    public string? RuntimeFailureError { get; init; }

    public string? StartFailure { get; init; }

    public string? AnalysisError { get; init; }
}

/// <summary>One rendered deliverable of a completed multi-result job.</summary>
public sealed record ConsultGenerationResultDocumentResponse(
    string ResultId,
    string Label,
    string? Text = null,
    string? DocumentHash = null);

/// <summary>
/// The engine's job-status vocabulary (`ConsultGenerationJobStatuses`): the
/// non-terminal states <c>Queued</c>, <c>Scheduled</c>, <c>Running</c> and the
/// terminal states <c>Completed</c>, <c>Failed</c>, <c>Cancelled</c>. The poller
/// asks only "is this terminal?" so any transient/unknown status keeps it
/// polling rather than reporting a premature failure.
/// </summary>
public static class JobStatus
{
    public const string Queued = "Queued";
    public const string Scheduled = "Scheduled";
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";

    private static readonly HashSet<string> Terminal =
        new(StringComparer.OrdinalIgnoreCase) { Completed, Failed, Cancelled };

    /// <summary>True once the job has reached a terminal state and will not change.</summary>
    public static bool IsTerminal(string status) => status is not null && Terminal.Contains(status);
}

// ----- Package discovery (GET WorkflowPackages/Current) -----

/// <summary>
/// The pin-resolved package as the setup form (and now the agent) sees it. The
/// agent renders <see cref="Inputs"/> into the Adaptive Card and offers
/// <see cref="Macros"/> as per-run choices. Mirrors the engine's
/// <c>WorkflowPackageResponse</c>.
/// </summary>
public sealed record WorkflowPackageResponse(
    string Name,
    string Version,
    int SpecVersion,
    IReadOnlyList<WorkflowPackageInputResponse>? Inputs = null,
    IReadOnlyList<WorkflowPackageMacroResponse>? Macros = null,
    string? Title = null)
{
    /// <summary>The ref the agent echoes back in <see cref="ConsultGenerationRequest.WorkflowPackage"/>.</summary>
    [JsonIgnore]
    public string Ref => $"{Name}@{Version}";

    /// <summary>The first specVersion whose inputs carry <see cref="WorkflowPackageInputResponse.Format"/>.</summary>
    public const int FormatSpecVersion = 31;

    /// <summary>True for a package at specVersion 31 or later: its inputs carry
    /// <see cref="WorkflowPackageInputResponse.Format"/> and <see cref="WorkflowPackageInputResponse.Channel"/>,
    /// a blank optional input is sent as <c>null</c>, and its per-run macro choices
    /// arrive as optional boolean inputs.</summary>
    [JsonIgnore]
    public bool HasFormats => SpecVersion >= FormatSpecVersion;

    /// <summary>Whether the package offers any per-run macro choice. <c>null</c>
    /// (none declared, at 12–30) and <c>[]</c> (always, at 31) both mean none.</summary>
    [JsonIgnore]
    public bool HasMacroChoices => Macros is { Count: > 0 };
}

/// <summary>
/// One declared input slot — one typed field on the intake card. The members
/// and their order mirror the engine's record exactly; every one after
/// <see cref="Required"/> is a trailing optional the engine added by addition.
/// </summary>
/// <param name="ExpectedContent">v13: the declared content channel; at 31 the
///   same value as <paramref name="Channel"/>.</param>
/// <param name="Types">v14: a union input's accepted types; <c>null</c> at 31.</param>
/// <param name="Format">31: the input's format as a self-contained JSON Schema
///   (its <c>$id</c>s kept, its <c>$ref</c>s resolved within the document, titles
///   and annotations kept); <c>null</c> below 31.</param>
/// <param name="Channel">31: the input's <c>channel</c> (<c>transcript</c>,
///   <c>image</c>, <c>ambient-note</c>, <c>form</c>); <c>null</c> when it has
///   none and below 31.</param>
public sealed record WorkflowPackageInputResponse(
    string Id,
    string Label,
    bool Required,
    string? Type = null,
    IReadOnlyList<string>? Values = null,
    WorkflowPackageElementResponse? Items = null,
    IReadOnlyList<WorkflowPackageFieldResponse>? Fields = null,
    string? ExpectedContent = null,
    IReadOnlyList<string>? Types = null,
    JsonElement? Format = null,
    string? Channel = null);

/// <summary>One declared field of an object input.</summary>
public sealed record WorkflowPackageFieldResponse(
    string Id,
    string Label,
    bool Required,
    string? Type = null,
    IReadOnlyList<string>? Values = null,
    WorkflowPackageElementResponse? Items = null,
    IReadOnlyList<WorkflowPackageFieldResponse>? Fields = null);

/// <summary>The resolved shape of one array element.</summary>
public sealed record WorkflowPackageElementResponse(
    string Type,
    WorkflowPackageElementResponse? Items = null,
    IReadOnlyList<WorkflowPackageFieldResponse>? Fields = null,
    IReadOnlyList<string>? Values = null);

/// <summary>One optional macro offered as a per-run choice.</summary>
public sealed record WorkflowPackageMacroResponse(string Id, string Label, bool Default);

/// <summary>The declared input type names (engine's <c>WorkflowInputTypes</c>).</summary>
public static class WorkflowInputTypes
{
    public const string Text = "text";
    public const string Date = "date";
    public const string Enum = "enum";
    public const string Boolean = "boolean";
    public const string Number = "number";
    public const string Object = "object";
    public const string Array = "array";
}
