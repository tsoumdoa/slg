using Grasshopper.GUI.Canvas;

namespace Slg;

internal sealed partial class BlockEditor
{
    private Label? choiceLegend;

    private sealed class Legend : Label
    {
        protected override void OnPaint(PaintEventArgs e) =>
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void UpdateChoiceLegend()
    {
        if (choiceLegend is not { IsDisposed: false } legend || !choices.Visible) return;
        string enter = !explicitChoice ? "Enter newline" :
            choiceMember || exampleInsertion == null ? "Enter accept" : "Enter example";
        string keys = $"↑↓  ·  Tab name  ·  {enter}  ·  F1  ·  Esc";
        legend.Text = exampleInsertion is string snippet && !choiceMember && explicitChoice
            ? keys + "    " + snippet.ReplaceLineEndings(" ") : keys;
        if (legend.Height > 0)
        {
            legend.Show();
            legend.BringToFront();
        }
    }

    // A one-line panel has no room for a menu. Keep the inline list on the
    // same canvas as its editor so neither the editor nor its clip has to grow.
    private void AttachChoices(Control canvas)
    {
        if (choices.Parent == canvas) return;
        canvas.Controls.Add(choices);
        var legend = choiceLegend = new Legend
        {
            Visible = false, TabStop = false, AccessibleName = "SLG suggestion shortcuts",
            BackColor = Color.FromArgb(48, 47, 43), ForeColor = PanelSyntax.Colors[2]
        };
        canvas.Controls.Add(legend);
        choices.VisibleChanged += (_, _) =>
        {
            if (!choices.Visible && !legend.IsDisposed) legend.Hide();
        };
        void Moved(object? sender, EventArgs e)
        {
            if (!Disposing && !IsDisposed && !choices.IsDisposed) HideChoices();
        }
        LocationChanged += Moved;
        canvas.Resize += Moved;
        if (canvas is GH_Canvas gh) gh.ViewportChanged += Moved;
        choices.MouseCaptureChanged += (_, _) =>
        {
            // Clicking a row already restores focus. Do the same when a
            // scrollbar drag ends without accepting a row.
            if (!choices.Capture && choices.Focused && !code.IsDisposed) code.Focus();
        };
        Disposed += (_, _) =>
        {
            canvas.Resize -= Moved;
            if (canvas is GH_Canvas ghCanvas) ghCanvas.ViewportChanged -= Moved;
            choices.Dispose();
            legend.Dispose();
        };
    }

    private bool PlaceChoices(string[] matches)
    {
        var pos = MenuAnchor();
        pos.Offset(code.Location);
        var area = code.Bounds;
        int lineHeight = code.Font.Height;
        if (toolbar == 0 && Parent is { } canvas)
        {
            AttachChoices(canvas);
            area = canvas.ClientRectangle;
            pos.Offset(Location);
            lineHeight = (int)Math.Ceiling(PanelSyntax.Row * grid);
        }

        // Leave a small gap for fractional zoom and the diagnostic underline.
        int gap = Px(2);
        int above = Math.Min(pos.Y - gap, area.Bottom) - area.Top;
        int below = area.Bottom - Math.Max(pos.Y + lineHeight + gap, area.Top);
        int frame = choices.Height - choices.ClientSize.Height;
        int available = Math.Max(above, below) - frame;
        int footer = choiceLegend != null && available >= choices.ItemHeight + Font.Height + Px(6)
            ? Font.Height + Px(6) : 0;
        int count = Math.Min(Math.Min(matches.Length, 6), (available - footer) / choices.ItemHeight);
        if (count < 1 || area.Width <= 0) return false;
        int height = count * choices.ItemHeight + frame;
        int minWidth = choiceLegend == null ? Px(165) : (int)Math.Ceiling(220d * DeviceDpi / 96);
        int width = Math.Min(area.Width, Math.Clamp(matches.Max(m => m.Length) * choices.Font.Height / 2 + Px(26),
            minWidth, Math.Max(minWidth, Px(520))));
        int x = Math.Clamp(pos.X, area.Left, area.Right - width);
        int y = below >= height + footer ? area.Bottom - below : area.Top + above - height - footer;
        choices.SetBounds(x, y, width, height);
        if (choiceLegend is { } legend)
        {
            legend.Font = Font;
            legend.SetBounds(x, y + height, width, footer);
        }
        choices.BringToFront();
        return true;
    }
}
