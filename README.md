# NodePen to Grasshopper

`NodePen.Grasshopper` turns a NodePen document into a Grasshopper 1 file (`.ghx`), and into a request for the
`/grasshopper` endpoint of Rhino.Compute. It needs neither Rhino nor any package, so it runs in any .NET 10 API.

```csharp
using System.Net.Mime;
using System.Text;
using NodePen.Grasshopper;

// The same templates that the editor gets.
var converter = new GrasshopperConverter(NodeTemplate.ParseList(File.ReadAllText("templates.json")));

builder.Services.AddSingleton(converter);
builder.Services.AddHttpClient("compute", client => client.BaseAddress = new Uri("http://localhost:6500"));

app.MapPost("/solve", async (HttpRequest request, GrasshopperConverter converter, IHttpClientFactory clients) =>
{
    var json = await new StreamReader(request.Body).ReadToEndAsync();
    var file = converter.Convert(NodePenDocument.Parse(json));

    using var body = new StringContent(file.ToComputeRequest(), Encoding.UTF8, MediaTypeNames.Application.Json);
    using var response = await clients.CreateClient("compute").PostAsync("/grasshopper", body);

    return Results.Text(await response.Content.ReadAsStringAsync(), "application/json", statusCode: (int)response.StatusCode);
});
```

A hosted Compute server also needs its key, in a `RhinoComputeKey` header.

## How it works

- **Nodes** become objects. `templateId` is already the Grasshopper component id. Names and port types come from the
  templates, because the document doesn't hold them.
- **Wires** need no conversion: in both formats, an input lists the ids of its sources. A slider, a panel or a parameter
  is its own output in Grasshopper, so a wire from one uses the id of the node.
- **Outputs.** Compute only returns what is in a group named `RH_OUT…`. The converter adds one for each output that is
  pinned in the script controls. `file.Outputs` says which node and port each result belongs to.
  `OutputSelection.All` returns every output of every node, for showing results on the canvas.
- **Inputs.** Pinned inputs get an `RH_IN…` group. The file already holds their current values. Pass others with
  `ToComputeRequest(new Dictionary<string, object> { ["RH_IN:Number Slider"] = 12.5 })`.

Log `file.Warnings`: they say what was left out.

## Templates for your own plugin

The editor and the converter both need a template for each component. `NodePen.TemplateExporter` writes them from a built
Grasshopper plugin. It doesn't need Rhino, and isn't tied to Windows.

Mark the components that you want to support. The exporter only looks at the attribute's name, so declare it in the
plugin itself:

```csharp
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class NodePenComponentAttribute : Attribute;

[NodePenComponent]
public class BeamComponent : GH_Component { … }
```

Then run the exporter after each build, by adding this to the plugin's `.csproj`. It needs the .NET 10 SDK, and here
this repository is cloned next to the plugin's folder:

```xml
<Target Name="ExportNodePenTemplates" AfterTargets="Build" Condition="'$(TargetFramework)' == 'net7.0-windows'">
  <Exec Command="dotnet run --project &quot;$(MSBuildThisFileDirectory)../node-pen-converter/NodePen.TemplateExporter&quot; -- &quot;$(TargetPath)&quot; &quot;$(TargetDir)templates.json&quot;" />
</Target>
```

Set the condition to one of the plugin's own target frameworks, so that the exporter runs once per build.

The exporter creates each marked component, which registers its ports, and reads them from there. It uses McNeel's
Grasshopper library, with empty stand-ins for Windows Forms and System.Drawing.

- **A component that makes geometry too early fails.** Rhino's geometry code only runs inside Rhino, so a component can't
  make a Brep, for example, in its constructor or while it registers its ports. In `SolveInstance` it's fine. The build
  fails and names the component, and the other templates are still written.
- **Defaults** can be one number, text, boolean, colour, point, vector or domain. The build output lists any others.
- **Icons** are read from embedded image files and `.resx` files. An icon that is drawn by code is left out.
- **Menu options** (`toggles`) are always empty, because Grasshopper has no list of them.
- **Grasshopper's own components** aren't in the file, so add these templates to the ones that you already use.

## Limits

- Grasshopper 2 documents and clusters aren't converted.
- Typed values can be numbers, text, booleans, colours, points, vectors and domains. Curves, meshes, other geometry,
  and objects from attached Rhino files aren't written, because that takes Rhino.
- Menu options that differ from a component's defaults, and script type hints, aren't converted.
- Compute drops colours, domains and times, so those outputs come back as text. Transform and matrix outputs
  come back empty.
- Templates should have a `defaultValue` for each input that has a default. Without it, Grasshopper mostly fills it in
  itself, but shows a "chunk is missing" message when you open the file by hand.

## Tests

`dotnet test` in `NodePen.Grasshopper.Tests` reads converted files back with GH_IO, McNeel's own file library. In
`NodePen.TemplateExporter.Tests` it runs the exporter on a sample plugin, built for Rhino 7 (`net48`) and Rhino 8.

Converted files were also loaded and solved with McNeel's Grasshopper 8.38 code, outside Rhino. Not tested yet: a real
Rhino or Compute server, script and Expression nodes, and the bezier graph mapper's values.
