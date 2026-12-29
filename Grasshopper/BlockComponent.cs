using System.Globalization;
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

public sealed partial class BlockComponent : GH_Component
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
        int lib = p.AddTextParameter("Module", "lib", "Optional shared SLG bindings from a multiline Panel.", GH_ParamAccess.item);
        p[lib].Optional = true;
        p[lib].MutableNickName = false;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager p)
    {
        int result = p.AddGenericParameter("R", "R", "Last expression, preserving branch paths.", GH_ParamAccess.tree);
        p[result].MutableNickName = false;
    }

    private string module = "";
    private string[] required = [];

    protected override void SolveInstance(IGH_DataAccess da)
    {
        try
        {
            module = "";
            da.GetData(Params.Input.Count - 1, ref module);
            var units = RhinoDoc.ActiveDoc?.ModelUnitSystem ?? UnitSystem.Meters;
            var library = Geometry.Library(RhinoMath.UnitScale(UnitSystem.Meters, units));
            if (compiled is null || module != compiledModule)
            {
                var script = Script.Compile(source, module);
                required = legacy ? [] : Discover(script);
                compiled = script;
                compiledModule = module;
            }

            if (!legacy) CheckModuleInputs(compiled);
            var inputs = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < Params.Input.Count - 1; i++)
            {
                var param = Params.Input[i];
                var name = param.NickName;
                if (!legacy && !required.Contains(name))
                {
                    WarnUnused("input", name);
                    continue;
                }
                if (param.SourceCount == 0 && param.VolatileDataCount == 0) continue;
                if (!da.GetDataTree(i, out GH_Structure<IGH_Goo> data)) continue;
                if (!inputs.TryAdd(name, ReadData(data)))
                    throw new InvalidOperationException($"Duplicate input name '{name}'. Rename one of the inputs.");
            }
            var missing = required.Except(inputs.Keys).ToArray();
            if (missing.Length > 0)
                throw new InvalidOperationException($"Missing input: {string.Join(", ", missing)}. Connect data or reapply the script after changing lib.");

            var results = compiled.RunOutputs(inputs, library);
            // Convert every result before publishing any of them.
            var trees = results.ToDictionary(pair => pair.Key, pair => OutputTree(pair.Key, pair.Value));
            for (int i = 0; i < Params.Output.Count; i++)
            {
                var name = legacy ? "R" : Params.Output[i].NickName;
                if (trees.TryGetValue(name, out var tree)) da.SetDataTree(i, tree);
                else WarnUnused("output", name);
            }
        }
        catch (Exception ex)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, ex.Message);
        }
    }

    private void WarnUnused(string side, string name) =>
        AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
            $"Unused {side} '{name}'. Restore its name in code or disconnect, clear stored data and reapply.");

    private static GH_Structure<IGH_Goo> OutputTree(string name, object value)
    {
        var output = new GH_Structure<IGH_Goo>();
        foreach (var (key, items) in Shapes.ToTree(value).Branches)
        {
            var path = new GH_Path(key.Split(';').Select(int.Parse).ToArray());
            output.EnsurePath(path);
            foreach (var item in items)
            {
                if (item is Delegate) throw new InvalidOperationException($"Output '{name}': call the function before returning it.");
                output.Append(GH_Convert.ToGoo(item), path);
            }
        }
        return output;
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

    public override void CreateAttributes() => m_attributes = new BlockAttributes(this);

    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        Menu_AppendItem(menu, "Edit SLG…", (_, _) => Edit());
    }

    private void Edit(bool quick = false)
    {
        using var editor = new BlockEditor(source, Plan);
        var canvas = Grasshopper.Instances.ActiveCanvas;
        if (quick && canvas != null)
        {
            editor.FormBorderStyle = FormBorderStyle.None;
            editor.Padding = new Padding(6);
            var anchor = canvas.PointToScreen(Point.Round(canvas.Viewport.ProjectPoint(Attributes.Bounds.Location)));
            var area = Screen.FromPoint(anchor).WorkingArea;
            editor.StartPosition = FormStartPosition.Manual;
            editor.Location = new Point(Math.Clamp(anchor.X, area.Left, Math.Max(area.Left, area.Right - editor.Width)),
                Math.Clamp(anchor.Y, area.Top, Math.Max(area.Top, area.Bottom - editor.Height)));
        }
        if (editor.ShowDialog(canvas) == DialogResult.OK)
            ApplySource(editor.Source);
    }

    private sealed class BlockAttributes(BlockComponent owner) : GH_ComponentAttributes(owner)
    {
        private string[] lines = [];

        protected override void Layout()
        {
            lines = owner.source.ReplaceLineEndings("\n").Split('\n')
                .Select(s => s.Trim()).Where(s => s.Length != 0 && !s.StartsWith("//")).Take(4).ToArray();
            if (lines.Length == 0) lines = ["SLG"];
            if (lines.Length > 3) lines = [lines[0], lines[1], lines[2] + " …"];
            var box = LayoutComponentBox(owner);
            float width = Math.Clamp(lines.Max(s => s.Length) * 6.7f + 18, 68, 210);
            float height = Math.Max(box.Height, lines.Length * 14 + 10);
            m_innerBounds = new RectangleF(Pivot.X - width / 2, Pivot.Y - height / 2, width, height);
            LayoutInputParams(owner, m_innerBounds);
            LayoutOutputParams(owner, m_innerBounds);
            Bounds = LayoutBounds(owner, m_innerBounds);
        }

        protected override void Render(GH_Canvas canvas, Graphics graphics, GH_CanvasChannel channel)
        {
            if (channel != GH_CanvasChannel.Objects)
            {
                base.Render(canvas, graphics, channel);
                return;
            }
            RenderComponentCapsule(canvas, graphics, true, false, true, true, true, false);
            var box = RectangleF.Inflate(m_innerBounds, -3, -3);
            using var background = new SolidBrush(Color.FromArgb(23, 45, 57));
            graphics.FillRectangle(background, box);
            using var font = new Font("Consolas", 11, FontStyle.Regular, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Color.FromArgb(182, 249, 218));
            using var format = new StringFormat { FormatFlags = StringFormatFlags.NoWrap,
                Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
            float top = box.Top + (box.Height - 14 * lines.Length) / 2;
            foreach (var line in lines)
            {
                graphics.DrawString(line, font, ink, new RectangleF(box.Left + 4, top, box.Width - 8, 14), format);
                top += 14;
            }
        }

        public override GH_ObjectResponse RespondToMouseDoubleClick(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (e.Button != MouseButtons.Left) return base.RespondToMouseDoubleClick(sender, e);
            owner.Edit(quick: true);
            return GH_ObjectResponse.Handled;
        }
    }
}
