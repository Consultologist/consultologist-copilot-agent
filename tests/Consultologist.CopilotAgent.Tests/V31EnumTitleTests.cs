using System.Text.Json.Nodes;

using Consultologist.CopilotAgent.Core.Engine;
using Consultologist.CopilotAgent.Core.Intake;

using Xunit;

namespace Consultologist.CopilotAgent.Tests;

/// <summary>
/// At 31 an enum's choices show the labelled <c>oneOf</c> titles read from the
/// input's <c>Format</c>, and send the <c>const</c>; a plain <c>enum</c> shows
/// its bare values. The bodies are shaped as the engine writes them
/// (<c>V31PackageDescription</c>): a compound document, references by
/// <c>$id</c> URN to entries under the root's <c>$defs</c>. Fictional values only.
/// </summary>
public class V31EnumTitleTests
{
    private static WorkflowPackageResponse Package(string inputsJson) => CurrentContractTests.Parse($$"""
        {"Name":"example-fictional-intake","Version":"v2026.12.1","SpecVersion":31,"Title":"Fictional intake","Macros":[],
         "Inputs":{{inputsJson}}}
        """);

    private static JsonObject Field(WorkflowPackageResponse package, string id) =>
        IntakeCardBuilder.Build(package)["body"]!.AsArray().OfType<JsonObject>().Single(node => (string?)node["id"] == id);

    private static List<(string? Title, string? Value)> Choices(JsonObject field) =>
        field["choices"]!.AsArray().Select(c => ((string?)c!["title"], (string?)c["value"])).ToList();

    [Fact]
    public void A_labelled_oneOf_shows_its_titles_and_sends_its_consts()
    {
        var package = Package("""
            [{"Id":"visit_type","Label":"Visit type","Required":true,"Type":"enum","Values":["new_patient","follow_up"],
              "Format":{"oneOf":[{"const":"new_patient","title":"New patient"},{"const":"follow_up","title":"Follow-up"}],"type":"string"},
              "Channel":null}]
            """);

        Assert.Equal([("New patient", "new_patient"), ("Follow-up", "follow_up")], Choices(Field(package, "visit_type")));
    }

    [Fact]
    public void A_plain_enum_shows_its_bare_values()
    {
        var package = Package("""
            [{"Id":"side","Label":"Side","Required":true,"Type":"enum","Values":["left","right"],
              "Format":{"enum":["left","right"],"type":"string"},"Channel":null}]
            """);

        Assert.Equal([("left", "left"), ("right", "right")], Choices(Field(package, "side")));
    }

    [Fact]
    public void A_named_format_reached_by_its_urn_gives_its_titles()
    {
        var package = Package("""
            [{"Id":"urgency","Label":"Urgency","Required":true,"Type":"enum","Values":["routine","urgent"],
              "Format":{"$ref":"urn:consultologist:package:example-fictional-intake@v2026.12.1:format:urgency","description":"How soon.",
                "$defs":{"urgency":{"$id":"urn:consultologist:package:example-fictional-intake@v2026.12.1:format:urgency",
                  "oneOf":[{"const":"routine","title":"Routine"},{"const":"urgent","title":"Urgent (within a week)"}],"type":"string"}}},
              "Channel":null}]
            """);

        Assert.Equal([("Routine", "routine"), ("Urgent (within a week)", "urgent")], Choices(Field(package, "urgency")));
    }

    [Fact]
    public void An_object_field_reads_its_titles_from_its_property_at_any_depth()
    {
        var package = Package("""
            [{"Id":"visit","Label":"Visit","Required":true,"Type":"object",
              "Fields":[{"Id":"details","Label":"Details","Required":true,"Type":"object",
                         "Fields":[{"Id":"route","Label":"Route","Required":false,"Type":"enum","Values":["oral","iv"]}]}],
              "Format":{"$id":"urn:consultologist:package:example-fictional-intake@v2026.12.1:format:visit",
                "additionalProperties":false,"required":["details"],"type":"object",
                "properties":{"details":{"$ref":"urn:consultologist:package:example-fictional-intake@v2026.12.1:format:details","title":"Details"}},
                "$defs":{"details":{"$id":"urn:consultologist:package:example-fictional-intake@v2026.12.1:format:details",
                  "additionalProperties":false,"required":["route"],"type":"object",
                  "properties":{"route":{"anyOf":[{"$ref":"#/$defs/route"},{"type":"null"}],"title":"Route"}},
                  "$defs":{"route":{"oneOf":[{"const":"oral","title":"By mouth"},{"const":"iv","title":"Intravenous"}],"type":"string"}}}}},
              "Channel":null}]
            """);

        Assert.Equal([("By mouth", "oral"), ("Intravenous", "iv")], Choices(Field(package, "visit~details~route")));
    }

    [Fact]
    public void A_value_with_no_title_in_the_format_shows_the_value()
    {
        var package = Package("""
            [{"Id":"side","Label":"Side","Required":true,"Type":"enum","Values":["left","right"],
              "Format":{"oneOf":[{"const":"left","title":"Left side"},{"const":"right"}],"type":"string"},"Channel":null}]
            """);

        Assert.Equal([("Left side", "left"), ("right", "right")], Choices(Field(package, "side")));
    }

    [Fact]
    public void A_format_the_run_holds_as_false_gives_no_titles()
    {
        var schema = FormatSchema.Of(System.Text.Json.JsonDocument.Parse("false").RootElement);

        Assert.Null(schema);
    }

    [Fact]
    public void A_reference_cycle_ends_without_titles()
    {
        var schema = FormatSchema.Of(System.Text.Json.JsonDocument.Parse(
            """{"$ref":"#/$defs/a","$defs":{"a":{"$ref":"#/$defs/b"},"b":{"$ref":"#/$defs/a"}}}""").RootElement);

        Assert.NotNull(schema);
        Assert.Null(schema!.ChoiceTitles());
    }
}
