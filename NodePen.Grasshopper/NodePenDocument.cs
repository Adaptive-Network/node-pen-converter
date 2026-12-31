using System.Text.Json;
using System.Text.Json.Serialization;

namespace NodePen.Grasshopper;

// The parts of a NodePen document that the converter reads. The source of truth is `src/types`.

public sealed record NodePenDocument
{
    public string Id { get; init; } = "";
    public DocumentMeta Meta { get; init; } = new();
    public Dictionary<string, DocumentNode> Nodes { get; init; } = [];
    public Dictionary<string, DocumentGroup> Groups { get; init; } = [];
    public DocumentControls Controls { get; init; } = new();
    public DocumentSettings Settings { get; init; } = new();

    public static NodePenDocument Parse(string json) =>
        JsonSerializer.Deserialize<NodePenDocument>(json, NodePenJson.Options)
        ?? throw new JsonException("The NodePen document is empty.");
}

public sealed record DocumentMeta
{
    public string Name { get; init; } = "";
    public string? Description { get; init; }
    public string? Language { get; init; }
}

public sealed record DocumentSettings
{
    public string Units { get; init; } = "mm";
}

public sealed record DocumentNode
{
    public string InstanceId { get; init; } = "";
    public string TemplateId { get; init; } = "";
    public Position Position { get; init; } = new();
    public Dimensions Dimensions { get; init; } = new();
    public NodeStatus Status { get; init; } = new();
    public Dictionary<string, List<PortReference>> Sources { get; init; } = [];
    public Dictionary<string, DataTree> Values { get; init; } = [];
    public Dictionary<string, int> Inputs { get; init; } = [];
    public Dictionary<string, int> Outputs { get; init; } = [];
    public Dictionary<string, PortConfiguration> PortConfigurations { get; init; } = [];
    /// <summary>Its shape depends on the kind of node, so it is read where it is used.</summary>
    public JsonElement? NodeConfiguration { get; init; }
}

public sealed record Position(double X = 0, double Y = 0);

public sealed record Dimensions(double Width = 0, double Height = 0);

public sealed record NodeStatus(bool IsEnabled = true, bool IsVisible = true, bool IsProvisional = false);

public sealed record PortReference(string NodeInstanceId, string PortInstanceId);

public sealed record PortConfiguration
{
    public string? Label { get; init; }
    public string? Description { get; init; }
    public string? TypeName { get; init; }
    public List<string> Flags { get; init; } = [];
    public string? Access { get; init; }
}

public sealed record DataTree
{
    public List<DataTreeBranch> Branches { get; init; } = [];
}

public sealed record DataTreeBranch
{
    public int Order { get; init; }
    public string Path { get; init; } = "{0}";
    public List<DataTreeValue> Values { get; init; } = [];
}

public sealed record DataTreeValue
{
    public string Type { get; init; } = "";
    public int Order { get; init; }
    public string? Value { get; init; }
}

public sealed record DocumentGroup
{
    public string? Label { get; init; }
    public string Color { get; init; } = "#98e2c6";
    public GroupItems Items { get; init; } = new();
}

public sealed record GroupItems
{
    public List<string> Nodes { get; init; } = [];
}

public sealed record DocumentControls
{
    public Dictionary<string, DocumentControl> Input { get; init; } = [];
    public Dictionary<string, DocumentControl> Output { get; init; } = [];
}

public sealed record DocumentControl(int Order, PortReference Ref);

/// <summary>
/// Describes a kind of component. A document only holds each component's id, so the names and types
/// of its ports come from here.
/// </summary>
public sealed record NodeTemplate
{
    public string Guid { get; init; } = "";
    public string Name { get; init; } = "";
    public string NickName { get; init; } = "";
    public string Description { get; init; } = "";
    public List<string> Keywords { get; init; } = [];
    /// <summary>A PNG as base64, or a data URI.</summary>
    public string? Icon { get; init; }
    public string LibraryName { get; init; } = "";
    public string Category { get; init; } = "";
    public string Subcategory { get; init; } = "";
    public bool IsObsolete { get; init; }
    public bool IsHidden { get; init; }
    public List<PortTemplate> Inputs { get; init; } = [];
    public List<PortTemplate> Outputs { get; init; } = [];
    /// <summary>The component's own menu options, which the converter doesn't read from here.</summary>
    public List<JsonElement> Toggles { get; init; } = [];

    public static List<NodeTemplate> ParseList(string json) =>
        JsonSerializer.Deserialize<List<NodeTemplate>>(json, NodePenJson.Options) ?? [];

    public static string WriteList(IEnumerable<NodeTemplate> templates) =>
        JsonSerializer.Serialize(templates, NodePenJson.WriteOptions);
}

public sealed record PortTemplate
{
    [JsonPropertyName("__order")]
    public int Order { get; init; }
    /// <summary>"input" or "output".</summary>
    [JsonPropertyName("__direction")]
    public string Direction { get; init; } = "";
    public string Name { get; init; } = "";
    public string NickName { get; init; } = "";
    public string Description { get; init; } = "";
    public string TypeName { get; init; } = "";
    public List<string> Keywords { get; init; } = [];
    public bool IsOptional { get; init; }
    public string? Access { get; init; }
    public string? DefaultValue { get; init; }
}

internal static class NodePenJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Keeps characters such as ² readable.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
