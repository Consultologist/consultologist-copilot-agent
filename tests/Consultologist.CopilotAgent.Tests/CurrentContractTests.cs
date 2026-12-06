using System.Text.Json;

using Consultologist.CopilotAgent.Core.Engine;

using Xunit;

namespace Consultologist.CopilotAgent.Tests;

/// <summary>
/// The <c>GET WorkflowPackages/Current</c> body as the engine writes it: records
/// serialise PascalCase with every member present, nulls included. The agent
/// reads it with the web defaults (case-insensitive), as
/// <see cref="EngineApiClient"/> does. Fictional values only.
/// </summary>
public class CurrentContractTests
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);

    internal static WorkflowPackageResponse Parse(string json) =>
        JsonSerializer.Deserialize<WorkflowPackageResponse>(json, WireOptions)!;

    private const string At30 = """
        {"Name":"example-fictional-intake","Version":"v2026.11.3","SpecVersion":30,
         "Blocks":[{"Id":"plan","Name":"Plan"}],
         "Inputs":[{"Id":"reason","Label":"Reason for referral","Required":true,"Type":"text","Values":null,
                    "Items":null,"Fields":null,"ExpectedContent":"transcript","Types":null,"Format":null,"Channel":null}],
         "Results":[{"Id":"note","Label":"Note"}],"Title":"Fictional intake","Macros":null}
        """;

    private const string At31 = """
        {"Name":"example-fictional-intake","Version":"v2026.12.1","SpecVersion":31,
         "Blocks":[{"Id":"node.plan","Name":"Plan"}],
         "Inputs":[{"Id":"reason","Label":"Reason for referral","Required":true,"Type":"text","Values":null,
                    "Items":null,"Fields":null,"ExpectedContent":"transcript","Types":null,
                    "Format":{"$id":"urn:consultologist:spec:31:format:plaintext","contentMediaType":"text/plain","type":"string"},
                    "Channel":"transcript"}],
         "Results":[{"Id":"deliverable.note","Label":"Note"}],"Title":"Fictional intake","Macros":[]}
        """;

    [Fact]
    public void Input_record_mirrors_the_engine_members_in_order()
    {
        var parameters = typeof(WorkflowPackageInputResponse).GetConstructors().Single().GetParameters();

        Assert.Equal(
            ["Id", "Label", "Required", "Type", "Values", "Items", "Fields", "ExpectedContent", "Types", "Format", "Channel"],
            parameters.Select(p => p.Name));
    }

    [Fact]
    public void A_30_body_reads_with_no_format_and_no_channel()
    {
        var input = Parse(At30).Inputs!.Single();

        Assert.Null(input.Format);
        Assert.Null(input.Channel);
        Assert.Equal("transcript", input.ExpectedContent);
        Assert.Null(input.Types);
    }

    [Fact]
    public void A_31_body_reads_its_format_and_channel()
    {
        var package = Parse(At31);
        var input = package.Inputs!.Single();

        Assert.Equal(31, package.SpecVersion);
        Assert.Equal("transcript", input.Channel);
        Assert.Equal("transcript", input.ExpectedContent);
        Assert.NotNull(input.Format);
        Assert.Equal("urn:consultologist:spec:31:format:plaintext", input.Format!.Value.GetProperty("$id").GetString());
    }

    [Fact]
    public void A_31_body_has_empty_macros_which_offer_no_choices()
    {
        var package = Parse(At31);

        Assert.NotNull(package.Macros);
        Assert.Empty(package.Macros!);
        Assert.False(package.HasMacroChoices);
    }

    [Fact]
    public void Null_macros_also_offer_no_choices()
    {
        Assert.False(Parse(At30).HasMacroChoices);
    }

    [Fact]
    public void The_cached_package_round_trips_its_format()
    {
        // The agent caches the package between the card and its submit turn.
        var package = Parse(At31);
        var copy = JsonSerializer.Deserialize<WorkflowPackageResponse>(JsonSerializer.Serialize(package, WireOptions), WireOptions)!;

        var format = copy.Inputs!.Single().Format!.Value;
        Assert.Equal("text/plain", format.GetProperty("contentMediaType").GetString());
        Assert.Equal("transcript", copy.Inputs!.Single().Channel);
    }
}
