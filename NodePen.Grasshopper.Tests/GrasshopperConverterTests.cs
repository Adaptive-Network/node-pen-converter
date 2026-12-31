using System.Text;
using System.Text.Json;
using GH_IO.Serialization;

namespace NodePen.Grasshopper.Tests;

/// <summary>
/// Converts a document that was made with the editor's own `createInstance`, and reads the file back with GH_IO,
/// the library that Grasshopper itself reads files with.
/// </summary>
public class GrasshopperConverterTests
{
    private static readonly NodePenDocument Sample = NodePenDocument.Parse(File.ReadAllText("Fixtures/sample.json"));
    private static readonly GrasshopperConverter Converter = new(NodeTemplate.ParseList(File.ReadAllText("Fixtures/templates.json")));

    [Fact]
    public void Writes_a_file_that_Grasshopper_can_read()
    {
        var archive = Read(Converter.Convert(Sample));

        Assert.Empty((archive.Messages ?? []).Where(message => message.Type != GH_Message_Type.info).Select(message => message.Message));
        var objects = archive.GetRootNode.FindChunk("Definition").FindChunk("DefinitionObjects");
        Assert.Equal(objects.GetInt32("ObjectCount"), objects.ChunkCount);
    }

    [Fact]
    public void Gives_the_same_file_for_the_same_document() =>
        Assert.Equal(Converter.Convert(Sample).Ghx, Converter.Convert(Sample).Ghx);

    [Fact]
    public void Connects_a_wire_from_a_slider_to_the_slider_itself()
    {
        var file = Converter.Convert(Sample);
        var slider = FindNode("57da07bd-ecab-415d-9d86-af36d7073abc");

        var series = FindContainer(file, FindNode("e64c5fb1-845c-4ab1-8911-5f338516ba67"));

        Assert.Equal(slider, series.FindChunk("param_input", 0).GetGuid("Source", 0));
        Assert.Equal(slider, series.FindChunk("ParameterData").FindChunk("InputParam", 0).GetGuid("Source", 0));
    }

    [Fact]
    public void Writes_values_defaults_and_flags()
    {
        var series = FindContainer(Converter.Convert(Sample), FindNode("e64c5fb1-845c-4ab1-8911-5f338516ba67"));

        var step = series.FindChunk("param_input", 1).FindChunk("PersistentData").FindChunk("Branch", 0).FindChunk("Item", 0);
        Assert.Equal(1, step.GetDouble("number"));
        Assert.Equal(2, series.FindChunk("param_output", 0).GetInt32("Mapping"));
    }

    [Fact]
    public void Keeps_line_ends_and_symbols_in_text()
    {
        var id = "6b2dbd4c-5bb6-44c6-a3c8-7b9c5a0f0e11";
        var text = "a\r\nb\tc <&> \"é\" 🦗\0";
        var panel = Sample.Nodes.Values.First(node => node.TemplateId == "59e0b89a-e487-49f8-bab8-b5bab16be14c") with
        {
            InstanceId = id,
            Sources = [],
            NodeConfiguration = JsonSerializer.SerializeToElement(new { textContent = text, multilineData = true }),
        };

        var container = FindContainer(Converter.Convert(Sample with { Nodes = new() { [id] = panel }, Controls = new() }), new Guid(id));

        Assert.Equal(text.TrimEnd('\0'), container.GetString("UserText"));
    }

    [Fact]
    public void Returns_only_the_pinned_outputs()
    {
        var file = Converter.Convert(Sample);

        Assert.Equal(["RH_OUT:Result", "RH_OUT:Colour Swatch", "RH_OUT:Number", "RH_OUT:Graph Mapper"], file.Outputs.Select(output => output.Name));
        Assert.Equal(["RH_IN:Number Slider", "RH_IN:Text", "RH_IN:Panel"], file.Inputs.Select(input => input.Name));
        Assert.Contains("Colour Swatch", Assert.Single(file.Warnings));
    }

    [Fact]
    public void Returns_every_output_on_request_or_when_none_are_pinned()
    {
        var count = Sample.Nodes.Values.Sum(node => node.Outputs.Count);

        Assert.Equal(count, Converter.Convert(Sample, OutputSelection.All).Outputs.DistinctBy(output => output.Name).Count());
        Assert.Equal(count, Converter.Convert(Sample with { Controls = new() }).Outputs.Count);
    }

    [Fact]
    public void Leaves_out_nodes_without_a_template_and_says_so()
    {
        var file = new GrasshopperConverter([]).Convert(Sample);

        Assert.Equal(Sample.Nodes.Count, file.Warnings.Count);
        Assert.Empty(file.Outputs);
    }

