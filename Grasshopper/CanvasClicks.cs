using Grasshopper.GUI.Canvas;

namespace Slg;

public sealed partial class BlockComponent
{
    // Intercept only canvas clicks. The editor, suggestions and reference
    // window have their own handles. A text drag ending outside isn't a click.
    private sealed class CanvasClicks : NativeWindow
    {
        private readonly GH_Canvas canvas;
        private readonly BlockComponent block;
        private readonly BlockEditor editor;

        internal CanvasClicks(GH_Canvas canvas, BlockComponent block, BlockEditor editor)
        {
            this.canvas = canvas;
            this.block = block;
            this.editor = editor;
            AssignHandle(canvas.Handle);
        }

        protected override void WndProc(ref Message m)
        {
            const int LeftDown = 0x201;
            if (m.Msg == LeftDown && !editor.IsDisposed)
            {
                var point = canvas.Viewport.UnprojectPoint(new Point((int)m.LParam));
                var attr = (BlockAttributes)block.Attributes;
                for (int i = 0; i < 3; i++)
                {
                    if (!attr.ActionBox(i).Contains(point)) continue;
                    editor.Execute(i);
                    return;
                }
                if (!attr.Bounds.Contains(point))
                {
                    bool dirty = editor.Dirty;
                    if (dirty)
                    {
                        var answer = ConfirmDraft(editor);
                        if (answer == DialogResult.Yes) editor.Execute(2);
                        else if (answer == DialogResult.No) editor.Execute(1);
                        else editor.FocusCode();
                        return;
                    }
                    // Let the original click select or drag its target before
                    // detaching the subclass from the canvas.
                    base.WndProc(ref m);
                    if (!editor.IsDisposed) editor.Execute(1);
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }

    private static DialogResult ConfirmDraft(BlockEditor editor)
    {
        using var dialog = new Form
        {
            Text = "SLG", FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.Manual, MaximizeBox = false, MinimizeBox = false,
            ShowInTaskbar = false, BackColor = Color.FromArgb(37, 36, 33),
            ForeColor = PanelSyntax.Colors[0], AutoScaleMode = AutoScaleMode.None
        };
        int Px(int n) => (int)Math.Round(n * editor.DeviceDpi / 96d);
        dialog.ClientSize = new Size(Px(384), Px(143));
        dialog.Controls.Add(new Label { Text = "Run your changes?", AutoSize = true,
            Font = new Font("Segoe UI", 12, FontStyle.Bold), Location = new Point(Px(17), Px(14)) });
        dialog.Controls.Add(new Label { Text = "Discard restores the last version you ran.", AutoSize = true,
            ForeColor = Color.FromArgb(198, 195, 181), Location = new Point(Px(19), Px(49)) });
        Button Add(string text, int x, int width, DialogResult result)
        {
            var button = new Button { Text = text, DialogResult = result, FlatStyle = FlatStyle.Flat,
                Bounds = new Rectangle(Px(x), Px(89), Px(width), Px(34)),
                BackColor = result == DialogResult.Yes ? PanelSyntax.Colors[2] : Color.FromArgb(58, 57, 52),
                ForeColor = result == DialogResult.Yes ? dialog.BackColor : dialog.ForeColor };
            button.FlatAppearance.BorderSize = 0;
            dialog.Controls.Add(button);
            return button;
        }
        dialog.CancelButton = Add("Keep editing", 19, 130, DialogResult.Cancel);
        Add("Discard", 158, 95, DialogResult.No);
        Add("▶ Run", 262, 103, DialogResult.Yes);
        var center = editor.PointToScreen(new Point(editor.Width / 2, editor.Height / 2));
        var area = Screen.FromPoint(center).WorkingArea;
        dialog.Location = new Point(Math.Clamp(center.X - dialog.Width / 2, area.Left, Math.Max(area.Left, area.Right - dialog.Width)),
            Math.Clamp(center.Y - dialog.Height / 2, area.Top, Math.Max(area.Top, area.Bottom - dialog.Height)));
        return dialog.ShowDialog(editor.FindForm());
    }
}
