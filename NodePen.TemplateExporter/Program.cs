using System.Runtime.CompilerServices;
using NodePen.Grasshopper;
using NodePen.TemplateExporter;

if (args.Length is not (1 or 2))
{
    Console.WriteLine("Usage: NodePen.TemplateExporter <plugin.gha> [templates.json]");
    return 2;
}

var plugin = Path.GetFullPath(args[0]);
var output = args.Length == 2 ? args[1] : Path.ChangeExtension(plugin, ".templates.json");

if (!File.Exists(plugin))
{
    Report("error", $"There is no plugin at {plugin}.");
    return 1;
}

StandIns.Install(plugin);
return Run();

// In its own method, because .NET loads Grasshopper as soon as it reaches a method that uses it.
[MethodImpl(MethodImplOptions.NoInlining)]
int Run()
{
    var result = PluginReader.Read(plugin);

    foreach (var note in result.Notes)
    {
        Console.WriteLine($"NodePen: {note}");
    }

    foreach (var warning in result.Warnings)
    {
        Report("warning", warning);
    }

    foreach (var error in result.Errors)
    {
        Report("error", error);
    }

    // The components that did work are still written, so that one broken component doesn't hold up the rest.
    File.WriteAllText(output, NodeTemplate.WriteList(result.Templates));
    Console.WriteLine($"Wrote {result.Templates.Count} NodePen template(s) to {output}");

    return result.Errors.Count == 0 ? 0 : 1;
}

// MSBuild recognises this format, and shows the message in the build's own list of errors and warnings.
static void Report(string level, string message) =>
    Console.WriteLine($"NodePen : {level} NODEPEN: {message.ReplaceLineEndings(" ")}");
