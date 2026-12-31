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
