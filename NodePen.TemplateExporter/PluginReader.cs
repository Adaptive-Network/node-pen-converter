using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Mono.Cecil;
using NodePen.Grasshopper;
using Rhino.Geometry;

namespace NodePen.TemplateExporter;

internal sealed record PluginTemplates(List<NodeTemplate> Templates, List<string> Notes, List<string> Warnings, List<string> Errors);

/// <summary>Makes a template for each component in a plugin that has a [NodePenComponent] attribute.</summary>
internal static class PluginReader
{
    private const string Marker = "NodePenComponentAttribute";

    public static PluginTemplates Read(string path)
    {
        var templates = new List<NodeTemplate>();
        var notes = new List<string>();
        var warnings = new List<string>();
        var errors = new List<string>();

        var marked = FindMarkedTypes(path);
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        var libraryName = GetLibraryName(assembly);

        if (marked.Count == 0)
        {
            warnings.Add($"No component in {Path.GetFileName(path)} has a [NodePenComponent] attribute, so there is nothing to export.");
        }

        foreach (var typeName in marked)
        {
            try
            {
                var template = ReadComponent(assembly.GetType(typeName, throwOnError: true)!, libraryName, notes, warnings);

                if (templates.Find(other => other.Guid == template.Guid) is { } duplicate)
                {
                    errors.Add($"{typeName} has the same ComponentGuid as {duplicate.Name}.");
                    continue;
                }

                templates.Add(template);
            }
            catch (Exception exception)
            {
                errors.Add($"{typeName} was left out. {Explain(exception)}");
            }
        }

        // A fixed order, so that the file only changes when a component does.
        templates.Sort((a, b) => string.CompareOrdinal(a.Name + a.Guid, b.Name + b.Guid));

        return new(templates, notes, warnings, errors);
    }

    /// <summary>
    /// Reads the attributes without loading the types, so that a type that can't load is still found and reported.
    /// The attribute is matched by its name, so a plugin can declare its own and needs no reference to NodePen.
    /// </summary>
    private static List<string> FindMarkedTypes(string path)
    {
        using var module = ModuleDefinition.ReadModule(path);

        return [.. module.GetTypes()
            .Where(type => type.CustomAttributes.Any(attribute => attribute.AttributeType.Name == Marker))
            .Select(type => type.FullName.Replace('/', '+'))];
    }

    private static string GetLibraryName(Assembly assembly)
    {
        var name = assembly.GetName().Name ?? "";

        try
        {
            var info = assembly.GetTypes().FirstOrDefault(type => type.IsSubclassOf(typeof(GH_AssemblyInfo)) && !type.IsAbstract);
            return info is not null && Activator.CreateInstance(info) is GH_AssemblyInfo { Name.Length: > 0 } library ? library.Name : name;
        }
        catch (Exception)
        {
            return name;
        }
    }

    private static NodeTemplate ReadComponent(Type type, string libraryName, List<string> notes, List<string> warnings)
    {
        if (!typeof(IGH_Component).IsAssignableFrom(type))
        {
            throw new NotSupportedException("It isn't a component. NodePen only has templates for components.");
        }

        if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null)
        {
            throw new NotSupportedException("It needs a public constructor without parameters, and can't be abstract.");
        }

        var component = (IGH_Component)Activator.CreateInstance(type)!;

        return new NodeTemplate
        {
            Guid = component.ComponentGuid.ToString(),
            Name = component.Name,
            NickName = component.NickName,
            Description = component.Description,
            Keywords = [.. component.Keywords ?? []],
            Icon = ReadIcon(component, warnings),
            LibraryName = libraryName,
            Category = component.Category ?? "",
            Subcategory = component.SubCategory ?? "",
            IsObsolete = component.Obsolete,
            IsHidden = component.Exposure == GH_Exposure.hidden,
            Inputs = ReadPorts(component, component.Params.Input, "input", notes),
            Outputs = ReadPorts(component, component.Params.Output, "output", notes),
        };
    }

    private static List<PortTemplate> ReadPorts(IGH_Component component, List<IGH_Param> ports, string direction, List<string> notes) =>
        [.. ports.Select((port, order) => new PortTemplate
        {
            Order = order,
            Direction = direction,
            Name = port.Name,
            NickName = port.NickName,
            Description = port.Description,
            TypeName = GetTypeName(port.TypeName),
            Keywords = [.. port.Keywords ?? []],
            IsOptional = port.Optional,
            Access = port.Access.ToString(),
            DefaultValue = direction == "input" ? ReadDefault(component, port, notes) : null,
        })];

    /// <summary>The names in NodePen's `DataTreeValueType`. Grasshopper's own differ in two cases.</summary>
    private static string GetTypeName(string typeName) => typeName.ToLowerInvariant() switch
    {
        "colour" => "color",
        "generic data" => "data",
        var name => name,
    };

    private static string? ReadDefault(IGH_Component component, IGH_Param port, List<string> notes)
    {
        // GH_PersistentParam<T> has no common type for every T.
        if (port.GetType().GetProperty("PersistentData")?.GetValue(port) is not IGH_Structure { DataCount: > 0 } data)
        {
            return null;
        }

        var values = data.AllData(skipNulls: true).ToList();

        if (values is [var value] && Format(value.ScriptVariable()) is { } text)
        {
            return text;
        }

        notes.Add(
            $"{component.Name}: the default of input '{port.Name}' isn't in the template, because "
            + (values.Count > 1 ? "a template can only hold one value." : $"a template can't hold a {port.TypeName}.")
            + " Grasshopper still uses it.");
        return null;
    }

    /// <summary>Writes a value the way that the converter reads it.</summary>
    private static string? Format(object? value) => value switch
    {
        string text => text,
        bool boolean => boolean ? "true" : "false",
        int number => number.ToString(CultureInfo.InvariantCulture),
        double number => Join(number),
        Color color => Join(color.R, color.G, color.B),
        Point3d point => Join(point.X, point.Y, point.Z),
        Vector3d vector => Join(vector.X, vector.Y, vector.Z),
        Interval domain => Join(domain.T0, domain.T1),
        _ => null,
    };

    private static string Join(params double[] numbers) =>
        string.Join(',', numbers.Select(number => number.ToString(CultureInfo.InvariantCulture)));

    private static string? ReadIcon(IGH_Component component, List<string> warnings)
    {
        string problem;

        try
        {
            // `Icon_24x24` would draw the icon at another size, and nothing can be drawn here.
            var icon = component.GetType()
                .GetProperty("Icon", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?
                .GetValue(component);

            if (icon is null)
            {
                return null;
            }

            if (StandIns.GetBytes(icon) is { Length: > 0 } bytes)
            {
                return Convert.ToBase64String(bytes);
            }

            problem = "It is drawn by code instead of read from an image file.";
        }
        catch (Exception exception)
        {
            problem = Explain(exception);
        }

        warnings.Add($"{component.Name}: the icon couldn't be read. {problem}");
        return null;
    }

    private static string Explain(Exception exception)
    {
        while (exception is TargetInvocationException or TypeInitializationException && exception.InnerException is { } inner)
        {
            exception = inner;
        }

        return exception is DllNotFoundException or EntryPointNotFoundException
            ? "Creating it calls Rhino's own geometry code, which only runs inside Rhino. "
              + "Look for geometry that is made in its constructor, a field, or where its ports are registered."
            : $"{exception.GetType().Name}: {exception.Message}";
    }
}
