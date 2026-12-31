using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace NodePen.Grasshopper;

/// <summary>
/// A node of a Grasshopper archive: named, typed items, and child chunks. This is the whole format of
/// a `.ghx` file. A chunk or an item that can occur more than once also has an index.
/// </summary>
internal sealed class GhxChunk(string name, int? index = null)
{
    private readonly List<XElement> items = [];
    private readonly List<GhxChunk> chunks = [];

    public GhxChunk Add(string name, bool value, int? index = null) => AddItem(name, index, "gh_bool", 1, value ? "true" : "false");
    public GhxChunk Add(string name, int value, int? index = null) => AddItem(name, index, "gh_int32", 3, value.ToString(CultureInfo.InvariantCulture));
    public GhxChunk Add(string name, double value, int? index = null) => AddItem(name, index, "gh_double", 6, Text(value));
    public GhxChunk Add(string name, float value) => AddItem(name, null, "gh_single", 5, value.ToString("R", CultureInfo.InvariantCulture));
    public GhxChunk Add(string name, Guid value, int? index = null) => AddItem(name, index, "gh_guid", 9, value.ToString());
    public GhxChunk Add(string name, string value, int? index = null) => AddItem(name, index, "gh_string", 10, Clean(value));

    public GhxChunk Add(string name, DateTime value) => AddItem(name, null, "gh_date", 8, value.Ticks.ToString(CultureInfo.InvariantCulture));

    public GhxChunk AddVersion(string name, int major, int minor, int revision) =>
        AddItem(name, null, "gh_version", 80, Parts(("Major", major), ("Minor", minor), ("Revision", revision)));

    public GhxChunk AddPoint(string name, double x, double y) =>
        AddItem(name, null, "gh_drawing_pointf", 31, Parts(("X", x), ("Y", y)));

    /// <summary>A point in whole pixels.</summary>
    public GhxChunk AddPixel(string name, int x, int y) =>
        AddItem(name, null, "gh_drawing_point", 30, Parts(("X", x), ("Y", y)));

    public GhxChunk AddRectangle(string name, double x, double y, double width, double height) =>
        AddItem(name, null, "gh_drawing_rectanglef", 35, Parts(("X", x), ("Y", y), ("W", width), ("H", height)));

    public GhxChunk AddColor(string name, GhColor color, int? index = null) =>
        AddItem(name, index, "gh_drawing_color", 36, new XElement("ARGB", $"{color.A};{color.R};{color.G};{color.B}"));

    public GhxChunk AddPoint3d(string name, double x, double y, double z) =>
        AddItem(name, null, "gh_point3d", 51, Parts(("X", x), ("Y", y), ("Z", z)));

    public GhxChunk AddInterval(string name, double start, double end) =>
        AddItem(name, null, "gh_interval1d", 60, Parts(("A", start), ("B", end)));

    /// <summary>Adds a child chunk and returns the child.</summary>
    public GhxChunk AddChunk(string name, int? index = null)
    {
        var chunk = new GhxChunk(name, index);
        chunks.Add(chunk);
        return chunk;
    }

    /// <summary>Adds a chunk that was made before, and returns this chunk.</summary>
    public GhxChunk AddChunk(GhxChunk chunk)
    {
        chunks.Add(chunk);
        return this;
    }

    /// <summary>Writes this chunk as the root of an archive.</summary>
    public string ToXml()
    {
        var root = new XElement("Archive", new XAttribute("name", name), Content());

        // Line ends inside values must be written as entities, because reading XML changes \r\n to \n.
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            NewLineHandling = NewLineHandling.Entitize,
        };

        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
        {
            root.Save(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private IEnumerable<XElement> Content()
    {
        if (items.Count > 0)
        {
            yield return new XElement("items", new XAttribute("count", items.Count), items);
        }

        if (chunks.Count > 0)
        {
            yield return new XElement("chunks", new XAttribute("count", chunks.Count), chunks.Select(chunk => chunk.ToElement()));
        }
    }

    private XElement ToElement() => new("chunk", Key(name, index), Content());

    private GhxChunk AddItem(string name, int? index, string typeName, int typeCode, params object[] value)
    {
        items.Add(new XElement(
            "item",
            Key(name, index),
            new XAttribute("type_name", typeName),
            new XAttribute("type_code", typeCode),
            value));
        return this;
    }

    private static IEnumerable<XAttribute> Key(string name, int? index)
    {
        yield return new XAttribute("name", name);

        if (index is not null)
        {
            yield return new XAttribute("index", index);
        }
    }

    private static object[] Parts(params (string Name, double Value)[] parts) =>
        [.. parts.Select(part => new XElement(part.Name, Text(part.Value)))];

    private static string Text(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Drops the characters that XML can't hold, such as \0.</summary>
    private static string Clean(string value)
    {
        if (value.All(XmlConvert.IsXmlChar))
        {
            return value;
        }

        var text = new StringBuilder(value.Length);

        for (var i = 0; i < value.Length; i++)
        {
            if (XmlConvert.IsXmlChar(value[i]))
            {
                text.Append(value[i]);
            }
            else if (i + 1 < value.Length && XmlConvert.IsXmlSurrogatePair(value[i + 1], value[i]))
            {
                text.Append(value[i]).Append(value[++i]);
            }
        }

        return text.ToString();
    }
}

internal readonly record struct GhColor(int A, int R, int G, int B);
