using System.Net;
using System.Text;
using System.Text.Json;

using Consultologist.CopilotAgent.Core.Engine;

using Xunit;

namespace Consultologist.CopilotAgent.Tests;

/// <summary>
/// What the agent posts when a run ends. A 31 job (record storage 12) completes
/// with <c>Success = false</c> and no <c>AssembledDocument(s)</c>; its note is a
/// released deliverable row. The first live 31 run in Teams posted "The consult
/// failed: Completed" for a run that had released its note. Fictional text only.
/// </summary>
public class ConsultOutcomeTests
{
    private const string Hash = "sha256:0000000000000000000000000000000000000000000000000000000000000001";
    private const string NoteText = "History of Present Illness\n\nA fictional patient, Test Person, was referred for review.";

    private static ConsultGenerationJobResponse Job31(string status = JobStatus.Completed, string? error = null) => new()
    {
        Status = status,
        Success = false,
        SchemaVersion = 12,
        EffectiveInputHash = Hash,
        RuntimeFailureError = error,
    };

    private static RecordRowRef Deliverable(string key, string label, string state, string? reason = null) =>
        new(key, "deliverable", Json($$"""{"key":"{{key}}","label":"{{label}}","state":"{{state}}","stateReason":{{(reason is null ? "null" : $"\"{reason}\"")}}}"""));

    private static RecordRowText Fetched(string key, string? content, bool deleted = false) =>
        new(key, "deliverable", Json("{}"),
            content is null ? null : Json(JsonSerializer.Serialize(new { content })), deleted);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static Dictionary<string, RecordRowText?> By(params RecordRowText[] texts) =>
        texts.ToDictionary(t => t.Key, t => (RecordRowText?)t);

    [Fact]
    public void A_completed_31_run_posts_its_released_note_not_a_failure()
    {
        var rows = new[]
        {
            new RecordRowRef("delivery:deliverable.consult/pdf", "delivery", Json("""{"result":"not sent"}""")),
            Deliverable("deliverable.consult", "Consultation note", "released"),
        };

        var text = ConsultOutcome.DescribeRows(Job31(), rows, By(Fetched("deliverable.consult", NoteText)));

        Assert.DoesNotContain("failed", text);
        Assert.StartsWith(NoteText, text);
        Assert.EndsWith($"Effective-input hash: `{Hash}`", text);
    }

    [Fact]
    public void Only_released_deliverables_are_fetched()
    {
        var rows = new[]
        {
            Deliverable("deliverable.a", "A", "released"),
            Deliverable("deliverable.b", "B", "held"),
            new RecordRowRef("node.plan", "node", Json("""{"state":"released"}""")),
        };

        Assert.Equal(["deliverable.a"], ConsultOutcome.ReleasedDeliverableKeys(rows));
    }

    [Fact]
    public void A_deliverable_not_released_is_named_with_its_state_and_reason()
    {
        var rows = new[]
        {
            Deliverable("deliverable.consult", "Consultation note", "released"),
            Deliverable("deliverable.letter", "Referral letter", "held", "a check found a problem"),
        };

        var text = ConsultOutcome.DescribeRows(Job31(), rows, By(Fetched("deliverable.consult", NoteText)));

        Assert.StartsWith(NoteText, text);
        Assert.Contains("- Referral letter: held (a check found a problem).", text);
    }

    [Fact]
    public void A_completed_run_with_nothing_postable_says_so()
    {
        var rows = new[] { Deliverable("deliverable.consult", "Consultation note", "held") };

        var text = ConsultOutcome.DescribeRows(Job31(), rows, By());

        Assert.StartsWith("The consult completed, but no deliverable could be posted here.", text);
        Assert.Contains("- Consultation note: held.", text);
    }

    [Fact]
    public void A_released_note_whose_text_was_deleted_says_so()
    {
        var rows = new[] { Deliverable("deliverable.consult", "Consultation note", "released") };

        var text = ConsultOutcome.DescribeRows(Job31(), rows, By(Fetched("deliverable.consult", null, deleted: true)));

        Assert.Contains("Consultation note: released; its text has been deleted.", text);
    }

    [Fact]
    public void A_released_note_the_fetch_found_no_row_for_points_to_the_web_app()
    {
        var rows = new[] { Deliverable("deliverable.consult", "Consultation note", "released") };

        var text = ConsultOutcome.DescribeRows(Job31(), rows, new Dictionary<string, RecordRowText?> { ["deliverable.consult"] = null });

        Assert.Contains("Consultation note: released; its text couldn't be read here. Open it in the web app.", text);
    }

    [Fact]
    public void Several_released_deliverables_post_each_under_its_label()
    {
        var rows = new[]
        {
            Deliverable("deliverable.a", "Consultation note", "released"),
            Deliverable("deliverable.b", "Referral letter", "released"),
        };

        var text = ConsultOutcome.DescribeRows(Job31(), rows, By(Fetched("deliverable.a", "Note body."), Fetched("deliverable.b", "Letter body.")));

        Assert.StartsWith("**Consultation note**\n\nNote body.\n\n**Referral letter**\n\nLetter body.", text);
    }

