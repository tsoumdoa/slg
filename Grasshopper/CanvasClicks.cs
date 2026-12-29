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

        private bool selecting, moving;
        private int pressed = -1;

        protected override void WndProc(ref Message m)
        {
            const int Move = 0x200, LeftDown = 0x201, LeftUp = 0x202, DoubleClick = 0x203, Wheel = 0x20A, RightDown = 0x204, RightUp = 0x205;
            if (m.Msg == 0x215) { selecting = moving = false; pressed = -1; } // WM_CAPTURECHANGED
            if ((m.Msg is Move or LeftDown or LeftUp or DoubleClick or Wheel or RightDown or RightUp) && !editor.IsDisposed)
            {
                var pixel = new Point(unchecked((int)(long)m.LParam));
                if (m.Msg == Wheel) pixel = canvas.PointToClient(pixel);
                var point = canvas.Viewport.UnprojectPoint(pixel);
                var attr = (BlockAttributes)block.Attributes;
                var local = attr.Local(point);
                var logo = new RectangleF(attr.Bounds.Left, attr.Bounds.Top, 53, 23);
                if (moving && m.Msg is Move or LeftUp)
                {
                    base.WndProc(ref m);
                    if (m.Msg == LeftUp)
                    {
                        moving = false;
                        if (!editor.IsDisposed) editor.FocusCode();
                    }
                    return;
                }
                if (m.Msg == LeftDown && logo.Contains(point))
                {
                    moving = true;
                    base.WndProc(ref m);
                    return;
                }
                if (m.Msg is RightDown or RightUp && attr.Bounds.Contains(point))
                {
                    editor.FocusCode();
                    return;
                }
                if (m.Msg == LeftDown && attr.HintBounds.Contains(point) && editor.HasError)
                {
                    editor.JumpToDiagnostic();
                    return;
                }
                if (m.Msg == Move && !selecting)
                {
                    int action = -1;
                    for (int i = 0; i < 3; i++)
                        if (attr.ActionBox(i).Contains(point)) action = i;
                    if (attr.HoverAction != action)
                    {
                        attr.HoverAction = action;
                        canvas.Invalidate(editor.CanvasHeader);
                    }
                    if (logo.Contains(point))
                    {
                        Cursor.Current = Cursors.SizeAll;
                        editor.ActionTip(-2, pixel);
                        return;
                    }
                    if (action >= 0 || attr.HintBounds.Contains(point))
                    {
                        Cursor.Current = action < 0 && !editor.HasError ? Cursors.Default : Cursors.Hand;
                        editor.ActionTip(action, pixel);
                        return;
                    }
                }
                if (m.Msg == LeftUp && pressed >= 0)
                {
                    int action = pressed;
                    pressed = -1;
                    canvas.Capture = false;
                    if (attr.ActionBox(action).Contains(point)) editor.Execute(action);
                    return;
                }
                if (selecting && m.Msg is Move or LeftUp)
                {
                    if (m.Msg == LeftUp) { selecting = false; canvas.Capture = false; }
                    else editor.CanvasSelect(local, true);
                    return;
                }
                if (!canvas.Capture && attr.CodeBounds.Contains(point))
                {
                    if (m.Msg == Move)
                    {
                        Cursor.Current = Cursors.IBeam;
                        editor.CanvasHover(local, pixel);
                        return;
                    }
                    if (m.Msg == Wheel && editor.CanScrollRows)
                    {
                        editor.ScrollRows((short)((long)m.WParam >> 16) > 0 ? -3 : 3);
                        return;
                    }
                    if (m.Msg is LeftDown or DoubleClick)
                    {
                        editor.CanvasSelect(local, Control.ModifierKeys.HasFlag(Keys.Shift), m.Msg == DoubleClick);
                        selecting = true;
                        canvas.Capture = true;
                        return;
                    }
                }
                if (m.Msg == Move) editor.ClearCanvasTip();
                if (m.Msg != LeftDown) { base.WndProc(ref m); return; }
                for (int i = 0; i < 3; i++)
                {
                    if (!attr.ActionBox(i).Contains(point)) continue;
                    pressed = i;
                    canvas.Capture = true;
                    return;
                }
                if (attr.Bounds.Contains(point)) { editor.FocusCode(); return; }
                if (editor.Dirty)
                {
                    editor.RequestCancel();
                    return;
                }
                // Let the original click select or drag its target before
                // detaching the subclass from the canvas.
                base.WndProc(ref m);
                if (!editor.IsDisposed) editor.Execute(1);
                return;
            }
            base.WndProc(ref m);
        }
    }

    internal static DialogResult ConfirmDraft(BlockEditor editor)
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
        using var titleFont = new Font("Segoe UI", 12, FontStyle.Bold);
        dialog.Controls.Add(new Label { Text = "Run your changes?", AutoSize = true,
            Font = titleFont, Location = new Point(Px(17), Px(14)) });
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
