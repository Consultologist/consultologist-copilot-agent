using System.Text.Json;
using System.Text.Json.Nodes;

using Consultologist.CopilotAgent.Core.Engine;
using Consultologist.CopilotAgent.Core.Intake;

using Xunit;

namespace Consultologist.CopilotAgent.Tests;

/// <summary>
/// At 31 an optional boolean is offered as three states (unset, yes, no), and a
/// blank optional value, an unset boolean included, is sent as <c>null</c>: at
/// the top level, and for a nullable field inside an object, whose format lists
/// every field in <c>required</c>. Below 31 nothing changes. Fictional values only.
/// </summary>
public class V31BlankInputTests
{
    private static WorkflowPackageResponse At(int specVersion, params WorkflowPackageInputResponse[] inputs) =>
        new("example-fictional-intake", "v2026.12.1", specVersion, Inputs: inputs, Macros: specVersion >= 31 ? [] : null);

    private static WorkflowPackageResponse At31(params WorkflowPackageInputResponse[] inputs) => At(31, inputs);

    private static JsonObject Field(WorkflowPackageResponse package, string id) =>
        IntakeCardBuilder.Build(package)["body"]!.AsArray().OfType<JsonObject>().Single(node => (string?)node["id"] == id);

    private static string Wire(IntakeReadResult result) => JsonSerializer.Serialize(result.Inputs);

    private static readonly WorkflowPackageInputResponse IncludeBilling =
        new("include_billing", "Include the billing section", false, WorkflowInputTypes.Boolean);

    // ---- the card ----------------------------------------------------------------------------------------------------

    [Fact]
    public void An_optional_boolean_is_three_states_starting_unset()
    {
        var field = Field(At31(IncludeBilling), "include_billing");

        Assert.Equal("Input.ChoiceSet", (string?)field["type"]);
        Assert.Equal("expanded", (string?)field["style"]);
        Assert.Equal(IntakeCardBuilder.UnsetValue, (string?)field["value"]);
        Assert.Equal(
            [("Not set", IntakeCardBuilder.UnsetValue), ("Yes", "true"), ("No", "false")],
            field["choices"]!.AsArray().Select(c => ((string?)c!["title"], (string?)c["value"])));
        Assert.Null(field["isRequired"]);
    }

    [Fact]
    public void A_required_boolean_stays_a_toggle()
    {
        var field = Field(At31(new WorkflowPackageInputResponse("consent", "Consent recorded", true, WorkflowInputTypes.Boolean)), "consent");

        Assert.Equal("Input.Toggle", (string?)field["type"]);
    }

    [Fact]
    public void A_nullable_boolean_field_in_an_object_is_three_states()
    {
        var package = At31(new WorkflowPackageInputResponse(
            "visit", "Visit", true, WorkflowInputTypes.Object,
            Fields: [new WorkflowPackageFieldResponse("interpreter", "Interpreter needed", false, WorkflowInputTypes.Boolean)]));

        Assert.Equal("Input.ChoiceSet", (string?)Field(package, "visit~interpreter")["type"]);
    }

    [Fact]
    public void Below_31_an_optional_boolean_stays_a_toggle()
    {
        Assert.Equal("Input.Toggle", (string?)Field(At(30, IncludeBilling), "include_billing")["type"]);
    }

    // ---- the read ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("true", "{\"include_billing\":true}")]
    [InlineData("false", "{\"include_billing\":false}")]
    [InlineData(IntakeCardBuilder.UnsetValue, "{\"include_billing\":null}")]
    [InlineData("", "{\"include_billing\":null}")]
    public void An_optional_boolean_reads_yes_no_or_null(string submitted, string wire)
    {
        var result = IntakeCardReader.Read(At31(IncludeBilling), new JsonObject { ["include_billing"] = submitted });

        Assert.True(result.IsValid);
        Assert.Equal(wire, Wire(result));
    }