    [Fact]
    public void Refuses_Grasshopper_2_documents() =>
        Assert.Throws<NotSupportedException>(() => Converter.Convert(Sample with { Meta = new() { Language = "ghz" } }));

    [Fact]
    public void Builds_a_request_for_Rhino_Compute()
    {
        var file = Converter.Convert(Sample);

        using var request = JsonDocument.Parse(file.ToComputeRequest(new Dictionary<string, object>
        {
            ["RH_IN:Number Slider"] = 12.5,
            ["RH_IN:Text"] = "plain",
            ["RH_IN:Panel"] = "json",
        }));

        var root = request.RootElement;
        Assert.Equal(file.Ghx, Encoding.UTF8.GetString(root.GetProperty("algo").GetBytesFromBase64()));
        Assert.Equal("Millimeters", root.GetProperty("modelunits").GetString());
        Assert.Equal(["12.5", "plain", "\"json\""], root.GetProperty("values").EnumerateArray()
            .Select(value => value.GetProperty("InnerTree").GetProperty("{0}")[0].GetProperty("data").GetString()));

        Assert.Throws<ArgumentException>(() => file.ToComputeRequest(new Dictionary<string, object> { ["Nope"] = 1 }));
    }

    /// <summary>The editor gives a port that the user added a blank label and description, and moves the later ports up.</summary>
    [Fact]
    public void Matches_ports_to_the_template_when_one_was_added_before_them()
    {
        var inputs = GetInputs(
            Component([Template(0, "Pattern", "integer", "7"), Template(1, "Stream 0", "number"), Template(2, "Stream 1", "curve")], []),
            [Port("pattern"), Port("stream 0"), Added("new"), Port("stream 1")]);

        Assert.Equal(["Pattern", "Stream 0", "Stream 2", "Stream 1"], inputs.Select(input => input.GetString("Name")));
        Assert.Equal(["Pattern", "Stream 0", "Stream 2", "Stream 1"], inputs.Select(input => input.GetString("NickName")));
        Assert.Equal(7, inputs[0].FindChunk("PersistentData").FindChunk("Branch", 0).FindChunk("Item", 0).GetInt32("number"));
    }

    [Fact]
    public void Gives_an_added_first_port_no_default_from_the_template()
    {
        var inputs = GetInputs(Component([Template(0, "D1", "integer", "7")], []), [Added("new"), Port("d1")]);

        Assert.Equal(["D2", "D1"], inputs.Select(input => input.GetString("Name")));
        Assert.False(inputs[0].ChunkExists("PersistentData") && inputs[0].FindChunk("PersistentData").GetInt32("Count") > 0);
        Assert.Equal(7, inputs[1].FindChunk("PersistentData").FindChunk("Branch", 0).FindChunk("Item", 0).GetInt32("number"));
    }

    [Fact]
    public void Uses_what_the_app_filled_in_for_an_added_port()
    {
        var added = Port("new", new() { Label = "Rail", Description = "The rail", TypeName = "curve" });
        var file = Convert(Component([Template(0, "D1", "number")], []), [Port("d1"), added], []);
        var ports = FindContainer(file, NodeId).FindChunk("ParameterData");

        Assert.Equal("Rail", ports.FindChunk("InputParam", 1).GetString("NickName"));
        Assert.Equal("The rail", ports.FindChunk("InputParam", 1).GetString("Description"));
        Assert.Equal(new Guid("d5967b9f-e8ee-436b-a8ad-29fdcecf32d5"), ports.GetGuid("InputId", 1));
    }

    [Fact]
    public void Names_and_reads_results_by_their_own_port_when_an_output_was_added_before_them()
    {
        var template = Component([], [Template(0, "Count", "number"), Template(1, "Tint", "color")]);
        var file = Convert(template, [], [Port("count"), Added("new"), Port("tint")]);

        // The added port continues from the last one, which has no number.
        Assert.Equal(["RH_OUT:Count", "RH_OUT:Tint 2", "RH_OUT:Tint"], file.Outputs.Select(output => output.Name));
    }

    [Fact]
    public void Gives_an_added_script_input_a_variable_name_that_is_free()
    {
        var script = new NodeTemplate { Guid = "719467e6-7cf5-4848-99b0-c5dd57e5442c", Name = "Python 3 Script", Category = "Maths" };
        var x = Port("a", new() { Label = "x" });
        var z = Port("c", new() { Label = "z" });

        var inputs = GetInputs(script, [x, Added("b"), z, Added("d")]);

        Assert.Equal(["x", "y", "z", "u"], inputs.Select(input => input.GetString("NickName")));
    }

