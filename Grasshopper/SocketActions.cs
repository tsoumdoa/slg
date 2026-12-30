using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;

namespace Slg;

public sealed partial class BlockComponent
{
    private readonly record struct SocketTarget(bool Input, int Index, bool Remove);

    private void SocketAction(GH_Canvas canvas, SocketTarget target)
    {
        if (!target.Remove)
        {
            EditPort(canvas, target.Input, null, target.Index);
            return;
        }
        var port = (target.Input ? Params.Input : Params.Output)[target.Index];
        var menu = new ContextMenuStrip();
        AddRemoval(menu, target.Input, port);
        menu.Items.Add("Cancel");
        menu.Closed += (_, _) => menu.Dispose();
        menu.Show(Cursor.Position);
    }

    private void AddRemoval(ToolStripDropDown menu, bool input, IGH_Param port)
    {
        string name = port.NickName;
        menu.Items.Add($"Remove {name.Replace("&", "&&")}", null, (_, _) => TryMenuAction(() =>
        {
            if (PortsAvailable && port.NickName == name && (input ? Params.Input : Params.Output).Contains(port))
                ChangePort(input, name, null);
        }));
    }

    private void AppendSocketItems(ToolStripDropDown menu, GH_Canvas canvas, bool input, IGH_Param port)
    {
        string name = port.NickName;
        bool Current() => PortsAvailable && port.NickName == name && (input ? Params.Input : Params.Output).Contains(port);
        menu.Items.Add("Rename…", null, (_, _) => { if (Current()) RenameLabel(canvas, input, port); });
        if (input)
        {
            string? current = null;
            try { current = Script.Compile(source).DeclaredInputs.FirstOrDefault(p => p.Id == name)?.Type; }
            catch (FormatException) { /* Keep the standard GH menu usable for an invalid saved script. */ }
            var guards = new ToolStripMenuItem($"Type guard · {current ?? "Any type"}") { Enabled = !IsUnused(port) };
            void AddGuard(string? guard) => guards.DropDownItems.Add(new ToolStripMenuItem(guard ?? "Any type", null,
                (_, _) => TryMenuAction(() => { if (Current()) SetInputGuard(name, guard); })) { Checked = current == guard });
            AddGuard(null);
            foreach (var guard in SlgTypes.GuardNames.Order()) if (guard != "Geo") AddGuard(guard);
            menu.Items.Add(guards);
            menu.Items.Add(new ToolStripMenuItem("Tree access", null,
                (_, _) => { if (Current()) ToggleTreeInput(name); }) { Checked = treeInputs.Contains(name) });
        }
        if (input || Params.Output.Count > 1 || name != "R") AddRemoval(menu, input, port);
    }

    private sealed class LabelField : TextBox
    {
        public Action? Accept { get; set; }
        protected override bool ProcessKeyPreview(ref Message msg) => false;
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter) { Accept?.Invoke(); return true; }
            if (keyData == Keys.Escape) { Dispose(); return true; }
            // Keep text shortcuts local, away from the canvas and Rhino command line.
            return false;
        }
    }

    private void RenameLabel(GH_Canvas canvas, bool input, IGH_Param port)
    {
        if (!PortsAvailable || canvas.Controls.OfType<LabelField>().Any()) return;
        string original = port.NickName;
        var document = OnPingDocument();
        var error = new ToolTip();
        var field = new LabelField
        {
            Text = original, AccessibleName = input ? "Input name" : "Output name",
            ForeColor = PanelSyntax.Colors[0], BackColor = Color.FromArgb(55, 54, 50),
            BorderStyle = BorderStyle.FixedSingle, TextAlign = input ? HorizontalAlignment.Left : HorizontalAlignment.Right
        };
        field.Accept = Commit;
        void Commit()
        {
            if (document != OnPingDocument() || !PortsAvailable || original != port.NickName ||
                !(input ? Params.Input : Params.Output).Contains(port)) { field.Dispose(); return; }
            try
            {
                ChangePort(input, original, field.Text.Trim());
                field.Dispose();
                canvas.Focus();
            }
            catch (Exception ex)
            {
                if (field.IsDisposed) return;
                error.Show(ex.Message, field, 0, field.Height, 5000);
                field.SelectAll();
            }
        }
        void Close(object? sender, EventArgs e) => field.Dispose();
        void Changed(GH_Canvas sender, GH_CanvasDocumentChangedEventArgs e) => field.Dispose();
        var attr = port.Attributes;
        var grip = canvas.Viewport.ProjectPoint(input ? attr.InputGrip : attr.OutputGrip);
        int w = Math.Max(100, (int)((attr.Bounds.Width - 10) * canvas.Viewport.Zoom));
        int left = (int)grip.X + (input ? 6 : -w - 6);
        field.SetBounds(Math.Clamp(left, 0, Math.Max(0, canvas.Width - w)),
            Math.Clamp((int)grip.Y - field.Height / 2, 0, Math.Max(0, canvas.Height - field.Height)), w, field.Height);
        field.Disposed += (_, _) =>
        {
            canvas.DocumentChanged -= Changed;
            canvas.ViewportChanged -= Close;
            error.Dispose();
        };
        canvas.DocumentChanged += Changed;
        canvas.ViewportChanged += Close;
        canvas.Controls.Add(field);
        field.BringToFront();
        field.Focus();
        field.SelectAll();
        field.LostFocus += Close;
    }
}
