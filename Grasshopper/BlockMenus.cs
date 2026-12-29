using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;

namespace Slg;

public sealed partial class BlockComponent
{
    private const string StarterScript = "[1, 2, 3] |> map(x -> x * x)";

    private bool CanInsertExample => !legacy && !Locked && inline == null &&
        (string.IsNullOrWhiteSpace(source) || source == StarterScript) &&
        !DataInputs.Any(HasData) && !Params.Output.Any(p => p.Recipients.Count != 0);

    private void AppendUtilities(ToolStripDropDown menu)
    {
        if (CanInsertExample)
        {
            var examples = new ToolStripMenuItem("&Insert example") { AccessibleName = "Insert example" };
            void Example(string title, string script, string help) =>
                examples.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) => TryMenuAction(() =>
                {
                    // Menus can remain open after a document or socket change.
                    if (CanInsertExample) ApplySource(script);
                })) { ToolTipText = help });

            Example("&Rectangle from sliders",
                "// Dimensions in millimeters\nin { width: Number, depth: Number }\nrec(width * 1mm, depth * 1mm)",
                "Connect two number sliders. Use Show output in Rhino to see the rectangle.");
            Example("&Rounded extrusion",
                "// Rounded extrusion\nrec(4m, 3m)\n  |> fillet(200mm)\n  |> solid_extrude(:Z * 2m)",
                "Run a closed profile through fillet and extrusion.");
            Example("&Filter by type",
                "// Keep curved profiles\nitems = [origin, circle(2m), rec(1m, 3m)]\nitems\n  |> filter(g -> is_type(g, \"Curve\"))",
                "Filter a mixed list with a geometry type guard.");
            Example("&Match parent branches",
                "// Match the nearest parent\nkids = with_paths([[0, 2, 1], [0, 2, 7]], [[10], [20]])\nrates = with_paths([[0, 2], [0, 2, 7]], [[3], [5]])\nkids\n  |> match_parent(rates, (v, k) -> v * k)",
                "Apply the closest parent factor and an exact override.");
            menu.Items.Add(examples);
        }

        var show = new ToolStripMenuItem("&Show output in Rhino")
        {
            AccessibleName = "Show output in Rhino",
            ToolTipText = "Connect an output to a separate Grasshopper Geometry parameter.",
            Enabled = !Locked && inline == null && OnPingDocument() != null
        };
        foreach (var port in Params.Output)
        {
            show.DropDownItems.Add(new ToolStripMenuItem(port.NickName.Replace("&", "&&"), null,
                (_, _) => TryMenuAction(() => ShowOutput(port)))
            {
                AccessibleName = port.NickName,
                ToolTipText = "Adds a Geometry parameter for this output. Only geometric values can be displayed."
            });
        }
        menu.Items.Add(show);
    }

    private void TryMenuAction(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, e.Message);
            OnDisplayExpired(false);
        }
    }

    private void ShowOutput(IGH_Param port)
    {
        var doc = OnPingDocument();
        if (doc == null || Locked || inline != null || !Params.Output.Contains(port)) return;
        Attributes.PerformLayout();
        var viewer = CreateViewer(port, doc.Objects.Where(o => o is not GH_Group && o.Attributes != null)
            .Select(o => o.Attributes.Bounds));
        try
        {
            if (!doc.AddObject(viewer, false))
                throw new InvalidOperationException("Could not add a Geometry parameter to the document.");
            viewer.AddSource(port);
            if (!viewer.Sources.Contains(port) ||
                doc.UndoUtil.RecordAddObjectEvent("Show SLG output in Rhino", viewer) == Guid.Empty)
                throw new InvalidOperationException("Could not record the new Geometry parameter and wire for undo.");
        }
        catch
        {
            if (viewer.OnPingDocument() == doc) doc.RemoveObject(viewer, false);
            throw;
        }
        viewer.ExpireSolution(true);
    }

    private Param_Geometry CreateViewer(IGH_Param port, IEnumerable<RectangleF> obstacles)
    {
        var viewer = new Param_Geometry { Hidden = false };
        if (port.NickName != "R") viewer.NickName = port.NickName;
        viewer.CreateAttributes();
        var attr = viewer.Attributes;
        attr.PerformLayout();
        // Start beside the output grip and move down past occupied canvas space.
        var box = attr.Bounds;
        box.Offset(Attributes.Bounds.Right + 54 - attr.InputGrip.X,
            port.Attributes.OutputGrip.Y - attr.InputGrip.Y);
        foreach (var obstacle in obstacles.Where(r => r.Right + 8 > box.Left && r.Left - 8 < box.Right)
                     .OrderBy(r => r.Top))
        {
            if (obstacle.Top - 8 >= box.Bottom) break;
            box.Y = Math.Max(box.Y, obstacle.Bottom + 8);
        }
        attr.Pivot = new PointF(attr.Pivot.X + box.Left - attr.Bounds.Left, attr.Pivot.Y + box.Top - attr.Bounds.Top);
        attr.ExpireLayout();
        attr.PerformLayout();
        return viewer;
    }
}
