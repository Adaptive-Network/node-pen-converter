using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NodePen.Grasshopper;

// How each special node keeps its settings.
public sealed partial class GrasshopperConverter
{
    private static readonly Guid NoTypeHint = new("6a184b65-baa3-42d1-a548-3915b401de53");
    private static readonly GhColor HiddenGroupColor = new(0, 0, 0, 0);

    private enum NodeKind
    {
        Component,
        Parameter,
        NumberSlider,
        Panel,
        BooleanToggle,
        ValueList,
        ColourSwatch,
        MDSlider,
        GraphMapper,
        Relay,
    }

    private static class Components
    {
        public static readonly Guid Group = new("c552a431-af5b-46a9-a8a4-0fcbc27ef596");
        public static readonly Guid Gradient = new("6da9f120-3ad0-4b6e-9fe0-f8cde3a649b7");
        public static readonly Guid Expression = new("9df5e896-552d-4c8c-b9ca-4fc147ffa022");
        public static readonly Guid CSharp = new("b6ba1144-02d6-4a2d-b53c-ec62e290eeb7");
        public static readonly Guid Python = new("719467e6-7cf5-4848-99b0-c5dd57e5442c");

        public static readonly Dictionary<Guid, NodeKind> Kinds = new()
        {
            [new("57da07bd-ecab-415d-9d86-af36d7073abc")] = NodeKind.NumberSlider,
            [new("59e0b89a-e487-49f8-bab8-b5bab16be14c")] = NodeKind.Panel,
            [new("2e78987b-9dfb-42a2-8b76-3923ac8bd91a")] = NodeKind.BooleanToggle,
            [new("00027467-0d24-4fa7-b178-8dc0ac5f42ec")] = NodeKind.ValueList,
            [new("9c53bac0-ba66-40bd-8154-ce9829b9db1a")] = NodeKind.ColourSwatch,
            [new("318dacd7-9073-4ede-b043-a0c132eb77e0")] = NodeKind.MDSlider,
            [new("bc984576-7aa6-491f-a91d-e444c33675a7")] = NodeKind.GraphMapper,
            [new("b6236720-8d88-4289-93c3-ac4c99f9b97b")] = NodeKind.Relay,
        };

        /// <summary>
        /// The defaults of components where the user can add ports, for templates that don't have them.
        /// Those components need every port in the file, so Grasshopper can't fill in the default itself.
        /// </summary>
        public static string[] GetDefaults(Guid type, int input) => (type.ToString(), input) switch
        {
            ("59daf374-bc21-4a5e-8282-5504fb7ae9ae", 1) => ["0"], // List Item: Index
            ("59daf374-bc21-4a5e-8282-5504fb7ae9ae", 2) => ["true"], // List Item: Wrap
            ("50faccbd-9c92-4175-a5fa-d65e36013db6", 0) => ["0", "1"], // Weave: Pattern
            ("eeafc956-268e-461d-8e73-ee05c6f72c01", 0) => ["0"], // Stream Filter: Gate
            _ => [],
        };
    }

    private static NodeKind GetKind(Guid type, NodeTemplate template)
    {
        if (Components.Kinds.TryGetValue(type, out var kind))
        {
            return kind;
        }

        var isParameter = template.Category.Equals("params", StringComparison.OrdinalIgnoreCase)
            && template.Inputs.Count == 0
            && template.Outputs.Count == 0;

        return isParameter ? NodeKind.Parameter : NodeKind.Component;
    }

    private static bool IsScript(Guid type) => type == Components.CSharp || type == Components.Python;

    private static bool HasStandardOutput(DocumentNode node) => GetSetting(node, "standardOutput") is { ValueKind: JsonValueKind.True };

    private static JsonElement? GetSetting(DocumentNode node, string name) =>
        node.NodeConfiguration is { ValueKind: JsonValueKind.Object } configuration
        && configuration.TryGetProperty(name, out var value)
        && value.ValueKind != JsonValueKind.Null
            ? value
            : null;

    private static string GetText(DocumentNode node, string name) => GetSetting(node, name)?.GetString() ?? "";

    private static double GetNumber(DocumentNode node, string name, double fallback) => GetSetting(node, name)?.GetDouble() ?? fallback;

    private static GhColor ParseHex(string hex) =>
        int.TryParse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? new GhColor(150, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255)
            : new GhColor(150, 170, 170, 170);

