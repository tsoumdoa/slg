using System.Drawing.Drawing2D;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;

namespace Slg;

public sealed partial class BlockComponent
{
    private readonly record struct SocketTarget(bool Input, int Index, bool Existing);

    private void EditPort(GH_Canvas canvas, bool input, IGH_Param? port, int index = -1) =>
        OpenInspector(canvas, input, port, index);

    private void RenameLabel(GH_Canvas canvas, bool input, IGH_Param port) => OpenInspector(canvas, input, port);

    private SocketInspector? OpenInspector(GH_Canvas? canvas, bool input, IGH_Param? port, int index = -1, bool removing = false)
    {
        if (canvas == null || !PortsAvailable) return null;
        var ports = input ? Params.Input : Params.Output;
        if (port != null && (!ports.Contains(port) || input && port == Params.Input[^1])) return null;
        // One inspector per canvas. Typing in the open one is never thrown away.
        if (canvas.Controls.OfType<SocketInspector>().FirstOrDefault(i => !i.IsClosed) is { } open &&
            !open.DismissFromOutside())
        {
            open.FocusFirst();
            return open;
        }

        string original = port?.NickName ?? "", baseline = source;
        var document = OnPingDocument();
        string side = input ? "input" : "output";
        var initial = new SocketDraft(original, input && port != null ? DeclaredGuard(original) : null,
            input && treeInputs.Contains(original));

        bool Current() => PortsAvailable && OnPingDocument() == document && source == baseline &&
            (port == null || port.NickName == original && (input ? Params.Input : Params.Output).Contains(port));
        void Require()
        {
            if (!Current()) throw new InvalidOperationException("The block changed. Reopen the socket.");
            if (document?.SolutionState == GH_ProcessStep.Process)
                throw new InvalidOperationException("Grasshopper is still solving. Try again when it finishes.");
        }

        var inspector = new SocketInspector(initial, input, port == null, canvas.DeviceDpi / 96f,
            canEdit: port == null || !IsUnused(port),
            canRemove: input || Params.Output.Count > 1 || original != "R",
            removeBlocked: port != null && (HasData(port) || port.HasProxySources || port.Recipients.Count > 0)
                ? "Disconnect its wires and clear stored data first." : null,
            removing: removing)
        {
            CheckName = name => CheckSocketName(input, name),
            Commit = draft =>
            {
                Require();
                if (port == null) AddSocket(input, index, draft);
                else if (input) UpdateInput(original, draft, initial);
                else ChangePort(false, original, draft.Name);
            },
            Delete = () => { Require(); ChangePort(input, original, null); }
        };

        bool armed = false;
        var placed = Rectangle.Empty;
        void Place(object? sender, EventArgs e)
        {
            if (inspector.IsClosed || !Current()) return;
            inspector.FitHeight(canvas.ClientSize.Height - 12 * canvas.DeviceDpi / 96);
            placed = Project(canvas, InspectorAnchor(input, port, index));
            // Keep the picker under the pointer when it expands near a canvas edge.
            if (sender == inspector && inspector.Parent == canvas)
            {
                int edge = 6 * canvas.DeviceDpi / 96;
                inspector.Top = Math.Clamp(inspector.Top, edge, Math.Max(edge, canvas.ClientSize.Height - inspector.Height - edge));
                return;
            }
            PlaceInspector(canvas, inspector, input, placed, Project(canvas, Attributes.Bounds));
        }
        void Changed(GH_Canvas sender, GH_CanvasDocumentChangedEventArgs e) => inspector.Close();
        // Skip the click that opened this. Grasshopper raises it after dispatching to the block.
        void Outside(object? sender, MouseEventArgs e) { if (armed) inspector.DismissFromOutside(); }
        void Overlay(GH_Canvas sender)
        {
            // Undo, delete, lock and code edits all repaint, as does dragging the block.
            // Close or move after painting: changing child windows mid-paint is not safe.
            if (Current())
            {
                var row = Project(canvas, InspectorAnchor(input, port, index));
                DrawInspectorLink(sender, inspector, row, port == null);
                if (row != placed) canvas.BeginInvoke(() => Place(null, EventArgs.Empty));
            }
            else if (!inspector.IsClosed) canvas.BeginInvoke(inspector.Close);
        }
        inspector.Closed = () =>
        {
            canvas.DocumentChanged -= Changed;
            canvas.ViewportChanged -= Place;
            canvas.Resize -= Place;
            canvas.MouseDown -= Outside;
            canvas.CanvasPostPaintOverlay -= Overlay;
            if (!canvas.IsDisposed) canvas.Invalidate();
        };
        inspector.SizeChanged += Place;
        canvas.DocumentChanged += Changed;
        canvas.ViewportChanged += Place;
        canvas.Resize += Place;
        canvas.MouseDown += Outside;
        canvas.CanvasPostPaintOverlay += Overlay;
        Place(null, EventArgs.Empty);
        canvas.Controls.Add(inspector);
        inspector.BringToFront();
        void Arm() { armed = true; inspector.FocusFirst(); }
        if (canvas.IsHandleCreated) canvas.BeginInvoke(Arm); else Arm();
        canvas.Invalidate();
        return inspector;
    }

    private string? DeclaredGuard(string name)
    {
        try
        {
            string? type = Script.Compile(source).DeclaredInputs.FirstOrDefault(p => p.Id == name)?.Type;
            return type == "Geo" ? "Geometry" : type;
        }
        catch (FormatException) { return null; } // An invalid saved script reports itself when applied.
    }

