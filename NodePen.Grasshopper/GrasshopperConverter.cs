using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NodePen.Grasshopper;

/// <summary>Turns NodePen documents into Grasshopper 1 files. It needs neither Rhino nor Grasshopper.</summary>
/// <param name="templates">The templates that the editor uses. Every component in a document needs its template.</param>
public sealed partial class GrasshopperConverter(IEnumerable<NodeTemplate> templates)
{
    private readonly Dictionary<Guid, NodeTemplate> templates = templates
        .Where(template => Guid.TryParse(template.Guid, out _))
        .DistinctBy(template => Guid.Parse(template.Guid))
        .ToDictionary(template => Guid.Parse(template.Guid));

    /// <param name="document">The document to convert.</param>
    /// <param name="outputs">Which results Rhino.Compute should return.</param>
    /// <exception cref="NotSupportedException">The document is a Grasshopper 2 document.</exception>
    public GrasshopperFile Convert(NodePenDocument document, OutputSelection outputs = OutputSelection.Controls)
    {
        if (string.Equals(document.Meta.Language, "ghz", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("This is a Grasshopper 2 document. Rhino.Compute's /grasshopper endpoint runs Grasshopper 1 files.");
        }

        return new Conversion(document, templates, outputs).Run();
    }

    /// <summary>The state of one conversion.</summary>
    private sealed partial class Conversion(NodePenDocument document, Dictionary<Guid, NodeTemplate> templates, OutputSelection outputs)
    {
        private readonly List<string> warnings = [];
        private readonly List<Action<GhxChunk>> objects = [];
        private readonly Dictionary<string, (DocumentNode Node, NodeTemplate Template, NodeKind Kind)> nodes = [];

        public GrasshopperFile Run()
        {
            foreach (var (id, node) in document.Nodes)
            {
                if (node.Status.IsProvisional)
                {
                    continue;
                }

                if (node.TemplateId == "cluster")
                {
                    Warn(id, "is a cluster. Its contents are in another document, so it was left out.");
                }
                else if (!Guid.TryParse(node.TemplateId, out var guid) || !templates.TryGetValue(guid, out var template))
                {
                    Warn(id, $"has no template ({node.TemplateId}), so it was left out.");
                }
                else
                {
                    nodes[id] = (node with { InstanceId = id }, template, GetKind(guid, template));
                }
            }

            foreach (var (node, template, kind) in nodes.Values)
            {
                AddObject(new Guid(node.TemplateId), template.Name, container => WriteNode(container, node, template, kind));
            }

            foreach (var (id, group) in document.Groups)
            {
                var members = group.Items.Nodes.Where(nodes.ContainsKey).Select(ToGuid).ToList();
                AddGroup(id, group.Label ?? "", ParseHex(group.Color), members);
            }

            var inputs = AddInputs();
            var results = AddOutputs();

            return new GrasshopperFile
            {
                Name = document.Meta.Name,
                Units = document.Settings.Units,
                Ghx = WriteArchive(),
                Inputs = inputs,
                Outputs = results,
                Warnings = warnings,
            };
        }

        private string WriteArchive()
        {
            var root = new GhxChunk("Root").AddVersion("ArchiveVersion", 0, 2, 2);
            var definition = root.AddChunk("Definition").AddVersion("plugin_version", 1, 0, 8);

            definition.AddChunk("DocumentHeader")
                .Add("DocumentID", ToGuid(document.Id))
                .Add("Preview", "Shaded");

            // The date is fixed so that a document always gives the same file, because Rhino.Compute caches files by content.
            var properties = definition.AddChunk("DefinitionProperties")
                .Add("Date", DateTime.UnixEpoch)
                .Add("Description", document.Meta.Description ?? "")
                .Add("KeepOpen", false)
                .Add("Name", document.Meta.Name);
            properties.AddChunk("Revisions").Add("RevisionCount", 0);
            properties.AddChunk("Projection").AddPixel("Target", 0, 0).Add("Zoom", 1f);
            properties.AddChunk("Views").Add("ViewCount", 0);

            var list = definition.AddChunk("DefinitionObjects").Add("ObjectCount", objects.Count);

            for (var i = 0; i < objects.Count; i++)
            {
                objects[i](list.AddChunk("Object", i));
            }

            return root.ToXml();
        }

        private void AddObject(Guid type, string name, Action<GhxChunk> writeContainer) =>
            objects.Add(chunk => writeContainer(chunk.Add("GUID", type).Add("Name", name).AddChunk("Container")));

        private void WriteNode(GhxChunk container, DocumentNode node, NodeTemplate template, NodeKind kind)
        {
            container
                .Add("Description", template.Description)
                .Add("InstanceGuid", ToGuid(node.InstanceId))
                .Add("Name", template.Name)
                .Add("NickName", template.NickName);

            if (!node.Status.IsEnabled)
            {
                container.Add("Locked", true);
            }

            if (!node.Status.IsVisible)
            {
                container.Add("Hidden", true);
            }

            WriteBounds(container, node);

            if (kind == NodeKind.Component)
            {
                WriteComponentSettings(container, node, template);
                WritePorts(container, node, template);
            }
            else
            {
                // The node is itself a parameter, so its one input and output are the node.
                WriteParameter(container, node, ["input", "output"], isOptional: false, "input");
                WriteParameterSettings(container, node, kind);

                if (kind == NodeKind.Parameter)
                {
                    WriteValues(container, node, "input", new Guid(node.TemplateId), []);
                }
            }
        }

        private void WritePorts(GhxChunk container, DocumentNode node, NodeTemplate template)
        {
            // Grasshopper has two layouts for ports: one for components with fixed ports, and one for components
            // where the user can add ports. A component only looks for its own, and templates don't say which one
            // that is, so write both.
            var variable = container.AddChunk("ParameterData");

            foreach (var isInput in new[] { true, false })
            {
                var ports = (isInput ? node.Inputs : node.Outputs).OrderBy(port => port.Value).Select(port => port.Key).ToList();
                var templates = (isInput ? template.Inputs : template.Outputs).OrderBy(port => port.Order).ToList();
                var direction = isInput ? "Input" : "Output";

                variable.Add($"{direction}Count", ports.Count);

                for (var i = 0; i < ports.Count; i++)
                {
                    var port = GetPort(node, ports[i], i, templates, isInput);
                    variable.Add($"{direction}Id", port.Parameter, i);
                    WritePort(variable.AddChunk($"{direction}Param", i), node, port, isInput);

                    // Without a value here, Grasshopper drops the default value of the port. When the template doesn't
                    // have the default either, leave the port out: Grasshopper then keeps the one that it made itself.
                    if (isInput && !port.IsOptional && port.DefaultValues.Length == 0 && IsUnused(node, port.Id))
                    {
                        continue;
                    }

                    WritePort(container.AddChunk($"param_{direction.ToLowerInvariant()}", i), node, port, isInput);
                }
            }
        }

        private static bool IsUnused(DocumentNode node, string port) =>
            node.Sources.GetValueOrDefault(port, []).Count == 0
            && (node.Values.GetValueOrDefault(port)?.Branches ?? []).Sum(branch => branch.Values.Count) == 0
            && node.PortConfigurations.GetValueOrDefault(port) is null or { Label: null, Flags.Count: 0 };

        private void WritePort(GhxChunk chunk, DocumentNode node, Port port, bool isInput)
        {
            chunk
                .Add("Description", port.Description)
                .Add("InstanceGuid", ToGuid(port.Id))
                .Add("Name", port.Name)
                .Add("NickName", port.NickName);

            if (port.Access is "list" or "tree")
            {
                chunk.Add("Access", port.Access == "list" ? 1 : 2);
            }

            if (port.Parameter == GhData.ScriptVariable)
            {
                chunk
                    .Add("AllowTreeAccess", isInput)
                    .Add("ScriptParamAccess", port.Access switch { "list" => 1, "tree" => 2, _ => 0 })
                    .Add("ScriptParameterVersion", 2)
                    .Add("ShowTypeHints", true)
                    .Add("ToolTip", "")
                    .Add("TypeHintID", NoTypeHint);
                chunk.AddChunk("ConverterData")
                    .Add("AssemblyName", "System.Private.CoreLib")
                    .Add("TypeName", "System.Object");
            }

            WriteBounds(chunk, node);
            WriteParameter(chunk, node, [port.Id], port.IsOptional, isInput ? port.Id : null);

            if (isInput)
            {
                WriteValues(chunk, node, port.Id, port.Parameter, port.DefaultValues);
            }
        }

        /// <summary>Writes what every parameter has: its data flags and the wires that it receives.</summary>
        private void WriteParameter(GhxChunk chunk, DocumentNode node, string[] ports, bool isOptional, string? input)
        {
            var flags = ports.SelectMany(port => node.PortConfigurations.GetValueOrDefault(port)?.Flags ?? []).ToHashSet();
            var sources = input is null ? [] : GetSources(node, input);

            chunk.Add("Optional", isOptional).Add("SourceCount", sources.Count);

            for (var i = 0; i < sources.Count; i++)
            {
                chunk.Add("Source", sources[i], i);
            }

            if (flags.Contains("flatten") || flags.Contains("graft"))
            {
                chunk.Add("Mapping", flags.Contains("flatten") ? 1 : 2);
            }

            if (flags.Contains("simplify"))
            {
                chunk.Add("SimplifyData", true);
            }

            if (flags.Contains("reparameterize"))
            {
                chunk.Add("Reparameterize", true);
            }
        }

        private List<Guid> GetSources(DocumentNode node, string input) =>
            [.. node.Sources.GetValueOrDefault(input, []).Select(GetOutput).OfType<Guid>()];

        /// <summary>The id that a wire from this output has in Grasshopper, or null if there is no such output.</summary>
        private Guid? GetOutput(PortReference reference)
        {
            if (!nodes.TryGetValue(reference.NodeInstanceId, out var source))
            {
                return null;
            }

            if (source.Kind != NodeKind.Component)
            {
                return ToGuid(reference.NodeInstanceId);
            }

            return source.Node.Outputs.ContainsKey(reference.PortInstanceId) ? ToGuid(reference.PortInstanceId) : null;
        }

        private void WriteValues(GhxChunk chunk, DocumentNode node, string port, Guid parameter, string[] defaultValues)
        {
            var branches = node.Values.GetValueOrDefault(port)?.Branches ?? [];

            if (branches.Sum(branch => branch.Values.Count) == 0)
            {
                if (defaultValues.Length == 0)
                {
                    return;
                }

                branches = [new() { Values = [.. defaultValues.Select((value, i) => new DataTreeValue { Type = "string", Value = value, Order = i })] }];
            }

            var data = new GhxChunk("PersistentData");
            var written = 0;

            foreach (var branch in branches.OrderBy(branch => branch.Order))
            {
                var branchChunk = data.AddChunk("Branch", written++)
                    .Add("Count", branch.Values.Count)
                    .Add("Path", branch.Path);

                foreach (var (i, value) in branch.Values.OrderBy(value => value.Order).Index())
                {
                    if (!GhData.TryWrite(branchChunk.AddChunk("Item", i), parameter, value))
                    {
                        // One warning is enough, although both port layouts come through here.
                        var warning = $"has a {value.Type} value that can't be written to a Grasshopper file, so that input is empty.";
                        if (!warnings.Contains(Describe(node.InstanceId, warning)))
                        {
                            Warn(node.InstanceId, warning);
                        }

                        return;
                    }
                }
            }

            chunk.AddChunk(data.Add("Count", written));
        }

        private static Port GetPort(DocumentNode node, string id, int index, List<PortTemplate> templates, bool isInput)
        {
            var template = templates.ElementAtOrDefault(index);
            var configuration = node.PortConfigurations.GetValueOrDefault(id);
            var type = new Guid(node.TemplateId);

            // A port that the user added has no template, so it follows from the last one: "D2" gives "D3".
            var last = templates.LastOrDefault();
            var name = template?.Name ?? NextName(last?.Name, index - templates.Count + 1);
            var nickName = configuration?.Label ?? template?.NickName ?? NextName(last?.NickName, index - templates.Count + 1);

            Guid parameter;

            if (IsScript(type))
            {
                name = nickName;
                parameter = !isInput && index == 0 && HasStandardOutput(node) ? GhData.Text : GhData.ScriptVariable;
            }
            else if (type == Components.Expression && isInput)
            {
                name = $"Variable {nickName}";
                parameter = GhData.ExpressionVariable;
            }
            else
            {
                parameter = GhData.GetParameter(template?.TypeName ?? last?.TypeName);
            }

            return new Port(
                id,
                name,
                nickName,
                configuration?.Description ?? template?.Description ?? "",
                parameter,
                IsScript(type) || type == Components.Expression ? isInput : template?.IsOptional ?? isInput,
                configuration?.Access ?? template?.Access,
                template?.DefaultValue is { Length: > 0 } defaultValue ? [defaultValue] : isInput ? Components.GetDefaults(type, index) : []);
        }

        private static string NextName(string? name, int offset) => name is null
            ? $"{offset}"
            : TrailingNumber().Replace(name, match => $"{int.Parse(match.Value) + offset}");

        private static void WriteBounds(GhxChunk chunk, DocumentNode node)
        {
            var ((x, y), (width, height)) = (node.Position, node.Dimensions);
            chunk.AddChunk("Attributes")
                .AddRectangle("Bounds", x, y, width, height)
                .AddPoint("Pivot", x, y);
        }

        private List<ComputeParameter> AddInputs()
        {
            var inputs = new List<ComputeParameter>();

            foreach (var (_, reference) in document.Controls.Input.Values.OrderBy(control => control.Order))
            {
                if (!nodes.TryGetValue(reference.NodeInstanceId, out var target))
                {
                    continue;
                }

                var canSet = target.Kind is NodeKind.NumberSlider or NodeKind.Panel or NodeKind.BooleanToggle
                    || (target.Kind == NodeKind.Parameter && GhData.CanComputeSet(new Guid(target.Node.TemplateId)));

                if (!canSet)
                {
                    Warn(reference.NodeInstanceId, "is a script control, but Rhino.Compute can't set this kind of node. It keeps the value it has in the document.");
                    continue;
                }

                var name = GetUniqueName("RH_IN", target.Node, target.Template, reference.PortInstanceId, inputs);
                AddGroup(name, name, HiddenGroupColor, [ToGuid(reference.NodeInstanceId)]);
                inputs.Add(new ComputeParameter(name, reference.NodeInstanceId, reference.PortInstanceId)
                {
                    TakesPlainText = new Guid(target.Node.TemplateId) == GhData.Text,
                });
            }

            return inputs;
        }

        private List<ComputeParameter> AddOutputs()
        {
            var results = new List<ComputeParameter>();
            var references = document.Controls.Output.Values.OrderBy(control => control.Order).Select(control => control.Ref).ToList();

            // Rhino.Compute fails when a file has no outputs.
            if (outputs == OutputSelection.All || references.Count == 0)
            {
                references = [.. nodes.Values.SelectMany(node => node.Node.Outputs.Keys.Select(port => new PortReference(node.Node.InstanceId, port)))];
            }

            foreach (var reference in references)
            {
                if (GetOutput(reference) is not { } source)
                {
                    continue;
                }

                var (node, template, _) = nodes[reference.NodeInstanceId];
                var name = GetUniqueName("RH_OUT", node, template, reference.PortInstanceId, results);
                var id = ToGuid($"{name}/data");
                var type = ReturnsAsText(node, template, reference.PortInstanceId) ? GhData.Text : GhData.Generic;

                // Rhino.Compute returns every output of a component in an RH_OUT group. To return just one of them,
                // wire it to a parameter and put that in the group.
                AddObject(type, "Data", container =>
                {
                    container
                        .Add("Description", "")
                        .Add("InstanceGuid", id)
                        .Add("Name", "Data")
                        .Add("NickName", "Data")
                        .Add("Hidden", true)
                        .Add("Optional", true)
                        .Add("SourceCount", 1)
                        .Add("Source", source, 0);
                    WriteBounds(container, node with { Position = new(node.Position.X + node.Dimensions.Width + 40, node.Position.Y) });
                });
                AddGroup(name, name, HiddenGroupColor, [id]);
                results.Add(new ComputeParameter(name, reference.NodeInstanceId, reference.PortInstanceId));
            }

            return results;
        }

        /// <summary>Rhino.Compute drops these types without an error, unless they arrive as text.</summary>
        private static bool ReturnsAsText(DocumentNode node, NodeTemplate template, string port)
        {
            var typeName = template.Outputs.Count == 0
                ? template.Name.Replace(" Swatch", "")
                : template.Outputs.FirstOrDefault(output => output.Order == node.Outputs.GetValueOrDefault(port))?.TypeName;

            return typeName?.ToLowerInvariant() is "colour" or "color" or "domain" or "domain²" or "complex" or "time";
        }

        private static string GetUniqueName(string prefix, DocumentNode node, NodeTemplate template, string port, List<ComputeParameter> used)
        {
            var label = node.PortConfigurations.GetValueOrDefault(port)?.Label
                ?? template.Outputs.FirstOrDefault(output => output.Order == node.Outputs.GetValueOrDefault(port))?.Name
                ?? template.Name;
            var name = $"{prefix}:{label}";

            for (var i = 2; used.Any(other => other.Name == name); i++)
            {
                name = $"{prefix}:{label} {i}";
            }

            return name;
        }

        private void AddGroup(string id, string label, GhColor color, List<Guid> members) =>
            AddObject(Components.Group, "Group", container =>
            {
                container
                    .Add("Border", 1)
                    .AddColor("Colour", color)
                    .Add("Description", "")
                    .Add("InstanceGuid", ToGuid(id))
                    .Add("Name", "Group")
                    .Add("NickName", label)
                    .Add("ID_Count", members.Count);

                for (var i = 0; i < members.Count; i++)
                {
                    container.Add("ID", members[i], i);
                }

                container.AddChunk("Attributes");
            });

        private void Warn(string nodeId, string message) => warnings.Add(Describe(nodeId, message));

        private string Describe(string nodeId, string message)
        {
            var name = nodes.TryGetValue(nodeId, out var node) ? node.Template.Name : "Node";
            return $"{name} ({nodeId}) {message}";
        }

        [GeneratedRegex(@"\d+$")]
        private static partial Regex TrailingNumber();
    }

    /// <summary>NodePen ids are usually GUIDs. Any other id gives a GUID that is always the same for that id.</summary>
    private static Guid ToGuid(string id) =>
        Guid.TryParse(id, out var guid) ? guid : new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(id)).AsSpan(0, 16));

    private sealed record Port(
        string Id, string Name, string NickName, string Description, Guid Parameter, bool IsOptional, string? Access, string[] DefaultValues);
}

/// <summary>Which results Rhino.Compute returns.</summary>
public enum OutputSelection
{
    /// <summary>The outputs that are pinned as script controls, or all of them if none are.</summary>
    Controls,

    /// <summary>Every output of every node, which is what the editor needs to show results on the canvas.</summary>
    All,
}
