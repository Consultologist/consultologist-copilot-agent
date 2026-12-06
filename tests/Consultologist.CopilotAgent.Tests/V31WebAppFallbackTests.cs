using System.Text.Json.Nodes;

using Consultologist.CopilotAgent.Core.Engine;
using Consultologist.CopilotAgent.Core.Intake;

using Xunit;

namespace Consultologist.CopilotAgent.Tests;

/// <summary>
/// At 31 an input the card can't render (no row of the engine's Type table, an
/// array of structured rows, an image-only channel) means the card shows
/// <i>"This workflow needs the web app"</i> with a link, and offers no way to
/// start a job. Below 31 the card is as it was. Fictional values only.
/// </summary>
public class V31WebAppFallbackTests
{
    private static WorkflowPackageResponse At(int specVersion, params WorkflowPackageInputResponse[] inputs) =>
        new("example-fictional-intake", "v2026.12.1", specVersion, Inputs: inputs, Title: "Fictional intake");

    private static readonly WorkflowPackageInputResponse Reason = new("reason", "Reason for referral", true, WorkflowInputTypes.Text);

    private static readonly WorkflowPackageInputResponse Sections = new(
        "sections", "Sections to produce", true, WorkflowInputTypes.Array,
        Items: new WorkflowPackageElementResponse(
            WorkflowInputTypes.Object,
            Fields: [new WorkflowPackageFieldResponse("title", "Title", true, WorkflowInputTypes.Text)]));

    public static TheoryData<WorkflowPackageInputResponse> Unrenderable() => new()
    {
        Sections,
        // A shape the engine's Type table has no row for.
        new WorkflowPackageInputResponse("shape", "Shape", true, Type: null),
        // A type this agent does not know.
        new WorkflowPackageInputResponse("future", "Future", false, "geometry"),
        // An input whose only practical filling is a document upload.
        new WorkflowPackageInputResponse("photo", "Wound photo", true, WorkflowInputTypes.Text, Channel: "image"),
        // Structured rows inside an object, at any depth.
        new WorkflowPackageInputResponse(
            "visit", "Visit", true, WorkflowInputTypes.Object,
            Fields: [new WorkflowPackageFieldResponse("doses", "Doses", false, WorkflowInputTypes.Array,
                Items: new WorkflowPackageElementResponse(WorkflowInputTypes.Array, Items: new WorkflowPackageElementResponse("number")))]),
        // A field of no known shape.
        new WorkflowPackageInputResponse(
            "visit", "Visit", true, WorkflowInputTypes.Object,
            Fields: [new WorkflowPackageFieldResponse("odd", "Odd", true, Type: null)]),
    };

    [Theory]
    [MemberData(nameof(Unrenderable))]
    public void An_input_the_card_cannot_render_needs_the_web_app(WorkflowPackageInputResponse input)
    {
        var package = At(31, Reason, input);
        var card = IntakeCardBuilder.Build(package);

        Assert.True(IntakeCardBuilder.NeedsWebApp(package));
        var texts = card["body"]!.AsArray().OfType<JsonObject>().Select(node => (string?)node["text"]).ToList();
        Assert.Contains("This workflow needs the web app", texts);
        Assert.DoesNotContain(card["body"]!.AsArray().OfType<JsonObject>(), node => node["id"] is not null);
        var action = Assert.Single(card["actions"]!.AsArray())!.AsObject();
        Assert.Equal("Action.OpenUrl", (string?)action["type"]);
        Assert.Equal("https://app.consultologist.ai", (string?)action["url"]);
    }

    [Theory]
    [MemberData(nameof(Unrenderable))]
    public void A_submit_against_such_a_package_is_refused(WorkflowPackageInputResponse input)
    {
        var result = IntakeCardReader.Read(At(31, Reason, input), new JsonObject { ["reason"] = "Fictional referral." });

        Assert.True(result.NeedsWebApp);
        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("transcript")]
    [InlineData("ambient-note")]
    [InlineData("form")]
    [InlineData(null)]
    public void A_channel_the_card_can_fill_by_typing_is_rendered(string? channel)
    {
        var package = At(31, Reason with { Channel = channel, ExpectedContent = channel });

        Assert.False(IntakeCardBuilder.NeedsWebApp(package));
        Assert.Equal("Action.Execute", (string?)IntakeCardBuilder.Build(package)["actions"]![0]!["type"]);
        Assert.False(IntakeCardReader.Read(package, new JsonObject { ["reason"] = "Fictional referral." }).NeedsWebApp);
    }

    [Fact]
    public void Below_31_an_array_of_objects_keeps_its_note_and_the_submit_action()
    {
        var package = At(30, Reason, Sections);
        var card = IntakeCardBuilder.Build(package);

        Assert.False(IntakeCardBuilder.NeedsWebApp(package));
        Assert.Equal("Action.Execute", (string?)card["actions"]![0]!["type"]);
        Assert.Contains(
            card["body"]!.AsArray().OfType<JsonObject>(),
            node => ((string?)node["text"])?.Contains("use the web app for this package", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void Below_31_a_null_type_is_still_the_text_convention()
    {
        Assert.False(IntakeCardBuilder.NeedsWebApp(At(12, new WorkflowPackageInputResponse("consult_draft", "Draft", true, Type: null))));
    }
}