    [Fact]
    public void Keeps_later_ports_matched_when_one_was_removed_before_them()
    {
        var inputs = GetInputs(
            Component([Template(0, "Pattern", "integer", "7"), Template(1, "Curve", "curve"), Template(2, "Count", "integer", "9")], []),
            [Port("pattern", new() { TemplateIndex = 0 }), Port("count", new() { TemplateIndex = 2 })]);

        Assert.Equal(["Pattern", "Count"], inputs.Select(input => input.GetString("Name")));
        Assert.Equal(9, inputs[1].FindChunk("PersistentData").FindChunk("Branch", 0).FindChunk("Item", 0).GetInt32("number"));
    }

    /// <summary>The app may write a new configuration for an added port, with nothing that marks it as added.</summary>
    [Fact]
    public void Treats_a_port_without_an_index_as_added_when_others_have_one()
    {
        var inputs = GetInputs(
            Component([Template(0, "D1", "number"), Template(1, "D2", "number")], []),
            [Port("d1", new() { TemplateIndex = 0 }), Port("new"), Port("d2", new() { TemplateIndex = 1 })]);

        Assert.Equal(["D1", "D3", "D2"], inputs.Select(input => input.GetString("Name")));
    }

    [Fact]
    public void Reads_the_template_index_from_a_document()
    {
        var document = NodePenDocument.Parse(
            """{"nodes":{"n":{"portConfigurations":{"a":{"label":null,"flags":[],"templateIndex":2},"b":{"label":" ","flags":[],"templateIndex":null}}}}}""");

        Assert.Equal([2, null], document.Nodes["n"].PortConfigurations.Values.Select(port => port.TemplateIndex));
    }

    private static readonly Guid NodeId = new("0d3c2f4e-6a51-4d0c-8f0b-5b1f0a7c9e01");

    private static KeyValuePair<string, PortConfiguration> Port(string id, PortConfiguration? configuration = null) =>
        new(id, configuration ?? new());

    private static KeyValuePair<string, PortConfiguration> Added(string id) =>
        Port(id, new() { Label = " ", Description = " " });

    private static PortTemplate Template(int order, string name, string type, string? defaultValue = null) =>
        new() { Order = order, Name = name, NickName = name, TypeName = type, Access = "item", DefaultValue = defaultValue };

    private static NodeTemplate Component(List<PortTemplate> inputs, List<PortTemplate> outputs) =>
        new() { Guid = "0d3c2f4e-6a51-4d0c-8f0b-5b1f0a7c9e02", Name = "Test", Category = "Sets", Inputs = inputs, Outputs = outputs };

    private static GrasshopperFile Convert(
        NodeTemplate template, KeyValuePair<string, PortConfiguration>[] inputs, KeyValuePair<string, PortConfiguration>[] outputs)
    {
        var node = new DocumentNode
        {
            InstanceId = NodeId.ToString(),
            TemplateId = template.Guid,
            Inputs = inputs.Select((port, order) => (port.Key, order)).ToDictionary(),
            Outputs = outputs.Select((port, order) => (port.Key, order)).ToDictionary(),
            PortConfigurations = new([.. inputs, .. outputs]),
        };
        return new GrasshopperConverter([template]).Convert(new NodePenDocument { Nodes = new() { [node.InstanceId] = node } });
    }

    private static List<GH_IReader> GetInputs(NodeTemplate template, KeyValuePair<string, PortConfiguration>[] inputs)
    {
        var ports = FindContainer(Convert(template, inputs, []), NodeId).FindChunk("ParameterData");
        return [.. inputs.Select((_, i) => ports.FindChunk("InputParam", i))];
    }

    private static Guid FindNode(string template) => new(Sample.Nodes.First(node => node.Value.TemplateId == template).Key);

    private static GH_Archive Read(GrasshopperFile file)
    {
        var archive = new GH_Archive();
        Assert.True(archive.Deserialize_Xml(file.Ghx));
        return archive;
    }

    private static GH_IReader FindContainer(GrasshopperFile file, Guid id)
    {
        var objects = Read(file).GetRootNode.FindChunk("Definition").FindChunk("DefinitionObjects");
        return Enumerable.Range(0, objects.GetInt32("ObjectCount"))
            .Select(i => objects.FindChunk("Object", i).FindChunk("Container"))
            .Single(container => container.GetGuid("InstanceGuid") == id);
    }
}
