using System.Diagnostics;
using System.Reflection;
using NodePen.Grasshopper;

namespace NodePen.TemplateExporter.Tests;

/// <summary>Runs the exporter on the sample plugin, the way a post-build step does.</summary>
public class TemplateExporterTests
{
    // Rhino 8 plugins and Rhino 7 plugins.
    public static TheoryData<string> Frameworks => ["net7.0-windows", "net48"];

    [Theory, MemberData(nameof(Frameworks))]
    public void Exports_only_the_marked_components(string framework)
    {
        var (templates, _, _) = Export(framework);

        Assert.Equal(["Beam", "Load"], templates.Select(template => template.Name));
    }

    [Theory, MemberData(nameof(Frameworks))]
    public void Reads_a_component(string framework)
    {
        var beam = Export(framework).Templates[0];

        Assert.Equal("5f6b8d0c-3a43-4f4a-9a51-0b8f6f3c1a02", beam.Guid);
        Assert.Equal(("Bm", "Makes a beam", "Sample Plugin"), (beam.NickName, beam.Description, beam.LibraryName));
        Assert.Equal(("Sample", "Structure", false), (beam.Category, beam.Subcategory, beam.IsHidden));
        Assert.Equal(["girder"], beam.Keywords);
        Assert.True(Export(framework).Templates[1].IsHidden);
    }

    [Theory, MemberData(nameof(Frameworks))]
    public void Reads_ports_and_their_defaults(string framework)
    {
        var beam = Export(framework).Templates[0];

        Assert.Equal(
            [
                ("Axis", "line", "item", false, null),
                ("Width", "number", "item", false, "0.25"),
                ("Count", "integer", "item", false, "3"),
                ("Cap", "boolean", "item", false, "true"),
                ("Grade", "text", "item", false, "S355"),
                ("Colour", "color", "item", false, "243,149,50"),
                ("Origin", "point", "item", false, "1,2.5,0"),
                ("Up", "vector", "item", false, "0,0,1"),
                ("Range", "domain", "item", false, "0,1"),
                ("Tags", "data", "list", true, null),
            ],
            beam.Inputs.Select(port => (port.Name, port.TypeName, port.Access, port.IsOptional, port.DefaultValue)));
        Assert.Equal([("Beam", "brep", "item"), ("Domain", "domain²", "tree")], beam.Outputs.Select(port => (port.Name, port.TypeName, port.Access)));
        Assert.Equal(Enumerable.Range(0, 10), beam.Inputs.Select(port => port.Order));
        Assert.All(beam.Inputs, port => Assert.Equal("input", port.Direction));
        Assert.All(beam.Outputs, port => Assert.Equal("output", port.Direction));
    }

    /// <summary>Beam's icon is an embedded file, and Load's is in a .resx file.</summary>
    [Theory, MemberData(nameof(Frameworks))]
    public void Reads_icons(string framework)
    {
        foreach (var template in Export(framework).Templates)
        {
            var file = Path.Combine(Repository, "NodePen.TemplateExporter.SamplePlugin", "Icons", template.Name + ".png");
            Assert.Equal(File.ReadAllBytes(file), Convert.FromBase64String(template.Icon!));
        }
    }

    [Theory, MemberData(nameof(Frameworks))]
    public void Fails_and_names_the_components_it_could_not_read(string framework)
    {
        var (_, log, exitCode) = Export(framework);

        Assert.Equal(1, exitCode);
        Assert.Contains("error NODEPEN: NodePen.TemplateExporter.SamplePlugin.GeometryComponent was left out. Creating it calls Rhino's own geometry code", log);
        Assert.Contains("error NODEPEN: NodePen.TemplateExporter.SamplePlugin.NotAComponent was left out.", log);
        Assert.Contains("the default of input 'Plane' isn't in the template", log);
    }

    private static readonly string Repository = GetMetadata("Repository");

    private static string GetMetadata(string key) => typeof(TemplateExporterTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == key).Value!;

    private static (List<NodeTemplate> Templates, string Log, int ExitCode) Export(string framework)
    {
        string Output(string project, string target, string file) =>
            Path.Combine(Repository, project, "bin", GetMetadata("Configuration"), target, file);

        var output = Path.GetTempFileName();

        try
        {
            using var process = Process.Start(new ProcessStartInfo("dotnet",
            [
                Output("NodePen.TemplateExporter", "net10.0", "NodePen.TemplateExporter.dll"),
                Output("NodePen.TemplateExporter.SamplePlugin", framework, "NodePen.TemplateExporter.SamplePlugin.gha"),
                output,
            ]) { RedirectStandardOutput = true })!;

            var log = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (NodeTemplate.ParseList(File.ReadAllText(output)), log, process.ExitCode);
        }
        finally
        {
            File.Delete(output);
        }
    }
}
