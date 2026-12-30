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
        private const float Lane = 12, ActionZoom = 1.35f;
        private bool CanEditPorts => owner.PortsAvailable && !owner.compact && scrub == null;
        private float lastZoom;
        private int ActionCount(bool input)
        {
            var ports = input ? owner.Params.Input : owner.Params.Output;
            int n = ports.Count - (input ? 1 : 0);
            while (n > 0 && owner.IsUnused(ports[n - 1])) n--;
            return n;
        }

        private PointF SocketCenter(bool input, int index, bool remove)
        {
            var ports = input ? owner.Params.Input : owner.Params.Output;
            var rect = ports[Math.Min(index, ports.Count - 1)].Attributes.Bounds;
            float y = remove ? rect.Top + rect.Height / 2 : index == ports.Count ? rect.Bottom : rect.Top;
            return new(input ? m_innerBounds.Left - 8 : m_innerBounds.Right + 8,
                Math.Clamp(y, Bounds.Top + Header + 4, Bounds.Bottom - 5));
        }

        private bool Removable(bool input, int index) => input || owner.Params.Output.Count != 1 ||
            owner.Params.Output[index].NickName != "R";

        private SocketTarget? SocketHit(PointF point, float zoom = -1)
        {
            if (!CanEditPorts || (zoom < 0 ? lastZoom : zoom) < ActionZoom) return null;
            bool input = point.X < m_innerBounds.Left;
            if (Math.Abs(point.X - (input ? m_innerBounds.Left - 8 : m_innerBounds.Right + 8)) > 4.5f) return null;
            int count = ActionCount(input);
            int total = input ? owner.Params.Input.Count - 1 : owner.Params.Output.Count;
            for (int i = 0; i <= total; i++)
            {
                if (i <= count && Math.Abs(point.Y - SocketCenter(input, i, false).Y) <= 4.5f)
                    return new(input, i, false);
                if (i < total && Removable(input, i) && Math.Abs(point.Y - SocketCenter(input, i, true).Y) <= 4.5f)
                    return new(input, i, true);
            }
            return null;
        }

        private void DrawSocketActions(GH_Canvas canvas, Graphics g, CanvasInk ink)
        {
            lastZoom = canvas.Viewport.Zoom;
            if (lastZoom < ActionZoom || owner.compact || owner.legacy || owner.Locked) return;
            Draw(true);
            Draw(false);
            void Draw(bool input)
            {
                int count = ActionCount(input);
                int total = input ? owner.Params.Input.Count - 1 : owner.Params.Output.Count;
                for (int i = 0; i <= total; i++)
                {
                    if (i <= count)
                    {
                        var p = SocketCenter(input, i, false);
                        g.FillEllipse(ink.Selection, p.X - 4, p.Y - 4, 8, 8);
                        g.DrawLine(ink.Plus, p.X - 2.2f, p.Y, p.X + 2.2f, p.Y);
                        g.DrawLine(ink.Plus, p.X, p.Y - 2.2f, p.X, p.Y + 2.2f);
                    }
                    if (i < total && Removable(input, i))
                    {
                        var p = SocketCenter(input, i, true);
                        g.DrawLine(ink.Minus, p.X - 2, p.Y, p.X + 2, p.Y);
                    }
                }
            }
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
        public override GH_ObjectResponse RespondToMouseDoubleClick(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (!block.PortsAvailable || e.Button != MouseButtons.Left)
                return base.RespondToMouseDoubleClick(sender, e);
            if (Owner != block.Params.Input[^1]) block.RenameLabel(sender, input, Owner);
            return GH_ObjectResponse.Handled;
        }

        public override GH_ObjectResponse RespondToMouseUp(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (e.Button != MouseButtons.Right || !block.PortsAvailable || Owner == block.Params.Input[^1])
                return base.RespondToMouseUp(sender, e);
            var menu = new ContextMenuStrip();
            block.AppendSocketItems(menu, sender, input, Owner);
            menu.Items.Add(new ToolStripSeparator());
            Owner.AppendMenuItems(menu);
            menu.Closed += (_, _) => menu.Dispose();
            menu.Show(sender, e.ControlLocation);
            return GH_ObjectResponse.Handled;
        }

        public override void SetupTooltip(PointF point, GH_TooltipDisplayEventArgs e)
        {
            base.SetupTooltip(point, e);
            if (block.PortsAvailable && Owner != block.Params.Input[^1])
                e.Text += input ? "\nDouble-click to rename. Right-click for type guard and tree access." : "\nDouble-click to rename.";
        }
    }

    private void AppendPortMenu(ToolStripDropDown menu)
    {
        var sockets = new ToolStripMenuItem("Inputs and outputs") { Enabled = PortsAvailable };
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
        menu.Items.Add(sockets);
    }

    private void EditPort(GH_Canvas canvas, bool input, IGH_Param? port, int index = -1)
    {
        if (!PortsAvailable || canvas == null) return;
        string? original = port?.NickName;
        var doc = OnPingDocument();
        var baseline = source;
        using var prompt = new SocketPrompt(input, original, (name, value) =>
        {
            if (!PortsAvailable || OnPingDocument() != doc || source != baseline ||
                port != null && (port.NickName != original || !(input ? Params.Input : Params.Output).Contains(port)))
                throw new InvalidOperationException("The block changed. Reopen the socket editor.");
            if (index >= 0 && name != null) InsertPort(input, index, name, value);
            else ChangePort(input, original, name, value);
        });
        prompt.ShowDialog(canvas);
    }

    private sealed class SocketPrompt : Form
    {
        internal SocketPrompt(bool input, string? original, Action<string?, string> apply)
        {
            bool adding = original == null;
            string action = adding ? "Add" : "Rename";
            Text = action + (input ? " input" : " output");
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            BackColor = Color.FromArgb(37, 36, 33);
            ForeColor = PanelSyntax.Colors[0];
            var green = PanelSyntax.Colors[2];
            int y = adding ? 132 : 82;
            ClientSize = new Size(326, y + 90);
            Controls.Add(new Panel { Dock = DockStyle.Top, Height = 3, BackColor = green });
            Label Caption(string text, int top, int height = 19)
            {
                var label = new Label { Text = text, UseMnemonic = false, Bounds = new(14, top, 298, height), ForeColor = green };
                Controls.Add(label);
                return label;
            }
            Caption("SLG    /    " + (adding ? Text : input ? "Edit input" : "Edit output"), 12);
            TextBox Field(string hint, string text, int top)
            {
                var field = new TextBox { Text = text, PlaceholderText = hint, AccessibleName = hint,
                    Bounds = new(14, top, 298, 25), BorderStyle = BorderStyle.FixedSingle,
                    BackColor = Color.FromArgb(55, 54, 50), ForeColor = ForeColor };
                Controls.Add(field);
                return field;
            }
            var name = Field(input ? "Input name" : "Output name", original ?? "", 40);
            TextBox? expression = null;
            ComboBox? type = null;
            if (adding)
            {
                Caption(input ? "Type guard" : "Expression", 71);
                if (input)
                {
                    type = new ComboBox { AccessibleName = "Type guard", Bounds = new(14, 91, 298, 25),
                        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                        BackColor = name.BackColor, ForeColor = ForeColor };
                    type.Items.Add("Any type");
                    foreach (string item in SlgTypes.GuardNames.Order()) if (item != "Geo") type.Items.Add(item);
                    type.SelectedIndex = 0;
                    Controls.Add(type);
                }
                else expression = Field("Output expression", "0", 91);
            }
            var note = Caption(adding ? input ? "Connect a wire after adding the input." : "Use a local name or an SLG expression."
                : "Renaming keeps wires attached.", y - 7, 44);
            note.ForeColor = Color.FromArgb(200, 195, 181);
            Button ButtonAt(string text, int x, Color bg, Color fg)
            {
                var button = new Button { Text = text, Bounds = new(x, y + 43, 88, 31),
                    FlatStyle = FlatStyle.Flat, BackColor = bg, ForeColor = fg };
                button.FlatAppearance.BorderSize = 0;
                Controls.Add(button);
                return button;
            }
            void Submit(bool remove)
            {
                try
                {
                    apply(remove ? null : name.Text.Trim(), type is { SelectedIndex: > 0 } ? type.Text : expression?.Text ?? "0");
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex)
                {
                    note.Text = ex.Message;
                    note.ForeColor = PanelSyntax.Colors[1];
                    name.Focus();
                }
            }
            if (!adding)
            {
                var remove = ButtonAt("Remove", 14, BackColor, Color.FromArgb(255, 165, 137));
                remove.Click += (_, _) =>
                {
                    if (remove.Text == "Confirm") Submit(true);
                    else { remove.Text = "Confirm"; note.Text = "Click Confirm to remove this socket. Undo restores it."; }
                };
            }
            var cancel = ButtonAt("Cancel", 128, BackColor, ForeColor);
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            var save = ButtonAt(action, 224, green, BackColor);
            save.Click += (_, _) => Submit(false);
            AcceptButton = save;
            Load += (_, _) =>
            {
                var p = Cursor.Position;
                var screen = Screen.FromPoint(p).WorkingArea;
                Location = new(Math.Clamp(p.X - 24, screen.Left, Math.Max(screen.Left, screen.Right - Width)),
                    Math.Clamp(p.Y - 24, screen.Top, Math.Max(screen.Top, screen.Bottom - Height)));
                ActiveControl = name;
                name.SelectAll();
            };
        }
    }
}
