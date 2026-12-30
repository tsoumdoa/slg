using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Attributes;

namespace Slg;

public sealed partial class BlockComponent
{
    private bool PortsAvailable => !legacy && !Locked && inline == null && interrupted?.Original != source;

    private sealed partial class BlockAttributes
    {
        private const float Lane = 15, ActionZoom = 1.15f;
        private bool CanEditPorts => owner.PortsAvailable && !owner.compact && scrub == null;
        private SocketTarget? hoveredSocket;
        private float lastZoom;

        private int ActionCount(bool input)
        {
            var ports = input ? owner.Params.Input : owner.Params.Output;
            int n = ports.Count - (input ? 1 : 0);
            while (n > 0 && owner.IsUnused(ports[n - 1])) n--;
            return n;
        }

        private PointF SocketCenter(bool input, int index, bool existing)
        {
            var ports = input ? owner.Params.Input : owner.Params.Output;
            var rect = ports[Math.Min(index, ports.Count - 1)].Attributes.Bounds;
            float y = existing ? rect.Top + rect.Height / 2 : index == ports.Count ? rect.Bottom : rect.Top;
            return new(input ? m_innerBounds.Left - 9 : m_innerBounds.Right + 9,
                Math.Clamp(y, Bounds.Top + Header + 6, Bounds.Bottom - 7));
        }

        // Only the nearest insertion gap or label gets a control. The label
        // itself and the outer grip stay available to Grasshopper for wiring.
        private SocketTarget? NearestSocket(PointF point, float zoom)
        {
            if (zoom < ActionZoom || !Bounds.Contains(point) || !CanEditPorts ||
                point.Y < Bounds.Top + Header || point.Y > m_innerBounds.Bottom + 6 ||
                point.X >= m_innerBounds.Left && point.X <= m_innerBounds.Right) return null;
            bool input = point.X < m_innerBounds.Left;
            if (input ? point.X < Bounds.Left + 7 : point.X > Bounds.Right - 7) return null;
            int total = input ? owner.Params.Input.Count - 1 : owner.Params.Output.Count;
            int count = ActionCount(input);
            float best = float.MaxValue;
            SocketTarget? nearest = null;
            for (int i = 0; i <= total; i++)
            {
                if (i <= count) Consider(i, false);
                if (i < total) Consider(i, true);
            }
            return nearest;

            void Consider(int i, bool existing)
            {
                float distance = Math.Abs(point.Y - SocketCenter(input, i, existing).Y);
                if (distance >= best) return;
                best = distance;
                nearest = new(input, i, existing);
            }
        }

        private SocketTarget? SocketHit(PointF point, float zoom = -1)
        {
            if (NearestSocket(point, zoom < 0 ? lastZoom : zoom) is not { } target) return null;
            var center = SocketCenter(target.Input, target.Index, target.Existing);
            return Math.Abs(point.X - center.X) <= 7 && Math.Abs(point.Y - center.Y) <= 7 ? target : null;
        }

        public override bool InvalidateCanvas(GH_Canvas canvas, GH_CanvasMouseEvent e)
        {
            var next = e.Button == MouseButtons.None ? NearestSocket(e.CanvasLocation, canvas.Viewport.Zoom) : null;
            if (hoveredSocket == next) return false;
            hoveredSocket = next;
            return true;
        }