    private string? CheckSocketName(bool input, string name)
    {
        if (name.Length == 0) return "Enter a name.";
        if (char.IsAsciiDigit(name[0]) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            return "Use letters, digits and _, not starting with a digit.";
        if (input && name is "lib" or "if") return $"'{name}' is reserved. Choose another name.";
        return (input ? DataInputs : Params.Output).Any(p => p.NickName == name)
            ? $"There is already an {(input ? "input" : "output")} named {name}." : null;
    }

    private void AddSocket(bool input, int index, SocketDraft draft)
    {
        string value = input ? draft.Guard ?? "0" : draft.Expression;
        ChangeSocket(input, null, draft.Name, value, index < 0 ? null : index, draft.Tree);
    }

    // Name, type and tree access are one edit to the user: one source change, one undo step.
    private void UpdateInput(string name, SocketDraft draft, SocketDraft initial)
    {
        if (draft.Name == name && draft.Guard == initial.Guard)
        {
            if (draft.Tree != initial.Tree) ToggleTreeInput(name);
            return;
        }
        RequireSocketEdit();
        var current = Plan(Script.Compile(source, module));
        RequireSocketOrder(true, current.Inputs);
        int slot = Array.IndexOf(current.Inputs, name);
        if (slot < 0) throw new InvalidOperationException($"The input '{name}' is unused. Restore it in the code first.");
        string edited = source;
        var expected = current.Inputs.ToArray();
        if (draft.Name != name)
        {
            edited = PortEditing.Change(edited, true, name, draft.Name, module: module, index: slot, inputs: current.Inputs);
            expected[slot] = draft.Name;
        }
        if (draft.Guard != initial.Guard)
            edited = PortEditing.SetGuard(edited, draft.Name, draft.Guard, expected, module);
        var next = Plan(Script.Compile(edited, module));
        if (!next.Inputs.SequenceEqual(expected) || !next.Outputs.SequenceEqual(current.Outputs) || next.OutputMoves != null ||
            (draft.Name == name ? next.InputMoves != null
                : next.InputMoves is not { Count: 1 } moves || moves.GetValueOrDefault(name)?.Id != draft.Name))
            throw new InvalidOperationException("This would also change other sockets. Edit the input declaration in code.");
        ApplySocketSource(edited, draft.Name, draft.Tree);
    }

    // Socket geometry in canvas coordinates: the label, or the gap where a new socket goes.
    private RectangleF InspectorAnchor(bool input, IGH_Param? port, int index)
    {
        if (port != null) return port.Attributes.Bounds;
        var ports = input ? Params.Input : Params.Output;
        int count = input ? ports.Count - 1 : ports.Count;
        if (index < 0 || index > count) index = count;
        bool after = index == ports.Count;
        var row = ports[after ? index - 1 : index].Attributes.Bounds;
        return new RectangleF(row.Left, after ? row.Bottom : row.Top, row.Width, 0);
    }

    private static Rectangle Project(GH_Canvas canvas, RectangleF box)
    {
        var a = Point.Round(canvas.Viewport.ProjectPoint(box.Location));
        var b = Point.Round(canvas.Viewport.ProjectPoint(new PointF(box.Right, box.Bottom)));
        return Rectangle.FromLTRB(a.X, a.Y, b.X, b.Y);
    }

    // Beside the socket first, then below, above or across the block, so the code stays readable.
    private static void PlaceInspector(GH_Canvas canvas, SocketInspector inspector, bool input, Rectangle row, Rectangle block)
    {
        int S(int n) => n * canvas.DeviceDpi / 96;
        int w = inspector.Width, h = inspector.Height, gap = S(10), edge = S(6);
        int right = Math.Max(edge, canvas.ClientSize.Width - w - edge), bottom = Math.Max(edge, canvas.ClientSize.Height - h - edge);
        int X(int x) => Math.Clamp(x, edge, right);
        int Y(int y) => Math.Clamp(y, edge, bottom);
        int before = Math.Min(row.Left, block.Left) - gap - w, after = Math.Max(row.Right, block.Right) + gap;
        int level = Y(row.Top + row.Height / 2 - S(14)), along = X(input ? row.Left : row.Right - w);
        Point[] spots = [new(input ? before : after, level), new(along, block.Bottom + S(10)),
            new(along, block.Top - S(10) - h), new(input ? after : before, level)];
        int fit = Array.FindIndex(spots, p => p.X == X(p.X) && p.Y == Y(p.Y));
        // A canvas this small has no clear spot. Stay on the socket's side.
        inspector.Location = fit >= 0 ? spots[fit] : new Point(X(spots[0].X), level);
    }

    private static void DrawInspectorLink(GH_Canvas canvas, SocketInspector inspector, Rectangle row, bool gap)
    {
        if (inspector.IsClosed || canvas.Graphics is not { } g) return;
        var state = g.Save();
        try
        {
            g.ResetTransform();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(InspectorInk.Sage, 1.5f * canvas.DeviceDpi / 96);
            if (gap) g.DrawLine(pen, row.Left, row.Top, row.Right, row.Top);
            else g.DrawRectangle(pen, row);
            int y = row.Top + row.Height / 2;
            var box = inspector.Bounds;
            if (y < box.Top || y > box.Bottom) return;
            if (box.Right < row.Left) g.DrawLine(pen, box.Right, y, row.Left, y);
            else if (box.Left > row.Right) g.DrawLine(pen, row.Right, y, box.Left, y);
        }
        finally { g.Restore(state); }
    }
}
