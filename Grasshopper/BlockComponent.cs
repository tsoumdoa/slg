using System.Globalization;
using GH_IO.Serialization;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Attributes;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
using Rhino;

namespace Slg;

public sealed class SlgInfo : GH_AssemblyInfo
{
    public override string Name => "SLG";
    public override string AuthorName => "SLG contributors";
    public override string Description => "Slop Language for Grasshopper";
    public override Guid Id => new("a7e308ca-c1c0-4ea7-8256-84eb3c893ba3");
    public override Bitmap Icon => BlockComponent.Mark;
}

public sealed class BlockComponent : GH_Component
{
    private string source = "[1, 2, 3] |> map(x -> x * x)";
    private Script? compiled;
    private string? compiledModule;

    public BlockComponent() : base("SLG Block", "SLG",
        "Evaluate an SLG expression. Double-click to edit.", "Maths", "Script") { }

    public override Guid ComponentGuid => new("ea036f05-c441-4cbb-8cc8-97cbd065a79b");
    internal static readonly Bitmap Mark = CreateMark();
    protected override Bitmap Icon => Mark;

    private static Bitmap CreateMark()
    {
        var bitmap = new Bitmap(24, 24);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.Clear(Color.FromArgb(23, 45, 57));
        using var pen = new Pen(Color.FromArgb(123, 246, 194), 2.5f);
        graphics.DrawLine(pen, 6, 4, 6, 20);
        graphics.DrawLines(pen, new Point[] { new(10, 5), new(19, 12), new(10, 19) });
        return bitmap;
    }

    protected override void RegisterInputParams(GH_InputParamManager p)
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            int i = p.AddGenericParameter(name, name, "Rename this input to change its SLG variable.", GH_ParamAccess.tree);
            p[i].Optional = true;
            p[i].MutableNickName = true;
        }
        int lib = p.AddTextParameter("Module", "lib", "Optional shared SLG bindings from a multiline Panel.", GH_ParamAccess.item);
        p[lib].Optional = true;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager p) =>
        p.AddGenericParameter("Result", "R", "Last expression, preserving branch paths.", GH_ParamAccess.tree);

    protected override void SolveInstance(IGH_DataAccess da)
    {
        try
        {
            var inputs = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < 3; i++)
            {
                if (Params.Input[i].SourceCount == 0 && Params.Input[i].VolatileDataCount == 0) continue;
                if (!da.GetDataTree(i, out GH_Structure<IGH_Goo> data)) continue;
                string name = Params.Input[i].NickName;
                if (!inputs.TryAdd(name, ReadData(data)))
                    throw new InvalidOperationException($"Duplicate input name '{name}'. Rename one of the inputs.");
            }

            string module = "";
            da.GetData(3, ref module);
            if (compiled is null || module != compiledModule)
            {
                compiled = Script.Compile(source, module);
                compiledModule = module;
            }
            var units = RhinoDoc.ActiveDoc?.ModelUnitSystem ?? UnitSystem.Meters;
            var library = Geometry.Library(RhinoMath.UnitScale(UnitSystem.Meters, units));
            var result = Shapes.ToTree(compiled.Run(inputs, library));
            var output = new GH_Structure<IGH_Goo>();
            foreach (var (key, items) in result.Branches)
            {
                var path = new GH_Path(key.Split(';').Select(int.Parse).ToArray());
                output.EnsurePath(path);
                foreach (var item in items)
                {
                    if (item is Delegate) throw new InvalidOperationException("Call the function before returning it.");
                    output.Append(GH_Convert.ToGoo(item), path);
                }
            }
            da.SetDataTree(0, output);
        }
        catch (Exception ex)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, ex.Message);
        }
    }

    private static object ReadData(GH_Structure<IGH_Goo> data)
    {
        if (data.PathCount == 1 && data.Paths[0].Indices is [0])
        {
            var items = data.Branches[0];
            return items.Count == 1 ? Unwrap(items[0]) : items.Select(Unwrap).ToArray();
        }

        return new Tree(data.Paths.Select((path, i) =>
            KeyValuePair.Create(string.Join(";", path.Indices), data.Branches[i].Select(Unwrap).ToArray())));
    }

    private static object Unwrap(IGH_Goo? goo) => goo?.ScriptVariable() switch
    {
        null => throw new InvalidOperationException("Remove null items from the input before running SLG."),
        IConvertible number when number is int or long or float or decimal or short or byte =>
            number.ToDouble(CultureInfo.InvariantCulture),
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) => n,
        var value => value
    };

    public override bool Write(GH_IWriter writer)
    {
        writer.SetString("SlgSource", source);
        return base.Write(writer);
    }

    public override bool Read(GH_IReader reader)
    {
        reader.TryGetString("SlgSource", ref source);
        compiled = null;
        return base.Read(reader);
    }

    public override void CreateAttributes() => m_attributes = new BlockAttributes(this);

    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        Menu_AppendItem(menu, "Edit SLG…", (_, _) => Edit());
    }

    private void Edit()
    {
        using var editor = new BlockEditor(source, Params.Input.Take(3).Select(p => p.NickName));
        if (editor.ShowDialog(Grasshopper.Instances.ActiveCanvas) != DialogResult.OK || editor.Source == source)
            return;
        RecordUndoEvent("Edit SLG");
        source = editor.Source;
        compiled = null;
        ExpireSolution(true);
    }

    private sealed class BlockAttributes(BlockComponent owner) : GH_ComponentAttributes(owner)
    {
        public override GH_ObjectResponse RespondToMouseDoubleClick(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (e.Button != MouseButtons.Left) return base.RespondToMouseDoubleClick(sender, e);
            owner.Edit();
            return GH_ObjectResponse.Handled;
        }
    }
}