    private static GhColor ToColor(JsonElement color) =>
        new(255, color.GetProperty("r").GetInt32(), color.GetProperty("g").GetInt32(), color.GetProperty("b").GetInt32());

    private sealed partial class Conversion
    {
        private void WriteParameterSettings(GhxChunk container, DocumentNode node, NodeKind kind)
        {
            var value = node.Values.GetValueOrDefault("input")?.Branches.FirstOrDefault()?.Values.FirstOrDefault()?.Value;

            switch (kind)
            {
                case NodeKind.NumberSlider:
                    var digits = (int)GetNumber(node, "precision", 2);
                    container.AddChunk("Slider")
                        .Add("Digits", digits)
                        .Add("GripDisplay", 1)
                        .Add("Interval", digits == 0 ? 1 : 0) // whole numbers, or any number
                        .Add("Max", GetNumber(node, "max", 10))
                        .Add("Min", GetNumber(node, "min", 0))
                        .Add("SnapCount", 0)
                        .Add("Value", GhData.ParseNumbers(value) is [var number] ? number : 0);
                    break;

                case NodeKind.Panel:
                    container
                        .Add("ScrollRatio", 0d)
                        .Add("UserText", GetText(node, "textContent"));
                    container.AddChunk("PanelProperties")
                        .AddColor("Colour", new GhColor(255, 255, 250, 90))
                        .Add("DrawIndices", true)
                        .Add("DrawPaths", true)
                        .Add("Multiline", GetSetting(node, "multilineData") is { ValueKind: JsonValueKind.True })
                        .Add("SpecialCodes", false)
                        .Add("Stream", false)
                        .Add("Wrap", true);
                    break;

                case NodeKind.BooleanToggle:
                    container.Add("ToggleValue", GetSetting(node, "value") is { ValueKind: JsonValueKind.True });
                    break;

                case NodeKind.ColourSwatch:
                    container.AddColor("SwatchColor", node.NodeConfiguration is { ValueKind: JsonValueKind.Object } color
                        ? ToColor(color)
                        : new GhColor(255, 255, 255, 255));
                    break;

                case NodeKind.ValueList:
                    var items = GetSetting(node, "items") is { } list ? list.EnumerateArray().ToList() : [];
                    container
                        .Add("ListMode", GetText(node, "listMode") == "checklist" ? 0 : 1)
                        .Add("ListCount", items.Count);

                    foreach (var (i, item) in items.Index())
                    {
                        container.AddChunk("ListItem", i)
                            .Add("Name", item.GetProperty("name").GetString() ?? "")
                            .Add("Expression", item.GetProperty("expression").GetString() ?? "")
                            .Add("Selected", item.GetProperty("isSelected").GetBoolean());
                    }

                    break;

                case NodeKind.MDSlider:
                    WriteMDSlider(container, node, GhData.ParseNumbers(value) ?? []);
                    break;

                case NodeKind.GraphMapper:
                    WriteGraph(container, node);
                    break;
            }
        }

        private static void WriteMDSlider(GhxChunk container, DocumentNode node, double[] value)
        {
            var position = new double[3];

            foreach (var (i, axis) in new[] { "x", "y", "z" }.Index())
            {
                var (min, max) = GetDomain(GetSetting(node, axis));
                container.AddInterval($"{axis}_domain", min, max);

                // Grasshopper keeps where the handle is, from 0 to 1. NodePen keeps the result.
                position[i] = max == min ? 0 : (value.ElementAtOrDefault(i) - min) / (max - min);
            }

            container
                .Add("SliderMode", GetText(node, "mode") == "3D" ? 1 : 0)
                .AddPoint3d("slider_value", position[0], position[1], position[2]);
        }

