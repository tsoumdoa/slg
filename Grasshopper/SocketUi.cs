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
        private const float AddWidth = 36;
        private bool CanEditPorts => owner.PortsAvailable && !owner.compact;
        private RectangleF AddBox(bool input) =>
            new(toggle.Left - (input ? 2 : 1) * AddWidth, Bounds.Top, AddWidth, Header);

        private bool? AddHit(PointF p)
        {
            if (!CanEditPorts || scrub != null || !Bounds.Contains(p) || p.Y >= Bounds.Top + Header) return null;
            if (AddBox(true).Contains(p)) return true;
            return AddBox(false).Contains(p) ? false : null;
        }

        private bool EditLabel(GH_Canvas canvas, PointF point)
        {
            if (!CanEditPorts || m_innerBounds.Contains(point)) return false;
            foreach (bool input in new[] { true, false })
            foreach (var port in input ? owner.DataInputs : owner.Params.Output)
            {
                if (!port.Attributes.Bounds.Contains(point)) continue;
                owner.EditPort(canvas, input, port);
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
            block.EditPort(sender, input, Owner);
            return GH_ObjectResponse.Handled;
        }

        public override void SetupTooltip(PointF point, GH_TooltipDisplayEventArgs e)
        {
            base.SetupTooltip(point, e);
            if (block.PortsAvailable) e.Text += "\nDouble-click to rename or remove.";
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

    private void EditPort(GH_Canvas canvas, bool input, IGH_Param? port)
    {
        if (!PortsAvailable || canvas == null) return;
        string? original = port?.NickName;
        var doc = OnPingDocument();
        using var prompt = new SocketPrompt(input, original, (name, value) =>
        {
            if (!PortsAvailable || OnPingDocument() != doc ||
                port != null && (port.NickName != original || !(input ? Params.Input : Params.Output).Contains(port)))
                throw new InvalidOperationException("The block changed. Reopen the socket editor.");
            ChangePort(input, original, name, value);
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
