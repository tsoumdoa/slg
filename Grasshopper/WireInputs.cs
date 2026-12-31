using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Grasshopper.GUI.Canvas;
using Grasshopper.GUI.Canvas.Interaction;
using Grasshopper.Kernel;

namespace Slg;

public sealed partial class BlockComponent
{
    private sealed record InputWire(IGH_Param Input, IGH_Param Source);

    private string WireName(IGH_Param port)
    {
        string label = string.IsNullOrWhiteSpace(port.NickName) ? port.Name : port.NickName;
        string stem = Regex.Replace(label.Trim(), @"[^a-zA-Z0-9_]+", "_");
        if (stem.Trim('_').Length == 0) stem = "input";
        if (char.IsAsciiDigit(stem[0])) stem = "_" + stem;

        // A name can shadow a local, a lib export or even a call in the script.
        var used = new HashSet<string>(["lib", "if", "true", "false", "and", "or", "not", "in", "out", "from"]);
        used.UnionWith(DataInputs.Select(p => p.NickName));
        used.UnionWith(Script.Compile(source, module).ModuleExports);
        foreach (Match token in PanelSyntax.Tokens.Matches(source)) used.Add(token.Value);
        string name = stem;
        for (int i = 2; used.Contains(name); i++) name = $"{stem}_{i}";
        return name;
    }

    private void AddWireInput(GH_Canvas canvas, IGH_Param port)
    {
        string name = WireName(port);
        string? guard = new WireHints().Guard(port);
        var input = NewSocket(name, true);
        input.Attributes = new SocketLabel(input, (BlockAttributes)Attributes, this, true);
        if (!canvas.Validator.CanCreateWire(port, input)) return;
        ChangeSocket(true, null, name, guard ?? "0", null, wire: new(input, port));
    }

    private sealed partial class BlockAttributes
    {
        // Keep the release target inside the header, clear of GH's normal input grips.
        private RectangleF WireTarget => new(Bounds.Left + 4, Bounds.Top + 2, 48, Header - 4);
        private static readonly ConditionalWeakTable<GH_WireInteraction, WireDrag> Drags = new();

        private void DrawWireTarget(GH_Canvas canvas, Graphics g, CanvasInk ink)
        {
            if (!CanEditPorts || canvas.ActiveInteraction is not GH_WireInteraction { IsActive: true } wire ||
                Control.ModifierKeys.HasFlag(Keys.Control) || canvas.Document == null) return;
            var drag = Drags.GetValue(wire, static w => new(w));
            if (drag.Source == null || drag.Source.Attributes.GetTopLevel.DocObject == owner) return;

            var box = WireTarget;
            var point = canvas.CursorCanvasPosition;
            bool hot = box.Contains(point) && drag.Arm(this, point);
            g.FillRectangle(hot ? ink.Syntax[2] : ink.Selection, box);
            g.DrawString("+ Input", ink.Bold, hot ? ink.Paper : ink.Syntax[2], box, ink.Center);
        }

        // GH owns mouse dispatch during a wire drag. Resolve the starting grip once
        // from the public interaction coordinates, and listen only while over + Input.
        private sealed class WireDrag(GH_WireInteraction wire)
        {
            private readonly GH_Canvas canvas = wire.Canvas;
            private readonly GH_Document doc = wire.Canvas.Document;
            internal readonly IGH_Param? Source = wire.Canvas.Document.RelevantObjectAtPoint(wire.CanvasPointDown)
                is { ObjectType: GH_ObjectSpecies.grip_out } start ? start.Parameter : null;
            private BlockAttributes? target;
            private MouseEventHandler? release;

            private bool FreeAt(BlockAttributes panel, PointF point) =>
                panel.WireTarget.Contains(point) && panel.CanEditPorts && canvas.Document == doc &&
                !canvas.Controls.OfType<SocketInspector>().Any(i => !i.IsClosed) &&
                doc.FindAttribute(point, true) == panel && doc.FindAttributeByGrip(point, false, true, false, 20) == null;

            internal bool Arm(BlockAttributes panel, PointF point)
            {
                if (!FreeAt(panel, point)) return false;
                if (target == panel) return true;
                Detach();
                target = panel;
                // GH handles MouseUp first, clearing ActiveInteraction and repainting.
                // The current MouseUp invocation still has this panel in its delegate.
                release = (_, e) => Release(panel, e);
                canvas.MouseUp += release;
                canvas.KeyDown += Key;
                canvas.CanvasPostPaintOverlay += Check;
                canvas.DocumentChanged += Changed;
                return true;
            }

            private void Key(object? sender, KeyEventArgs e)
            {
                if (e.KeyCode is Keys.Cancel or Keys.Escape) Detach();
            }

            private void Changed(GH_Canvas sender, GH_CanvasDocumentChangedEventArgs e) => Detach();
            private void Check(GH_Canvas sender)
            {
                if (canvas.ActiveInteraction != wire || target == null || !target.WireTarget.Contains(canvas.CursorCanvasPosition))
                    Detach();
            }

            private void Detach()
            {
                if (target == null) return;
                canvas.MouseUp -= release;
                canvas.KeyDown -= Key;
                canvas.CanvasPostPaintOverlay -= Check;
                canvas.DocumentChanged -= Changed;
                target = null;
                release = null;
            }

            private void Release(BlockAttributes panel, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                Detach();
                if (canvas.ActiveInteraction != null || Control.ModifierKeys.HasFlag(Keys.Control) ||
                    doc.SolutionState == GH_ProcessStep.Process || Source == null || doc.FindParameter(Source.InstanceGuid) != Source ||
                    !FreeAt(panel, canvas.Viewport.UnprojectPoint(e.Location))) return;
                var block = (BlockComponent)panel.Owner;
                block.TryMenuAction(() => block.AddWireInput(canvas, Source));
            }
        }
    }
}