    [Fact]
    public void An_untouched_optional_boolean_is_sent_as_null()
    {
        var result = IntakeCardReader.Read(At31(IncludeBilling), new JsonObject());

        Assert.Equal("{\"include_billing\":null}", Wire(result));
    }

    [Fact]
    public void A_blank_optional_input_is_sent_as_null()
    {
        var result = IntakeCardReader.Read(
            At31(
                new WorkflowPackageInputResponse("note", "Note", false, WorkflowInputTypes.Text),
                new WorkflowPackageInputResponse("seen_on", "Seen on", false, WorkflowInputTypes.Date),
                new WorkflowPackageInputResponse("dose", "Dose", false, WorkflowInputTypes.Number),
                new WorkflowPackageInputResponse("side", "Side", false, WorkflowInputTypes.Enum, ["left", "right"]),
                new WorkflowPackageInputResponse("problems", "Problems", false, WorkflowInputTypes.Array, Items: new WorkflowPackageElementResponse("text"))),
            new JsonObject { ["note"] = "", ["dose"] = "" });

        Assert.True(result.IsValid);
        Assert.Equal("{\"note\":null,\"seen_on\":null,\"dose\":null,\"side\":null,\"problems\":null}", Wire(result));
    }

    [Fact]
    public void A_required_blank_input_is_still_missing()
    {
        var result = IntakeCardReader.Read(
            At31(new WorkflowPackageInputResponse("reason", "Reason", true, WorkflowInputTypes.Text)), new JsonObject());

        Assert.Equal(["reason"], result.MissingRequired);
        Assert.Empty(result.Inputs);
    }

    [Fact]
    public void Below_31_a_blank_optional_input_is_left_out()
    {
        var result = IntakeCardReader.Read(
            At(30, new WorkflowPackageInputResponse("note", "Note", false, WorkflowInputTypes.Text), IncludeBilling),
            new JsonObject());

        Assert.Equal("{\"include_billing\":false}", Wire(result));
    }

    private static readonly WorkflowPackageInputResponse Visit = new(
        "visit", "Visit", false, WorkflowInputTypes.Object,
        Fields:
        [
            new WorkflowPackageFieldResponse("seen", "Date seen", true, WorkflowInputTypes.Date),
            new WorkflowPackageFieldResponse("notes", "Notes", false, WorkflowInputTypes.Text),
            new WorkflowPackageFieldResponse("interpreter", "Interpreter needed", false, WorkflowInputTypes.Boolean),
        ]);

    [Fact]
    public void An_object_sends_every_field_its_blank_nullable_ones_as_null()
    {
        var result = IntakeCardReader.Read(At31(Visit), new JsonObject { ["visit~seen"] = "2026-12-01" });

        Assert.True(result.IsValid);
        Assert.Equal("{\"visit\":{\"seen\":\"2026-12-01\",\"notes\":null,\"interpreter\":null}}", Wire(result));
    }

    [Fact]
    public void An_object_with_a_required_field_blank_reports_that_field()
    {
        var result = IntakeCardReader.Read(At31(Visit), new JsonObject { ["visit~notes"] = "Fictional note." });

        Assert.Equal(["visit~seen"], result.MissingRequired);
    }

    [Fact]
    public void An_optional_object_left_wholly_blank_is_null_and_not_missing()
    {
        var result = IntakeCardReader.Read(At31(Visit), new JsonObject { ["visit~interpreter"] = IntakeCardBuilder.UnsetValue });

        Assert.True(result.IsValid);
        Assert.Equal("{\"visit\":null}", Wire(result));
    }

    [Fact]
    public void A_required_object_left_wholly_blank_is_missing()
    {
        var result = IntakeCardReader.Read(At31(Visit with { Required = true }), new JsonObject());

        Assert.Contains("visit", result.MissingRequired);
        Assert.Contains("visit~seen", result.MissingRequired);
    }
}