        private void DrawSocketActions(GH_Canvas canvas, Graphics g, CanvasInk ink)
        {
            lastZoom = canvas.Viewport.Zoom;
            // GH stops its invalidation walk at the first changed attribute.
            // Reconcile the last hotspot on repaint, including after a pan.
            if (canvas.Visible && hoveredSocket != null)
                hoveredSocket = NearestSocket(canvas.CursorCanvasPosition, lastZoom);
            if (lastZoom < ActionZoom || !CanEditPorts || hoveredSocket is not { } target) return;
            var ports = target.Input ? owner.Params.Input : owner.Params.Output;
            int total = ports.Count - (target.Input ? 1 : 0);
            if (target.Existing ? target.Index >= total : target.Index > ActionCount(target.Input)) return;
            var p = SocketCenter(target.Input, target.Index, target.Existing);
            if (target.Existing)
            {
                g.FillEllipse(ink.Selection, p.X - 6, p.Y - 6, 12, 12);
                for (int i = -1; i <= 1; i++)
                    g.FillEllipse(ink.Syntax[2], p.X + i * 3 - .9f, p.Y - .9f, 1.8f, 1.8f);
                return;
            }
            float end = target.Input ? Bounds.Left + 7 : Bounds.Right - 7;
            g.DrawLine(ink.Plus, end, p.Y, p.X, p.Y);
            g.FillEllipse(ink.Syntax[2], p.X - 5.5f, p.Y - 5.5f, 11, 11);
            g.DrawLine(ink.Cross, p.X - 3, p.Y, p.X + 3, p.Y);
            g.DrawLine(ink.Cross, p.X, p.Y - 3, p.X, p.Y + 3);
        }

        private bool EditLabel(GH_Canvas canvas, PointF point)
        {
            if (!CanEditPorts || m_innerBounds.Contains(point)) return false;
            foreach (bool input in new[] { true, false })
            foreach (var port in input ? owner.DataInputs : owner.Params.Output)
            {
                if (!port.Attributes.Bounds.Contains(point)) continue;
                owner.RenameLabel(canvas, input, port);
                return true;
            }
            return false;
        }
    }

    // GH can dispatch to a linked parameter directly instead of its parent.
    private sealed class SocketLabel(IGH_Param port, BlockAttributes parent, BlockComponent block, bool input)
        : GH_LinkedParamAttributes(port, parent)
    {
        private bool Editable => block.PortsAvailable && Owner != block.Params.Input[^1];

        public override GH_ObjectResponse RespondToMouseDoubleClick(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (!block.PortsAvailable || e.Button != MouseButtons.Left)
                return base.RespondToMouseDoubleClick(sender, e);
            if (Editable) block.EditPort(sender, input, Owner);
            return GH_ObjectResponse.Handled;
        }

        public override GH_ObjectResponse RespondToMouseUp(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            // Shift keeps Grasshopper's own parameter menu one gesture away.
            if (e.Button != MouseButtons.Right || !Editable || Control.ModifierKeys.HasFlag(Keys.Shift))
                return base.RespondToMouseUp(sender, e);
            block.EditPort(sender, input, Owner);
            return GH_ObjectResponse.Handled;
        }

        public override void SetupTooltip(PointF point, GH_TooltipDisplayEventArgs e)
        {
            base.SetupTooltip(point, e);
            if (Editable)
                e.Text += "\nDouble-click or right-click to edit. Shift+right-click for the Grasshopper menu.";
        }
    }

    // Reachable from the block's native menu at any zoom, without the edge buttons.
    private void AppendPortMenu(ToolStripDropDown menu)
    {
        var sockets = new ToolStripMenuItem("Sockets") { Enabled = PortsAvailable };
        foreach (bool input in new[] { true, false })
        {
            string side = input ? "input" : "output";
            if (!input) sockets.DropDownItems.Add(new ToolStripSeparator());
            void Add(string label, IGH_Param? port) => sockets.DropDownItems.Add(label, null,
                (_, _) => EditPort(Grasshopper.Instances.ActiveCanvas, input, port));
            Add($"Add {side}…", null);
            foreach (var port in input ? DataInputs : Params.Output)
                Add($"Edit {side} · {port.NickName.Replace("&", "&&")}…", port);
        }
        if (!legacy && DataInputs.Any())
        {
            var access = new ToolStripMenuItem("Tree access") { ToolTipText = "Keep even a single item at {0} as a tree." };
            foreach (var input in DataInputs)
            {
                string name = input.NickName;
                access.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => ToggleTreeInput(name))
                    { Checked = treeInputs.Contains(name) });
            }
            sockets.DropDownItems.Add(access);
        }
        menu.Items.Add(sockets);
    }
}
