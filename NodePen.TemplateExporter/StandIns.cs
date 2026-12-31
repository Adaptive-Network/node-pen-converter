using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace NodePen.TemplateExporter;

/// <summary>
/// Stands in for Windows Forms and System.Drawing, so that Grasshopper's code loads on any system.
/// The types are Microsoft's, but every method does nothing. That is enough to create a component, and an image keeps
/// the bytes that it was made from, so that icons can be read.
/// </summary>
public static class StandIns
{
    private const string BytesField = "StandInBytes";

    /// <summary>Must run before any code that uses a Grasshopper type.</summary>
    public static void Install(string pluginPath)
    {
        var standIns = Path.Combine(AppContext.BaseDirectory, "windows");
        var plugin = Path.GetDirectoryName(pluginPath)!;

        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            // A plugin may be built against a newer Grasshopper than this one.
            if (AssemblyLoadContext.Default.Assemblies.FirstOrDefault(assembly => assembly.GetName().Name == name.Name) is { } loaded)
            {
                return loaded;
            }

            var standIn = Path.Combine(standIns, name.Name + ".dll");

            if (File.Exists(standIn))
            {
                return context.LoadFromStream(Create(standIn));
            }

            return new[] { AppContext.BaseDirectory, plugin }
                .SelectMany(folder => new[] { ".dll", ".gha" }.Select(extension => Path.Combine(folder, name.Name + extension)))
                .Where(File.Exists)
                .Select(context.LoadFromAssemblyPath)
                .FirstOrDefault();
        };
    }

    /// <summary>The bytes of the file that an image was made from, if it was made from one.</summary>
    public static byte[]? GetBytes(object image) =>
        image.GetType().GetField(BytesField)?.GetValue(image) as byte[];

    /// <summary>The generated code calls this.</summary>
    public static byte[] Read(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>The generated code calls this. It is how a .resx file stores some images.</summary>
    public static object? ToImage(object? value) =>
        value is byte[] bytes ? new System.Drawing.Bitmap(new MemoryStream(bytes)) : null;

    private static MemoryStream Create(string path)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(path));
        using var assembly = AssemblyDefinition.ReadAssembly(path, new() { AssemblyResolver = resolver });
        var module = assembly.MainModule;

        // .NET refuses to load an assembly that is marked as being for reference only.
        foreach (var attribute in assembly.CustomAttributes.Where(a => a.AttributeType.Name == "ReferenceAssemblyAttribute").ToList())
        {
            assembly.CustomAttributes.Remove(attribute);
        }

        foreach (var method in module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            Clear(method);
        }

        if (module.GetType("System.Drawing.Image") is { } image)
        {
            KeepBytes(module, image);
        }

        var stream = new MemoryStream();
        assembly.Write(stream);
        stream.Position = 0;
        return stream;
    }

    /// <summary>Makes a method return the default value of its type.</summary>
    private static void Clear(MethodDefinition method)
    {
        // There is no default for a reference to a variable, so these keep throwing.
        if (method.ReturnType.IsByReference)
        {
            return;
        }

        var body = method.Body = new Mono.Cecil.Cil.MethodBody(method) { InitLocals = true };
        var il = body.GetILProcessor();

        if (method.ReturnType.MetadataType != MetadataType.Void)
        {
            var result = new VariableDefinition(method.ReturnType);
            body.Variables.Add(result);
            il.Emit(OpCodes.Ldloc, result);
        }

        il.Emit(OpCodes.Ret);
    }

    private static void KeepBytes(ModuleDefinition module, TypeDefinition image)
    {
        var field = new FieldDefinition(BytesField, Mono.Cecil.FieldAttributes.Public, module.ImportReference(typeof(byte[])));
        image.Fields.Add(field);

        var read = module.ImportReference(typeof(StandIns).GetMethod(nameof(Read)));
        var toImage = module.ImportReference(typeof(StandIns).GetMethod(nameof(ToImage)));
        var getStream = module.ImportReference(typeof(Assembly).GetMethod(nameof(Assembly.GetManifestResourceStream), [typeof(Type), typeof(string)]));
        var getAssembly = module.ImportReference(typeof(Type).GetProperty(nameof(Type.Assembly))!.GetMethod);

        foreach (var constructor in module.GetType("System.Drawing.Bitmap").Methods.Where(method => method.IsConstructor && !method.IsStatic))
        {
            var parameters = constructor.Parameters.Select(parameter => parameter.ParameterType.Name).ToArray();

            Action<ILProcessor>? load = parameters switch
            {
                ["Stream", ..] => il =>
                {
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Call, read);
                },
                // An embedded file, found by a type in the same namespace.
                ["Type", "String"] => il =>
                {
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Callvirt, getAssembly);
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldarg_2);
                    il.Emit(OpCodes.Callvirt, getStream);
                    il.Emit(OpCodes.Call, read);
                },
                // A copy, perhaps at another size.
                ["Image", ..] => il =>
                {
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldfld, field);
                },
                _ => null,
            };

            if (load is null)
            {
                continue;
            }

            var il = constructor.Body.GetILProcessor();
            il.Clear();
            il.Emit(OpCodes.Ldarg_0);
            load(il);
            il.Emit(OpCodes.Stfld, field);
            il.Emit(OpCodes.Ret);
        }

        foreach (var method in image.Methods.Where(method => method.Name == "FromStream"))
        {
            var il = method.Body.GetILProcessor();
            il.Clear();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, read);
            il.Emit(OpCodes.Call, toImage);
            il.Emit(OpCodes.Castclass, image);
            il.Emit(OpCodes.Ret);
        }

        var convert = module.GetType("System.Drawing.ImageConverter").Methods.Single(method => method.Name == "ConvertFrom");
        var converter = convert.Body.GetILProcessor();
        converter.Clear();
        converter.Emit(OpCodes.Ldarg_3);
        converter.Emit(OpCodes.Call, toImage);
        converter.Emit(OpCodes.Ret);
    }
}
