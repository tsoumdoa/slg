using Grasshopper.GUI.Canvas;

namespace Slg;

internal sealed partial class BlockEditor
{
    private Legend? choiceLegend;

    private sealed class Legend : Label
    {
        private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        private string preview = "", keys = "";
        private Font? keysFont;

        internal void SetContent(string example, string shortcuts, Font ui)
        {
            preview = example;
            keys = shortcuts;
            keysFont = ui;
            Text = preview + Environment.NewLine + keys;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (keysFont == null) return;
            int pad = Math.Max(2, Font.Height / 4);
            var area = Rectangle.Inflate(ClientRectangle, -pad, -pad / 2);
            if (area.Width <= 0 || area.Height <= 0) return;
            bool twoRows = area.Height >= Font.Height + keysFont.Height;
            bool wrap = twoRows && TextRenderer.MeasureText(e.Graphics, preview, Font, Size.Empty,
                Flags | TextFormatFlags.SingleLine).Width > area.Width;
            if (twoRows && (!wrap || area.Height >= 2 * Font.Height + keysFont.Height))
            {
                var bottom = new Rectangle(area.Left, area.Bottom - keysFont.Height, area.Width, keysFont.Height);
                TextRenderer.DrawText(e.Graphics, keys, keysFont, bottom, PanelSyntax.Colors[0],
                    Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                area.Height -= bottom.Height;
            }
            TextRenderer.DrawText(e.Graphics, preview, Font, area, ForeColor,
                Flags | TextFormatFlags.EndEllipsis | (wrap ? TextFormatFlags.WordBreak :
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter));
        }
    }

    private void UpdateChoiceLegend()
    {
        if (choiceLegend is not { IsDisposed: false } legend || !choices.Visible) return;
        bool selected = choices.SelectedIndex >= 0;
        string preview = selected ? (exampleInsertion ?? ChoiceName()).ReplaceLineEndings(" ") : "newline";
        string tab = !explicitChoice && SelectedField().Session != null ? "next field" : choiceCallback ? "function" : "name";
        string keys = selected
            ? $"↑↓ select  ·  Tab {tab}  ·  F1 help  ·  Esc"
            : "↑↓ select  ·  Esc close";
        legend.SetContent("Enter  " + preview, keys, Font);
        hover.SetToolTip(legend, legend.Text);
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
            else if (choices.SelectedIndex < 0) UpdateChoiceLegend();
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
        // Reserve the same space for every selection, including no selection.
        // On a short canvas the example takes priority over secondary keys.
        int footer = 0;
        if (choiceLegend != null)
        {
            int row = choices.Font.Height + Px(6);
            int full = row + Math.Max(Font.Height, choices.Font.Height) + Px(2);
            if (available >= 6 * choices.ItemHeight + full + choices.Font.Height) footer = full + choices.Font.Height;
            else if (available >= choices.ItemHeight + full) footer = full;
            else if (available >= choices.ItemHeight + row) footer = row;
        }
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
            legend.Font = choices.Font;
            legend.SetBounds(x, y + height, width, footer);
        }
        choices.BringToFront();
        return true;
    }
}