        private void WriteGraph(GhxChunk container, DocumentNode node)
        {
            var graphType = GetText(node, "graphType");
            var grips = GetSetting(node, "grips") is { } list
                ? list.EnumerateArray().Select(grip => (X: grip.GetProperty("x").GetDouble(), Y: grip.GetProperty("y").GetDouble())).ToList()
                : [];

            var local = container.AddChunk("LocalGraph").Add("LockGrips", false);
            var domain = GetSetting(node, "domain");
            var (x0, x1) = GetDomain(domain?.GetProperty("source"));
            var (y0, y1) = GetDomain(domain?.GetProperty("target"));
            local.AddChunk("Domain").Add("x0", x0).Add("x1", x1).Add("y0", y0).Add("y1", y1);

            switch (graphType, grips)
            {
                case ("linear", [var start, var end]):
                    var slope = end.X == start.X ? 0 : (end.Y - start.Y) / (end.X - start.X);
                    local.AddChunk("Graph")
                        .Add("container_id", new Guid("71629651-0343-46d7-ac9e-d6041f9fe66b"))
                        .Add("container_name", "Linear")
                        .Add("A", slope)
                        .Add("B", start.Y - slope * start.X)
                        .Add("x0", start.X).Add("y0", start.Y)
                        .Add("x1", end.X).Add("y1", end.Y);
                    break;

                case ("bezier", { Count: 4 }):
                    var graph = local.AddChunk("Graph")
                        .Add("container_id", new Guid("7026a6d2-9b94-4314-b6d3-6850eff942fe"))
                        .Add("container_name", "Bezier");

                    foreach (var (i, grip) in grips.Index())
                    {
                        graph.Add("cpx", grip.X, i).Add("cpy", grip.Y, i);
                    }

                    break;

                // The editor doesn't offer the other graphs yet, so there is no telling what their grips mean.
                case not ("", _):
                    Warn(node.InstanceId, $"has a {graphType} graph, which isn't converted. It has no graph in the file.");
                    break;
            }
        }

        private void WriteComponentSettings(GhxChunk container, DocumentNode node, NodeTemplate template)
        {
            var type = new Guid(node.TemplateId);

            if (type == Components.Expression)
            {
                container.Add("Expression", GetText(node, "expression"));
            }
            else if (type == Components.Gradient)
            {
                WriteGradient(container, node);
            }
            else if (IsScript(type))
            {
                WriteScript(container, node, template, type);
            }
            else if (GetSetting(node, "toggles") is { ValueKind: JsonValueKind.Object } toggles && !ToggleDefaults.Match(type, toggles))
            {
                Warn(node.InstanceId, "has menu options that aren't converted. It runs with Grasshopper's own defaults.");
            }
        }

        private static void WriteScript(GhxChunk container, DocumentNode node, NodeTemplate template, Guid type)
        {
            var isPython = type == Components.Python;
            var isMarshalled = new Func<string, bool>(name => GetSetting(node, name) is not { ValueKind: JsonValueKind.False });

            container
                .Add("GraftStandardOutputLines", true)
                .Add("MarshGuids", isMarshalled("marshGuids"))
                .Add("MarshInputs", isMarshalled("marshInputs"))
                .Add("MarshOutputs", isMarshalled("marshOutputs"))
                .Add("ScriptComponentVersion", 3)
                .Add("Tooltip", "")
                .Add("UsingLibraryInputParam", false)
                .Add("UsingScriptInputParam", false)
                .Add("UsingScriptOutputParam", false)
                .Add("UsingStandardOutputParam", HasStandardOutput(node));

            var script = container.AddChunk("Script")
                .Add("Text", System.Convert.ToBase64String(Encoding.UTF8.GetBytes(GetText(node, "source"))))
                .Add("Title", template.NickName);
            script.AddChunk("LanguageSpec")
                .Add("Taxon", isPython ? "*.*.python" : "*.*.csharp")
                .Add("Version", isPython ? "3.*" : "9.*");
        }

        private static void WriteGradient(GhxChunk container, DocumentNode node)
        {
            var grips = GetSetting(node, "grips") is { } list ? list.EnumerateArray().ToList() : [];
            var gradient = container.AddChunk("Gradient")
                .Add("GripCount", grips.Count)
                .Add("Linear", GetSetting(node, "linear") is { ValueKind: JsonValueKind.True })
                .Add("Locked", GetSetting(node, "locked") is { ValueKind: JsonValueKind.True });

            foreach (var (i, grip) in grips.Index())
            {
                gradient.AddChunk("Grip", i)
                    .AddColor("Colour", ToColor(grip.GetProperty("colorLeft")), 0)
                    .AddColor("Colour", ToColor(grip.GetProperty("colorRight")), 1)
                    .Add("Factor", grip.GetProperty("position").GetDouble())
                    .Add("Id", ToGuid($"{node.InstanceId}/grip/{i}"));
            }
        }

        private static (double Min, double Max) GetDomain(JsonElement? domain) => domain is { ValueKind: JsonValueKind.Object } value
            ? (value.GetProperty("min").GetDouble(), value.GetProperty("max").GetDouble())
            : (0, 1);
    }
}
