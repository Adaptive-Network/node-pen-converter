using System.Globalization;

namespace NodePen.Grasshopper;

/// <summary>How Grasshopper stores the values that are typed into a parameter.</summary>
internal static class GhData
{
    public static readonly Guid Generic = new("8ec86459-bf01-4409-baee-174d0d2b13d0");
    public static readonly Guid Text = new("3ede854e-c753-40eb-84cb-b48008f14fd4");
    public static readonly Guid ScriptVariable = new("08908df5-fa14-4982-9ab2-1aa0927566aa");
    public static readonly Guid ExpressionVariable = new("ba80fd98-91a1-4958-b6a7-a94e40e52bdb");

    private static readonly Guid Number = new("3e8ca6be-fda8-4aaf-b5c0-3c54c8bb7312");
    private static readonly Guid Integer = new("2e3ab970-8545-46bb-836c-1c11e5610bce");
    private static readonly Guid Boolean = new("cb95db89-6165-43b6-9c41-5702bc5bf137");
    private static readonly Guid FilePath = new("06953bda-1d37-4d58-9b38-4b3c74e54c8f");
    private static readonly Guid Colour = new("203a91c3-287a-43b6-a9c5-ebb96240a650");
    private static readonly Guid Point = new("fbac3e32-f100-4292-8692-77240a42fd1a");
    private static readonly Guid Vector = new("16ef3e75-e315-4899-b531-d3166b42dac9");
    private static readonly Guid Domain = new("15b7afe5-d0d0-43e1-b894-34fcfe3be384");

