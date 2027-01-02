using System.Globalization;
using System.Runtime.CompilerServices;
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

public sealed partial class BlockComponent : GH_Component, IGH_PreviewObject
{
    private string source = StarterScript;
    private Script? compiled;
    private readonly SolveCache solveCache = new();
    private bool showGeometry;
    private bool showPerformance;
    private string? performanceCaption;
    private GeometryPreview? preview;
    private CodeDiagnostic? errorSite;
    private string? errorCaption, warningCaption;
    private HashSet<IGH_Param>? unused;
    private bool IsUnused(IGH_Param port) => unused?.Contains(port) == true;

    public override void RemovedFromDocument(GH_Document document)
    {
        InterruptEditor();
        solveCache.Clear();
        base.RemovedFromDocument(document);
    }

    private void InterruptEditor()
    {
        if (inline is not { } editor) return;
        // An external change (e.g. document undo) must not rebase an open draft.
        if (editor.Dirty) interrupted = new(editor.OriginalSource, editor.Source);
        editor.Dispose();
    }

    public override void ClearData()
    {
        pipeTypes.Clear();
        performanceCaption = null;
        warningCaption = null;
        unused?.Clear();
        errorCaption = null;
        errorSite = null;
        preview = null;
        base.ClearData();
    }

    private void ToggleGeometry()
    {
        RecordUndoEvent("Toggle SLG geometry preview");
        showGeometry = !showGeometry;
        warningCaption = null;
        unused?.Clear();
        errorCaption = null;
        errorSite = null;
        preview = null;
        Attributes.ExpireLayout();
        ExpireSolution(true);
    }
    private string? compiledModule;

    public BlockComponent() : base("SLG Block", "SLG",
        "Evaluate an SLG expression. Double-click to edit.", "Maths", "Script") { base.Hidden = true; }

    // GH_Component.Hidden is sealed. Pin the preview interface and suppress
    // both rendering passes even when a host writes the base flag directly.
    public new bool Hidden { get => true; set => base.Hidden = true; }
    public override bool IsPreviewCapable => false;
    public override Rhino.Geometry.BoundingBox ClippingBox => Rhino.Geometry.BoundingBox.Empty;
    public override void DrawViewportMeshes(IGH_PreviewArgs args) { }
    public override void DrawViewportWires(IGH_PreviewArgs args) { }

    public override Guid ComponentGuid => new("ea036f05-c441-4cbb-8cc8-97cbd065a79b");
    internal static readonly Bitmap Mark = CreateMark();
    protected override Bitmap Icon => Mark;

    private static Bitmap CreateMark()
    {
        var bitmap = new Bitmap(24, 24);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.Clear(Color.FromArgb(37, 36, 33));
        DrawMark(graphics, 0, 0, 24, Color.FromArgb(184, 208, 148));
        return bitmap;
    }

