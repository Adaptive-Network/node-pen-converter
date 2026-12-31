using System.Drawing;
using System.Resources;
using System.Windows.Forms;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Types;
using Rhino.Geometry;

namespace NodePen.TemplateExporter.SamplePlugin;

/// <summary>A plugin declares this itself. The exporter only looks at the name.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class NodePenComponentAttribute : Attribute;

public class SamplePluginInfo : GH_AssemblyInfo
{
    public override string Name => "Sample Plugin";
    public override Guid Id => new("5f6b8d0c-3a43-4f4a-9a51-0b8f6f3c1a01");
}

public abstract class SampleComponent(string name, string nickName, string description)
    : GH_Component(name, nickName, description, "Sample", "Structure")
{
    protected override void SolveInstance(IGH_DataAccess access) { }
}

[NodePenComponent]
public class BeamComponent() : SampleComponent("Beam", "Bm", "Makes a beam")
{
    public override Guid ComponentGuid => new("5f6b8d0c-3a43-4f4a-9a51-0b8f6f3c1a02");
    public override IEnumerable<string> Keywords => ["girder"];
    protected override Bitmap Icon => new(typeof(BeamComponent).Assembly.GetManifestResourceStream("NodePen.TemplateExporter.SamplePlugin.Icons.Beam.png")!);

    protected override void RegisterInputParams(GH_InputParamManager manager)
    {
        manager.AddLineParameter("Axis", "A", "The centre line", GH_ParamAccess.item);
        manager.AddNumberParameter("Width", "W", "The width", GH_ParamAccess.item, 0.25);
        manager.AddIntegerParameter("Count", "N", "How many", GH_ParamAccess.item, 3);
        manager.AddBooleanParameter("Cap", "C", "Close the ends", GH_ParamAccess.item, true);
        manager.AddTextParameter("Grade", "G", "The steel grade", GH_ParamAccess.item, "S355");
        manager.AddColourParameter("Colour", "Co", "The display colour", GH_ParamAccess.item, Color.FromArgb(243, 149, 50));
        manager.AddPointParameter("Origin", "O", "The start", GH_ParamAccess.item, new Point3d(1, 2.5, 0));
        manager.AddVectorParameter("Up", "U", "The up direction", GH_ParamAccess.item, Vector3d.ZAxis);
        manager.AddIntervalParameter("Range", "R", "The part to keep", GH_ParamAccess.item, new Interval(0, 1));
        manager[manager.AddGenericParameter("Tags", "T", "Anything", GH_ParamAccess.list)].Optional = true;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager manager)
    {
        manager.AddBrepParameter("Beam", "B", "The beam", GH_ParamAccess.item);
        manager.AddInterval2DParameter("Domain", "D", "The surface domain", GH_ParamAccess.tree);
    }

    // Uses Windows Forms, as many components do.
    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu) => Menu_AppendItem(menu, "Round");
}

[NodePenComponent]
public class LoadComponent() : SampleComponent("Load", "Ld", "Makes a load")
{
    private static readonly ResourceManager Resources = new("NodePen.TemplateExporter.SamplePlugin.Resources", typeof(LoadComponent).Assembly);

    public override Guid ComponentGuid => new("5f6b8d0c-3a43-4f4a-9a51-0b8f6f3c1a03");
    public override GH_Exposure Exposure => GH_Exposure.hidden;
    protected override Bitmap? Icon => (Bitmap?)Resources.GetObject("Load");

    protected override void RegisterInputParams(GH_InputParamManager manager)
    {
        manager.AddPlaneParameter("Plane", "P", "Where it acts", GH_ParamAccess.item, Plane.WorldXY);
        manager.AddNumberParameter("Factors", "F", "The load factors", GH_ParamAccess.list, [1.35, 1.5]);
        manager.AddParameter(new BeamParameter());
    }

    protected override void RegisterOutputParams(GH_OutputParamManager manager) { }
}

/// <summary>A type of data that only this plugin has.</summary>
public class BeamParameter() : GH_Param<GH_String>("Beam", "B", "A beam", "Sample", "Structure", GH_ParamAccess.item)
{
    public override Guid ComponentGuid => new("5f6b8d0c-3a43-4f4a-9a51-0b8f6f3c1a04");
    public override string TypeName => "Beam";
}

/// <summary>Has no attribute, so it isn't exported.</summary>
public class InternalComponent() : SampleComponent("Internal", "In", "Not for NodePen")
{
    public override Guid ComponentGuid => new("5f6b8d0c-3a43-4f4a-9a51-0b8f6f3c1a05");
    protected override void RegisterInputParams(GH_InputParamManager manager) { }
    protected override void RegisterOutputParams(GH_OutputParamManager manager) { }
}

/// <summary>Can't be created outside Rhino, because it makes real geometry.</summary>
[NodePenComponent]
public class GeometryComponent() : SampleComponent("Geometry", "Geo", "Makes geometry while it registers its ports")
{
    public override Guid ComponentGuid => new("5f6b8d0c-3a43-4f4a-9a51-0b8f6f3c1a06");

    protected override void RegisterInputParams(GH_InputParamManager manager) =>
        manager.AddMeshParameter("Shape", "S", $"A mesh, such as {new Sphere(Point3d.Origin, 1).ToBrep().Faces.Count} faces", GH_ParamAccess.item);

    protected override void RegisterOutputParams(GH_OutputParamManager manager) { }
}

[NodePenComponent]
public class NotAComponent;
