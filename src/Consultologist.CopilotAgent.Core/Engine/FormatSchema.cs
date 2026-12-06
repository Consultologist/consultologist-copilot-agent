using System.Text.Json;
using System.Text.Json.Nodes;

namespace Consultologist.CopilotAgent.Core.Engine;

/// <summary>
/// A cursor over a 31 input's <see cref="WorkflowPackageInputResponse.Format"/>:
/// one compound JSON Schema document whose named formats sit under the root's
/// <c>$defs</c>, each with its <c>$id</c>, and whose references are written by
/// that <c>$id</c> (a URN) or, inside a format file's own definitions, as
/// <c>#/$defs/&lt;key&gt;</c> against that file. The agent reads it for one
/// thing the other members don't carry: the titles of a labelled <c>oneOf</c>.
/// It needs no registry, and never throws on a document: anything it can't
/// follow (an unknown reference, a cycle, a schema of <c>false</c>) gives no
/// titles, and the card falls back to the bare values.
/// </summary>
public sealed class FormatSchema
{
    /// <summary>The most references, <c>allOf</c>s and nullable <c>anyOf</c>s
    /// followed for one step; past it the schema is treated as unreadable.</summary>
    private const int MaxFollow = 64;

    private readonly JsonObject root;
    private readonly JsonNode? node;

    /// <summary>The nearest enclosing schema resource (an object with an
    /// <c>$id</c>, or the root), against which a <c>#/$defs/</c> pointer resolves.</summary>
    private readonly JsonObject resource;

    private FormatSchema(JsonObject root, JsonNode? node, JsonObject resource)
    {
        this.root = root;
        this.node = node;
        this.resource = resource;
    }

    /// <summary>A cursor at the root of <paramref name="format"/>; <c>null</c>
    /// when there is no format (below 31) or it is not a schema object.</summary>
    public static FormatSchema? Of(JsonElement? format)
    {
        if (format is not { ValueKind: JsonValueKind.Object } element)
        {
            return null;
        }

        var root = JsonNode.Parse(element.GetRawText())!.AsObject();
        return new FormatSchema(root, root, root);
    }

    /// <summary>The schema of property <paramref name="name"/> of this object
    /// schema; <c>null</c> when there is none.</summary>
    public FormatSchema? Property(string name) =>
        Resolve() is ({ } schema, var at) && schema["properties"] is JsonObject properties
            && properties.TryGetPropertyValue(name, out var property) && property is not null
            ? new FormatSchema(root, property, at)
            : null;

    /// <summary>The schema of this array schema's elements; <c>null</c> when there is none.</summary>
    public FormatSchema? Items() =>
        Resolve() is ({ } schema, var at) && schema["items"] is JsonObject items
            ? new FormatSchema(root, items, at)
            : null;

    /// <summary>
    /// The labelled choices of this schema, <c>const</c> to <c>title</c>, from
    /// its <c>oneOf</c>; <c>null</c> for a plain <c>enum</c> (bare values, no
    /// labels) or anything that is not an enumerated string. An entry with no
    /// <c>title</c> is left out, so its value shows as written.
    /// </summary>
    public IReadOnlyDictionary<string, string>? ChoiceTitles()
    {
        if (Resolve() is not ({ } schema, _) || schema["oneOf"] is not JsonArray entries)
        {
            return null;
        }

        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries.OfType<JsonObject>())
        {
            if (Text(entry["const"]) is { } value && Text(entry["title"]) is { Length: > 0 } title)
            {
                titles.TryAdd(value, title);
            }
        }

        return titles.Count > 0 ? titles : null;
    }

    /// <summary>
    /// This schema with its indirection followed: a <c>$ref</c> to the entry it
    /// names (members beside it are annotations), an <c>allOf</c> of one member,
    /// and an <c>anyOf</c> of one type and <c>null</c> (a nullable field) to that
    /// type. <c>(null, _)</c> when it can't be followed.
    /// </summary>
    private (JsonObject? Schema, JsonObject Resource) Resolve()
    {
        var current = node;
        var at = resource;
        for (var step = 0; step < MaxFollow; step++)
        {
            if (current is not JsonObject schema)
            {
                return (null, at);
            }

            if (schema.ContainsKey("$id"))
            {
                at = schema;
            }

            if (schema["$ref"] is { } reference)
            {
                (current, at) = Lookup(Text(reference), at);
                continue;
            }

            if (schema["allOf"] is JsonArray { Count: 1 } all)
            {
                current = all[0];
                continue;
            }

            if (schema["anyOf"] is JsonArray members)
            {
                var others = members.Where(member => !IsNull(member)).ToList();
                if (others.Count == 1)
                {
                    current = others[0];
                    continue;
                }
            }

            return (schema, at);
        }

        return (null, at);
    }

    private (JsonNode? Target, JsonObject Resource) Lookup(string? reference, JsonObject at)
    {
        const string Local = "#/$defs/";
        if (reference is null)
        {
            return (null, at);
        }

        if (reference == "#")
        {
            return (root, root);
        }

        if (reference.StartsWith(Local, StringComparison.Ordinal))
        {
            var key = reference[Local.Length..];
            if (at["$defs"] is JsonObject own && own[key] is { } local)
            {
                return (local, at);
            }

            return (root["$defs"] is JsonObject defs ? defs[key] : null, root);
        }

        if (Text(root["$id"]) == reference)
        {
            return (root, root);
        }

        if (root["$defs"] is JsonObject entries)
        {
            foreach (var (_, entry) in entries)
            {
                if (entry is JsonObject named && Text(named["$id"]) == reference)
                {
                    return (named, named);
                }
            }
        }

        return (null, at);
    }

    private static bool IsNull(JsonNode? member) =>
        member is JsonObject schema && Text(schema["type"]) == "null" && schema.Count(p => p.Key != "title" && p.Key != "description") == 1;

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}