    /// <summary>The parameter that holds each type of data, by the type name that templates use.</summary>
    private static readonly Dictionary<string, Guid> ParameterByTypeName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["number"] = Number,
        ["integer"] = Integer,
        ["boolean"] = Boolean,
        ["text"] = Text,
        ["string"] = Text,
        ["file path"] = FilePath,
        ["color"] = Colour,
        ["colour"] = Colour,
        ["point"] = Point,
        ["vector"] = Vector,
        ["domain"] = Domain,
        ["domain²"] = new("90744326-eb53-4a0e-b7ef-4b45f5473d6e"),
        ["plane"] = new("4f8984c4-7c7a-4d69-b0a2-183cbb330d20"),
        ["line"] = new("8529dbdf-9b6f-42e9-8e1f-c7a2bde56a70"),
        ["circle"] = new("d1028c72-ff86-4057-9eb0-36c687a4d98c"),
        ["arc"] = new("04d3eace-deaa-475e-9e69-8f804d687998"),
        ["curve"] = new("d5967b9f-e8ee-436b-a8ad-29fdcecf32d5"),
        ["rectangle"] = new("abf9c670-5462-4cd8-acb3-f1ab0256dbf3"),
        ["box"] = new("c9482db6-bea9-448d-98ff-fed6d69a8efc"),
        ["twisted box"] = new("6db039c4-cad1-4549-bd45-e31cb0f71692"),
        ["surface"] = new("deaf8653-5528-4286-807c-3de8b8dad781"),
        ["brep"] = new("919e146f-30ae-4aae-be34-4d72f555e7da"),
        ["extrusion"] = new("f638f034-5ce2-4536-8fa5-2c6ab8e9456c"),
        ["mesh"] = new("1e936df3-0eea-4246-8549-514cb8862b7a"),
        ["mesh face"] = new("e02b3da5-543a-46ac-a867-0ba6b0a524de"),
        ["subd"] = new("89cd1a12-0007-4581-99ba-66578665e610"),
        ["geometry"] = new("ac2bc2cb-70fb-4dd5-9c78-7e1ea97fe278"),
        ["field"] = new("3175e3eb-1ae0-4d0b-9395-53fd3e8f8a28"),
        ["matrix"] = new("bd4a8a18-a3cc-40ba-965b-3be91fee563b"),
        ["transform"] = new("28f40e48-e739-4211-91bd-f4aefa5965f8"),
        ["complex"] = new("476c0cf8-bc3c-4f1c-a61a-6e91e1f8b91e"),
        ["culture"] = new("7fa15783-70da-485c-98c0-a099e6988c3e"),
        ["time"] = new("81dfff08-0c83-4f1b-a358-14791d642d9e"),
    };

    /// <summary>Anything can go into a generic parameter, so that is the answer for an unknown type.</summary>
    public static Guid GetParameter(string? typeName) =>
        ParameterByTypeName.GetValueOrDefault(typeName?.Trim() ?? "", Generic);

    /// <summary>
    /// Whether Rhino.Compute can set a parameter of this type. Setting any other type removes its value.
    /// This is the list in `GrasshopperDefinition.SetValues` in Rhino.Compute's source.
    /// </summary>
    public static bool CanComputeSet(Guid parameter) => SettableParameters.Contains(parameter);

    private static readonly HashSet<Guid> SettableParameters =
    [
        .. new[]
        {
            "point", "vector", "integer", "number", "text", "line", "curve", "circle", "plane", "rectangle", "box",
            "surface", "brep", "mesh", "boolean",
        }.Select(GetParameter),
    ];

    /// <summary>
    /// Writes a value into <paramref name="item"/>, in the shape that <paramref name="parameter"/> reads.
    /// Returns false, and writes nothing, for a value that can't be written.
    /// </summary>
    public static bool TryWrite(GhxChunk item, Guid parameter, DataTreeValue value)
    {
        if (value.Value is not { } text)
        {
            return false;
        }

        // These hold any type of data, so each item also says which type it is.
        if (parameter == Generic || parameter == ScriptVariable || parameter == ExpressionVariable)
        {
            var (type, typeName) = value.Type.ToLowerInvariant() switch
            {
                "number" => (Number, "GH_Number"),
                "integer" => (Integer, "GH_Integer"),
                "boolean" => (Boolean, "GH_Boolean"),
                "string" or "text" or "data" => (Text, "GH_String"),
                "color" or "colour" => (Colour, "GH_Colour"),
                "point" => (Point, "GH_Point"),
                "vector" => (Vector, "GH_Vector"),
                "domain" => (Domain, "GH_Interval"),
                _ => (Guid.Empty, ""),
            };

            if (!TryWrite(item, type, value))
            {
                return false;
            }

            item.Add("TypeName", "Grasshopper.Kernel.Types." + typeName);
            return true;
        }

        if (parameter == Text || parameter == FilePath)
        {
            item.Add("null_string", false).Add("string", text);
            return true;
        }

        if (parameter == Boolean && bool.TryParse(text, out var boolean))
        {
            item.Add("boolean", boolean);
            return true;
        }

        var numbers = ParseNumbers(text);

        switch (numbers)
        {
            case [var number] when parameter == Number:
                item.Add("number", number);
                return true;
            case [var number] when parameter == Integer && Math.Abs(number) <= int.MaxValue:
                item.Add("number", (int)Math.Round(number));
                return true;
            case [var r, var g, var b] when parameter == Colour:
                item.AddColor("color", new GhColor(255, (int)r, (int)g, (int)b));
                return true;
            case [var x, var y, var z] when parameter == Point:
                item.AddPoint3d("Coordinate", x, y, z);
                return true;
            case [var x, var y, var z] when parameter == Vector:
                item.AddPoint3d("vector", x, y, z);
                return true;
            case [var start, var end] when parameter == Domain:
                item.AddInterval("Interval", start, end);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Reads "1.5", "1,2,3", "{1, 2, 3}" or "0 to 1". Returns null if any part isn't a number.</summary>
    public static double[]? ParseNumbers(string? text)
    {
        var parts = (text ?? "").Trim('{', '}', ' ').Replace(" to ", ",", StringComparison.OrdinalIgnoreCase).Split(',');
        var numbers = new double[parts.Length];

        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) || !double.IsFinite(numbers[i]))
            {
                return null;
            }
        }

        return numbers;
    }
}
