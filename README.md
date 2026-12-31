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
- **Added and removed ports.** The editor records which template port each port is, as `templateIndex`. An added port has
  none, so it follows on from the template's last port: `D2` gives `D3`. To choose its name and type yourself, set `label`,
  `description` and `typeName` on its configuration when the editor calls `onPortAdded`. In documents saved before the
  editor recorded `templateIndex`, ports after a removed one still go by their position.
- **Outputs.** Compute only returns what is in a group named `RH_OUT…`. The converter adds one for each output that is
  pinned in the script controls. `file.Outputs` says which node and port each result belongs to.
  `OutputSelection.All` returns every output of every node, for showing results on the canvas.
- **Inputs.** Pinned inputs get an `RH_IN…` group. The file already holds their current values. Pass others with
  `ToComputeRequest(new Dictionary<string, object> { ["RH_IN:Number Slider"] = 12.5 })`.

Log `file.Warnings`: they say what was left out.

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

`dotnet test` in `NodePen.Grasshopper.Tests` reads converted files back with GH_IO, McNeel's own file library.

Converted files were also loaded and solved with McNeel's Grasshopper 8.38 code, outside Rhino. Not tested yet: a real
Rhino or Compute server, script and Expression nodes, and the bezier graph mapper's values.