    [Fact]
    public void Several_released_deliverables_too_long_for_one_message_post_their_labels()
    {
        var rows = new[]
        {
            Deliverable("deliverable.a", "Consultation note", "released"),
            Deliverable("deliverable.b", "Referral letter", "released"),
        };
        var big = new string('x', ConsultOutcome.MaxMessageChars);

        var text = ConsultOutcome.DescribeRows(Job31(), rows, By(Fetched("deliverable.a", big), Fetched("deliverable.b", "Letter body.")));

        Assert.StartsWith("Generated 2 deliverable(s): Consultation note, Referral letter. They are too long to post here; open them in the web app.", text);
        Assert.DoesNotContain(big, text);
    }

    [Fact]
    public void A_completed_run_with_no_deliverable_rows_says_completed()
    {
        var text = ConsultOutcome.DescribeRows(Job31(), [], By());

        Assert.StartsWith("The consult completed.", text);
    }

    [Theory]
    [InlineData(JobStatus.Failed, "The model service was unavailable.", "The consult failed: The model service was unavailable.")]
    [InlineData(JobStatus.Failed, null, "The consult failed.")]
    [InlineData(JobStatus.Cancelled, null, "The consult was cancelled.")]
    public void A_31_run_that_did_not_complete_never_echoes_a_bare_status(string status, string? error, string expected)
    {
        Assert.Equal(expected, ConsultOutcome.DescribeRows(Job31(status, error), [], By()));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(11, false)]
    [InlineData(12, true)]
    [InlineData(13, true)]
    public void Rows_are_read_from_record_storage_12(int? schemaVersion, bool expected)
    {
        Assert.Equal(expected, ConsultOutcome.HasRows(new ConsultGenerationJobResponse { SchemaVersion = schemaVersion }));
    }

    [Fact]
    public void A_5_to_30_run_still_reads_the_job_body()
    {
        var job = new ConsultGenerationJobResponse
        {
            Status = JobStatus.Completed, Success = true, SchemaVersion = 11, AssembledDocument = NoteText, EffectiveInputHash = Hash,
        };

        Assert.Equal($"{NoteText}\n\nEffective-input hash: `{Hash}`", ConsultOutcome.Describe(job));
    }

    // ----- the client against the engine's wire shapes -----

    /// <summary>The job body as the engine writes it at 31 (PascalCase, the members that matter).</summary>
    private const string Job31Body = """
        {"JobId":"job-1","Status":"Completed","Success":false,"SchemaVersion":12,"PackageSpecVersion":31,
         "AssembledDocument":null,"AssembledDocuments":null,"RuntimeFailureError":null,"StartFailure":null,
         "AnalysisError":null,"EffectiveInputHash":"sha256:0000000000000000000000000000000000000000000000000000000000000001"}
        """;

    /// <summary>RecordRoutes answers camelCase.</summary>
    private const string RowsBody = """
        {"rows":[
          {"key":"deliverable.consult","section":"deliverable","row":{"key":"deliverable.consult","label":"Consultation note","state":"released","stateReason":null}},
          {"key":"delivery:deliverable.consult/pdf","section":"delivery","row":{"result":"not sent"}}]}
        """;

    private const string RowBody = """
        {"key":"deliverable.consult","section":"deliverable","row":{"state":"released"},
         "text":{"content":"A fictional note for Test Person.","spots":{},"neutral":null},"textDeleted":false}
        """;

    [Fact]
    public async Task The_client_reads_a_31_job_and_posts_its_note()
    {
        var handler = new StubHandler(request => request.RequestUri!.PathAndQuery switch
        {
            "/api/ConsultGenerationJobs/job-1/Rows" => (HttpStatusCode.OK, RowsBody),
            "/api/ConsultGenerationJobs/job-1/Rows?key=deliverable.consult" => (HttpStatusCode.OK, RowBody),
            _ => (HttpStatusCode.NotFound, ""),
        });
        var engine = new EngineApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://engine.example/api/") });
        var job = JsonSerializer.Deserialize<ConsultGenerationJobResponse>(Job31Body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        var text = await engine.DescribeOutcomeAsync("token", "job-1", job);

        Assert.StartsWith("A fictional note for Test Person.", text);
        Assert.All(handler.Seen, auth => Assert.Equal("Bearer token", auth));
    }

    [Fact]
    public async Task A_row_the_job_does_not_have_reads_as_null()
    {
        var engine = new EngineApiClient(new HttpClient(new StubHandler(_ => (HttpStatusCode.NotFound, """{"error":"The job has no row with that key."}""")))
        {
            BaseAddress = new Uri("https://engine.example/api/"),
        });

        Assert.Null(await engine.GetJobRowAsync("token", "job-1", "deliverable.none"));
    }

    [Fact]
    public async Task A_failed_31_job_reads_no_rows()
    {
        var handler = new StubHandler(_ => (HttpStatusCode.InternalServerError, ""));
        var engine = new EngineApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://engine.example/api/") });

        var text = await engine.DescribeOutcomeAsync("token", "job-1", Job31(JobStatus.Failed, "The model service was unavailable."));

        Assert.Equal("The consult failed: The model service was unavailable.", text);
        Assert.Empty(handler.Seen);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        public List<string> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add(request.Headers.Authorization?.ToString() ?? "");
            var (status, body) = answer(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
