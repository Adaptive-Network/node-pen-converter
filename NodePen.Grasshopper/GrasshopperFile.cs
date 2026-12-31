using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NodePen.Grasshopper;

/// <summary>A document as a Grasshopper file, with what you need to send it to Rhino.Compute.</summary>
public sealed record GrasshopperFile
{
    public required string Name { get; init; }

    /// <summary>The NodePen name of the document's units, such as "mm".</summary>
    public required string Units { get; init; }

    /// <summary>The contents of the `.ghx` file. Save it to open the document in Grasshopper.</summary>
    public required string Ghx { get; init; }

    /// <summary>The values that a request can set.</summary>
    public required IReadOnlyList<ComputeParameter> Inputs { get; init; }

    /// <summary>The results that Rhino.Compute returns, and the node and port that each one belongs to.</summary>
    public required IReadOnlyList<ComputeParameter> Outputs { get; init; }

    /// <summary>What could not be converted. Log these, because the script may give other results than the editor suggests.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>Creates the JSON body for a POST to Rhino.Compute's `/grasshopper` endpoint.</summary>
    /// <param name="values">
    /// New values for some of <see cref="Inputs"/>, by name. The others keep the value they have in the document.
    /// </param>
    /// <param name="absoluteTolerance">In the units of the document.</param>
    /// <param name="angleTolerance">In degrees.</param>
    public string ToComputeRequest(
        IReadOnlyDictionary<string, object>? values = null,
        double absoluteTolerance = 0.001,
        double angleTolerance = 1)
    {
        var trees = new JsonArray();

        foreach (var (name, value) in values ?? new Dictionary<string, object>())
        {
            var input = Inputs.FirstOrDefault(input => input.Name == name)
                ?? throw new ArgumentException($"The document has no input named \"{name}\".", nameof(values));

            trees.Add(new JsonObject
            {
                ["ParamName"] = name,
                ["InnerTree"] = new JsonObject
                {
                    ["{0}"] = new JsonArray(new JsonObject
                    {
                        ["type"] = value.GetType().FullName,
                        ["data"] = input.TakesPlainText && value is string text ? text : JsonSerializer.Serialize(value),
                    }),
                },
            });
        }

        return new JsonObject
        {
            ["algo"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(Ghx)),
            ["pointer"] = null,
            ["filename"] = Name,
            ["modelunits"] = GetRhinoUnits(Units),
            ["absolutetolerance"] = absoluteTolerance,
            ["angletolerance"] = angleTolerance,
            ["values"] = trees,
        }.ToJsonString();
    }

    private static string GetRhinoUnits(string units) => units switch
    {
        "angstrom" => "Angstroms",
        "nm" => "Nanometers",
        "um" => "Microns",
        "cm" => "Centimeters",
        "dm" => "Decimeters",
        "m" => "Meters",
        "dam" => "Dekameters",
        "hm" => "Hectometers",
        "km" => "Kilometers",
        "megameter" => "Megameters",
        "gigameter" => "Gigameters",
        "microinch" => "Microinches",
        "mil" => "Mils",
        "in" => "Inches",
        "ft" => "Feet",
        "yd" => "Yards",
        "mi" => "Miles",
        "pt" => "PrinterPoints",
        "pica" => "PrinterPicas",
        "nmi" => "NauticalMiles",
        "au" => "AstronomicalUnits",
        "ly" => "LightYears",
        "pc" => "Parsecs",
        _ => "Millimeters",
    };
}

/// <summary>An input or output of the file, and where it is in the NodePen document.</summary>
/// <param name="Name">The name to use with Rhino.Compute, such as "RH_OUT:Series".</param>
public sealed record ComputeParameter(string Name, string NodeInstanceId, string PortInstanceId)
{
    /// <summary>Rhino.Compute reads the values of text parameters as they are, and every other value as JSON.</summary>
    internal bool TakesPlainText { get; init; }
}