    internal static void DrawMark(Graphics g, float x, float y, float size, Color color)
    {
        var state = g.Save();
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TranslateTransform(x, y);
        g.ScaleTransform(size / 24, size / 24);
        using var pen = new Pen(color, 2.6f);
        g.DrawLine(pen, 5, 4, 5, 20);
        g.DrawLines(pen, new Point[] { new(10, 5), new(19, 12), new(10, 19) });
        g.Restore(state);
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
    private readonly HashSet<string> treeInputs = new(StringComparer.Ordinal);

    private void ToggleTreeInput(string name)
    {
        RecordUndoEvent("Toggle SLG tree access");
        if (!treeInputs.Remove(name)) treeInputs.Add(name);
        ExpireSolution(true);
    }

    protected override void SolveInstance(IGH_DataAccess da)
    {
        var units = RhinoDoc.ActiveDoc?.ModelUnitSystem ?? UnitSystem.Meters;
        SolveAtScale(da, RhinoMath.UnitScale(UnitSystem.Meters, units));
    }

    private void SolveAtScale(IGH_DataAccess da, double meters)
    {
        pipeTypes.Clear();
        long started = showPerformance ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        performanceCaption = null;
        warningCaption = null;
        unused?.Clear();
        errorCaption = null;
        errorSite = null;
        preview = null;
        try
        {
            module = "";
            da.GetData(Params.Input.Count - 1, ref module);
            var library = Geometry.Library(meters);
            if (compiled is null || module != compiledModule)
            {
                var script = Script.Compile(source, module);
                required = legacy ? [] : Discover(script);
                solveCache.Clear();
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
                    WarnUnused("input", param);
                    continue;
                }
                if (param.SourceCount == 0 && param.VolatileData.PathCount == 0) continue;
                if (!da.GetDataTree(i, out GH_Structure<IGH_Goo> data)) continue;
                var type = SocketType(compiled, i, name);
                if (!inputs.TryAdd(name, ReadSocket(data, name, type, treeInputs.Contains(name))))
                    throw new InvalidOperationException($"Duplicate input name '{name}'. Rename one of the inputs.");
            }
            // Both branches have sockets. Only report missing data when an
            // expression actually reads that socket (lazy if/and/or).
            foreach (string name in required)
                inputs.TryAdd(name, new MissingInput(name));

            using var queries = Geometry.BeginSolve();
            // Only a component in a document can be stopped. Asking about Esc needs a running Rhino.
            var results = compiled.RunCached(inputs, library, solveCache, OnPingDocument() == null ? null : GH_Document.IsEscapeKeyDown);
            long evaluated = showPerformance ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            // Convert every result before publishing any of them.
            var trees = results.ToDictionary(pair => pair.Key, pair => OutputTree(pair.Key, pair.Value));
            for (int i = 0; i < Params.Output.Count; i++)
            {
                var name = legacy ? "R" : Params.Output[i].NickName;
                if (trees.TryGetValue(name, out var tree))
                {
                    da.SetDataTree(i, tree);
                    if (i < pipeLines.Count)
                    {
                        var value = results[name];
                        pipeTypes[name] = value is Tree ? "Tree" : value is object[] ? "List" :
                            Geometry.TypeName(value.GetType()) ?? "Any";
                    }
                }
                else WarnUnused("output", Params.Output[i]);
            }
            // Drawing is optional. A preview failure must never invalidate solved outputs.
            if (showGeometry && !compact)
            {
                try { preview = GeometryPreview.Create(results); }
                catch (Exception e)
                {
                    warningCaption ??= "Panel preview unavailable";
                    AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Preview unavailable. " + e.Message);
                }
            }
            if (showPerformance)
            {
                double total = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                double publish = System.Diagnostics.Stopwatch.GetElapsedTime(evaluated).TotalMilliseconds;
                int hits = solveCache.Hits + (GeometrySolveCache.Current?.Hits ?? 0);
                performanceCaption = $"{total:0.000} ms · {hits} hits · outputs {publish:0.000} ms";
            }
        }
        catch (OperationCanceledException)
        {
            // Esc stops the whole definition, like in Grasshopper's own long components.
            errorCaption = "Stopped with Esc. Recompute to try again.";
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, errorCaption);
            OnPingDocument()?.RequestAbortSolution();
        }
        catch (Exception ex)
        {
            var rows = PanelSyntax.DisplayLines(source).Split('\n');
            if (CodeDiagnostic.Locate(PanelSyntax.EditorDiagnostic(ex.Message, source), rows) is { } site)
            {
                // The canvas expands tabs to four cells. Convert once at solve time.
                var prefix = rows[site.Line - 1][..(site.Column - 1)];
                errorSite = site with { Column = 1 + prefix.Replace("\t", "    ").Length };
            }
            int suggestion = ex.Message.IndexOf("Did you mean", StringComparison.Ordinal);
            errorCaption = suggestion >= 0 ? ex.Message[suggestion..] : ex.Message;
            if (errorSite is { } mark && !errorCaption.StartsWith("Line "))
                errorCaption = $"L{mark.Line} · {errorCaption}";
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, ex.Message);
        }
    }

    private void WarnUnused(string side, IGH_Param port)
    {
        string name = port.NickName;
        (unused ??= []).Add(port);
        warningCaption ??= $"Unused {side} · {name}";
        AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
            $"Unused {side} '{name}'. Restore its name in code or disconnect, clear stored data and reapply.");
    }

    private static GH_Structure<IGH_Goo> OutputTree(string name, object value)
    {
        var output = new GH_Structure<IGH_Goo>();
        // Flat outputs need no intermediate sorted tree or string path.
        if (value is not (Tree or object[])) output.Append(ConvertItem(value), new GH_Path(0));
        else if (value is object[] flat && flat.Length < 2_000_000 && !flat.Any(v => v is Tree or object[]))
            Branch(flat, new GH_Path(0));
        else
            foreach (var (key, items) in Shapes.ToTree(value).Branches)
                Branch(items, new GH_Path(key.Split(';').Select(int.Parse).ToArray()));
        return output;

        void Branch(object[] items, GH_Path path)
        {
            var branch = output.EnsurePath(path);
            branch.EnsureCapacity(items.Length);
            foreach (var item in items) branch.Add(ConvertItem(item));
        }

        IGH_Goo ConvertItem(object item)
        {
            if (item is double number) return new GH_Number(number);
            if (item is bool flag) return new GH_Boolean(flag);
            if (item is Rhino.Geometry.Point3d point) return new GH_Point(point);
            if (item is Rhino.Geometry.Vector3d vector) return new GH_Vector(vector);
            if (item is Delegate) throw new InvalidOperationException($"Output '{name}': call the function before returning it.");
            // Share the cached mesh, but let a component that edits it in place work on its own copy.
            object shown = item is CurvePath path ? path.ToCurve() : item is PolyMesh mesh ? mesh.ToMesh().DuplicateShallow() : item;
            var goo = GH_Convert.ToGoo(shown)
                ?? throw new InvalidOperationException($"Output '{name}': Grasshopper cannot convert {item.GetType().Name}.");
            if (item is IImmutable or Rhino.Geometry.Sphere or Rhino.Geometry.Cylinder or Rhino.Geometry.Ellipse
                or Rhino.Geometry.Surface or string)
                OriginalValues.AddOrUpdate(goo, item);
            return goo;
        }
    }

    // Declared sockets always come first. Verify the label before applying
    // conversion rules in case an old definition has a different port order.
    private static string? SocketType(Script? script, int index, string name)
    {
        if (script?.DeclaredInputs is not { Count: > 0 } ports) return null;
        return index < ports.Count && ports[index].Id == name ? ports[index].Type : null;
    }

    private static object ReadData(GH_Structure<IGH_Goo> data)
    {
        var value = ReadSocket(data, "data", null, false);
        return value is InvalidInput bad ? throw new InvalidOperationException(bad.Message) : value;
    }

    private static object ReadSocket(GH_Structure<IGH_Goo> data, string name, string? type, bool treeAccess)
    {
        // A declaration can prevent the conventional {0} collapse, but must
        // never flatten non-default addresses or discard empty branches.
        bool asTree = treeAccess || type == "Tree" || data.PathCount != 1 || data.Paths[0].Indices is not [0];
        var branches = asTree ? new KeyValuePair<string, object[]>[data.PathCount] : null;
        bool preserveText = type == "Text";
        for (int b = 0; b < data.PathCount; b++)
        {
            var items = data.Branches[b];
            var path = data.Paths[b];
            if (!asTree && type != "List" && items.Count == 1)
                return Unwrap(items[0], preserveText) ?? NullItem(name, path, 0);

            var values = new object[items.Count];
            for (int i = 0; i < values.Length; i++)
            {
                var item = Unwrap(items[i], preserveText);
                if (item == null) return NullItem(name, path, i);
                values[i] = item;
            }
            if (branches == null) return values;
            branches[b] = KeyValuePair.Create(string.Join(";", path.Indices), values);
        }
        return new Tree(branches!);

        // Report the first malformed item only when the expression uses this socket.
        static InvalidInput NullItem(string name, GH_Path path, int index) =>
            new($"Input '{name}'{path}[{index}] is null. Remove null items before running SLG.");
    }

    // GH converts analytic shapes and surfaces to curves/Breps and text to GH_String.
    // Preserve their exact SLG values on direct wires, while leaving ordinary GH
    // components and their native casts untouched. The keys do not retain old solves.
    private static readonly ConditionalWeakTable<IGH_Goo, object> OriginalValues = new();

    private static object? Unwrap(IGH_Goo? goo, bool preserveText) => goo switch
    {
        GH_Number n when goo.GetType() == typeof(GH_Number) => n.Value,
        GH_Integer i when goo.GetType() == typeof(GH_Integer) => (double)i.Value,
        GH_Point p when goo.GetType() == typeof(GH_Point) && !p.IsReferencedGeometry => p.Value,
        GH_Vector v when goo.GetType() == typeof(GH_Vector) => v.Value,
        _ => UnwrapOther(goo, preserveText)
    };

    private static object? UnwrapOther(IGH_Goo? goo, bool preserveText) =>
        goo != null && OriginalValues.TryGetValue(goo, out var original) ? original : goo?.ScriptVariable() switch
    {
        IConvertible number when number is int or long or float or decimal or short or byte =>
            number.ToDouble(CultureInfo.InvariantCulture),
        string s when !preserveText && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
            && double.IsFinite(n) => n,
        var value => value
    };

    public override void CreateAttributes()
    {
        var panel = new BlockAttributes(this);
        m_attributes = panel;
        panel.LinkSockets();
    }

    protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
    {
        base.AppendAdditionalComponentMenuItems(menu);
        Menu_AppendItem(menu, "Edit SLG…", (_, _) => Edit());
        AppendPortMenu(menu);
        var tools = new ToolStripMenuItem("SLG tools");
        menu.Items.Add(tools);
        AppendTools(tools.DropDown);
    }

    private void AppendTools(ToolStripDropDown menu)
    {
        AppendUtilities(menu);
        Menu_AppendItem(menu, "Show solve time", (_, _) =>
        {
            showPerformance = !showPerformance;
            if (showPerformance) ExpireSolution(true);
            else { performanceCaption = null; OnDisplayExpired(true); }
        }, true, showPerformance);
        Menu_AppendItem(menu, "Wireframe in panel", (_, _) => ToggleGeometry(), true, showGeometry);
        Menu_AppendItem(menu, "SLG reference…", (_, _) => LanguageReference.ShowFor(Grasshopper.Instances.ActiveCanvas));
        Menu_AppendItem(menu, "Fit panel to code", (_, _) =>
        {
            RecordUndoEvent("Fit SLG panel");
            codeWidth = codeHeight = 0;
            compact = false;
            Attributes.ExpireLayout();
            OnDisplayExpired(true);
        });
    }

    private string[] EditorNames() => DataInputs.Select(p => p.NickName)
        .Concat(compiled?.ModuleExports.AsEnumerable() ?? []).ToArray();

    private BlockEditor NewEditor(bool inlineMode) => new(source, Plan, EditorNames(), EditorTypes(), module,
        DataInputs.Select(p => p.NickName).ToArray(), Params.Output.Select(p => legacy ? "R" : p.NickName).ToArray(), inlineMode)
        { CurrentModule = () => module };

    private BlockEditor CreateEditor()
    {
        var editor = NewEditor(false);
        // Runtime errors come from the last solve, not a speculative evaluation
        // of a draft. Remove the old diagnostic as soon as the text changes.
        if (RuntimeMessages(GH_RuntimeMessageLevel.Error).FirstOrDefault() is { } message)
            editor.ReportSavedError(message);
        return editor;
    }

    private void Edit()
    {
        if (inline != null) { inline.FocusCode(); return; }
        using var editor = CreateEditor();
        if (interrupted is { } recovery && recovery.Original == source)
        {
            var title = PanelSyntax.DisplayLines(source);
            int end = title.IndexOf('\n');
            editor.RestoreDraft((end >= 0 && PanelSyntax.IsTitle(title.AsSpan(0, end)) ? title[..(end + 1)] : "") + recovery.Draft);
        }
        interrupted = null;
        if (editor.ShowDialog(Grasshopper.Instances.ActiveCanvas) == DialogResult.OK)
            ApplySource(editor.Source);
    }

    // Unsaved, document-local recovery only. Never serialize an unrun draft.
    private sealed record InterruptedDraft(string Original, string Draft);
    private InterruptedDraft? interrupted;
    private Action? positionEditor;
    private BlockEditor? inline;

    private void EditInline(GH_Canvas canvas, PointF click) => OpenInline(canvas, click);
    private void EditFromKeyboard(GH_Canvas canvas) => OpenInline(canvas, null);

    private void OpenInline(GH_Canvas canvas, PointF? click)
    {
        if (canvas.Controls.OfType<SocketInspector>().FirstOrDefault(i => !i.IsClosed) is { } socket &&
            !socket.DismissFromOutside())
        {
            socket.FocusFirst();
            return;
        }
        if (canvas.Controls.OfType<BlockEditor>().FirstOrDefault() is { } open)
        {
            open.FocusCode();
            return;
        }
        var editor = NewEditor(true);
        editor.TopLevel = false;
        editor.FormBorderStyle = FormBorderStyle.None;
        editor.MinimumSize = Size.Empty;
        editor.AutoScaleMode = AutoScaleMode.None;
        editor.PrepareInline();
        inline = editor;
        var document = canvas.Document;
        void Position()
        {
            var attributes = (BlockAttributes)Attributes;
            attributes.ConfigureGrid(editor);
            var box = attributes.CodeBounds;
            Point Project(PointF p) => Point.Round(canvas.Viewport.ProjectPoint(p));
            var corner = Project(box.Location);
            var end = Project(new PointF(box.Right, box.Bottom));
            var topLeft = Project(attributes.Bounds.Location);
            editor.CanvasHeader = Rectangle.FromLTRB(topLeft.X, topLeft.Y,
                Project(new PointF(attributes.Bounds.Right, attributes.Bounds.Top)).X, corner.Y);
            editor.AnchorToCode(Rectangle.FromLTRB(corner.X, corner.Y, end.X, end.Y),
                canvas.Viewport.Zoom);
        }
        void Reposition(object? sender, EventArgs e) => Position();
        void Changed(GH_Canvas sender, GH_CanvasDocumentChangedEventArgs e) => InterruptEditor();
        var outside = new CanvasClicks(canvas, this, editor);
        editor.Disposed += (_, _) =>
        {
            outside.ReleaseHandle();
            ((BlockAttributes)Attributes).HoverAction = -1;
            inline = null;
            positionEditor = null;
            canvas.DocumentChanged -= Changed;
            canvas.Resize -= Reposition;
            canvas.ViewportChanged -= Reposition;
            canvas.Invalidate();
        };
        editor.Finish = apply =>
        {
            if (apply && (source != editor.OriginalSource || document != OnPingDocument()))
                throw new InvalidOperationException("Block changed. Copy the draft, cancel and reopen.");
            if (apply)
            {
                ApplySource(editor.FullSource);
                ((BlockAttributes)Attributes).CommitDraftSize();
            }
            editor.Dispose();
            canvas.Focus();
        };
        positionEditor = Position;
        canvas.Controls.Add(editor);
        canvas.DocumentChanged += Changed;
        canvas.Resize += Reposition;
        canvas.ViewportChanged += Reposition;
        Position();
        canvas.Invalidate();
        editor.Show();
        editor.BringToFront();
        if (interrupted is { } recovery && recovery.Original == source)
            editor.RestoreDraft(recovery.Draft);
        interrupted = null;
        if (!editor.Dirty && RuntimeMessages(GH_RuntimeMessageLevel.Error).FirstOrDefault() is { } message)
            editor.ReportSavedError(message);
        // A click always wins over a previous diagnostic. F2 has no location,
        // so put the problem in view even in a collapsed or short panel.
        if (click is PointF point) editor.PlaceCaret(((BlockAttributes)Attributes).Local(point));
        else if (editor.Marker >= 0) editor.JumpToDiagnostic();
        else editor.PlaceCaret(new PointF(30, 0));
    }
}
