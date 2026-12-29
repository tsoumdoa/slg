using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Attributes;

namespace Slg;

public sealed partial class BlockComponent
{
    private bool compact;
    private float codeWidth, codeHeight;

    private sealed partial class BlockAttributes(BlockComponent owner) : GH_ComponentAttributes(owner)
    {
        internal RectangleF CodeBounds => m_innerBounds;
        internal PointF Local(PointF p) => new(p.X - m_innerBounds.Left, p.Y - m_innerBounds.Top);
        private float TextTop => owner.compact ? (m_innerBounds.Height - lines.Length * Row) / 2 : 6;
        private int VisibleRows => Math.Max(1, (int)((m_innerBounds.Height - 12) / Row));
        private int VisibleColumns => Math.Max(1, (int)((m_innerBounds.Width - 32) / Cell));
        internal void ConfigureGrid(BlockEditor editor) =>
            editor.SetGrid(VisibleRows, VisibleColumns, TextTop, previewStart);

        private const float Header = 23, Row = PanelSyntax.Row, Cell = PanelSyntax.Cell, Grip = 12;
        private readonly record struct Line(string Number, PanelSyntax.Run[] Runs);
        private Line[] lines = [];
        private string title = "", folded = "";
        private string? sourceCache;
        private string[] source = [];
        private int previewCount, previewLimit, previewStart, previewWidth;
        private bool resizing;
        private RectangleF toggle;
        private PointF? dragStart;
        private PointF originalPivot;
        private SizeF originalSize;

        private float ActionWidth => Bounds.Width >= 280 ? 49 : 21;
        internal RectangleF ActionBox(int i) =>
            new(toggle.Left - (3 - i) * ActionWidth, Bounds.Top, ActionWidth, Header);

        private bool OnGrip(PointF point) => !owner.compact &&
            new RectangleF(Bounds.Right - Grip, Bounds.Bottom - Grip, Grip, Grip).Contains(point);

        private static Line Highlight(string text, int number, int limit)
        {
            if (text.Length > limit) text = text[..(limit - 1)] + "…";
            return new(number.ToString(), PanelSyntax.Runs(text).ToArray());
        }

        // Moving a block, or dragging within the same row/column, needs only
        // fresh bounds. Do not tokenize the script again on every mouse move.
        private void PreparePreview(float height, bool resized)
        {
            if (!ReferenceEquals(owner.source, sourceCache))
            {
                sourceCache = owner.source;
                source = sourceCache.TrimEnd().ReplaceLineEndings("\n").Replace("\t", "    ").Split('\n');
                previewLimit = 0;
            }
            bool caption = source[0].TrimStart().StartsWith("//");
            title = owner.NickName != "SLG" ? owner.NickName :
                caption ? source[0].TrimStart()[2..].Split('|')[0].Trim() : "";
            int start = caption ? 1 : 0;
            if (owner.compact)
            {
                // Skip leading blank/comment rows so a folded panel still shows code.
                while (start < source.Length &&
                    (string.IsNullOrWhiteSpace(source[start]) || source[start].TrimStart().StartsWith("//")))
                    start++;
            }
            int rows = resized ? Math.Max(1, (int)((height - 12) / Row)) : 12;
            int count = Math.Min(source.Length - start, owner.compact ? 1 : rows);
            int limit = owner.compact ? 30 : resized ? Math.Max(1, (int)((owner.codeWidth - 42) / Cell)) : 96;
            if (previewCount == count && previewLimit == limit && previewStart == start) return;
            previewStart = start;
            previewCount = count;
            previewLimit = limit;
            int hidden = source.Length - start - count;
            folded = hidden switch { 0 => "", 1 => "+1 line", _ => $"+{hidden} lines" };
            lines = new Line[count];
            previewWidth = 0;
            for (int i = 0; i < count; i++)
            {
                int index = start + i;
                string text = source[index].TrimEnd();
                previewWidth = Math.Max(previewWidth, Math.Min(limit, text.Length));
                lines[i] = Highlight(text, index + 1, limit);
            }
        }

        private float PreviewHeight => owner.showGeometry && !owner.compact ? 116 : 0;

        protected override void Layout()
        {
            bool resized = !owner.compact && owner.codeWidth > 0;
            float minimum = LayoutComponentBox(owner).Height;
            PreparePreview(Math.Max(minimum, owner.codeHeight), resized);
            float w = resized ? owner.codeWidth : Math.Max(143, previewWidth * Cell + 42);
            float h = Math.Max(minimum, resized ? owner.codeHeight : lines.Length * Row + 12);
            // Keep the whole resize hit area outside GH's parameter bounds.
            float footer = owner.compact ? 0 : Grip + PreviewHeight;
            m_innerBounds = new RectangleF(Pivot.X - w / 2, Pivot.Y - (h + Header + footer) / 2 + Header, w, h);
            LayoutInputParams(owner, m_innerBounds);
            LayoutOutputParams(owner, m_innerBounds);
            // Reserve room for complete port labels even when GH abbreviates them.
            ExpandPorts(owner.Params.Input, true);
            ExpandPorts(owner.Params.Output, false);
            var body = LayoutBounds(owner, m_innerBounds);
            Bounds = RectangleF.FromLTRB(body.Left, body.Top - Header, body.Right, body.Bottom + footer);
            toggle = new RectangleF(Bounds.Right - 25, Bounds.Top, 25, Header);
            owner.positionEditor?.Invoke();
        }

        private static void ExpandPorts(List<IGH_Param> ports, bool input)
        {
            if (ports.Count == 0) return;
            float width = 12 + Math.Min(24, ports.Max(p => p.NickName.Length)) * 5.8f;
            foreach (var port in ports)
            {
                var rect = port.Attributes.Bounds;
                if (input) rect.X = rect.Right - width;
                rect.Width = width;
                port.Attributes.Bounds = rect;
            }
        }

        protected override void Render(GH_Canvas canvas, Graphics g, GH_CanvasChannel channel)
        {
            if (channel != GH_CanvasChannel.Objects)
            {
                base.Render(canvas, g, channel);
                return;
            }
            var box = Bounds;
            var accent = owner.RuntimeMessageLevel switch
            {
                GH_RuntimeMessageLevel.Error => Color.FromArgb(255, 131, 101),
                GH_RuntimeMessageLevel.Warning => Color.FromArgb(252, 193, 100),
                _ when owner.Locked => Color.Gray,
                _ => Color.FromArgb(184, 208, 148)
            };
            using var paper = new SolidBrush(Color.FromArgb(37, 36, 33));
            bool engaged = Selected;
            using var bar = new SolidBrush(engaged ? Color.FromArgb(65, 73, 47) : Color.FromArgb(48, 47, 43));
            using var ivory = new SolidBrush(PanelSyntax.Colors[0]);
            using var amber = new SolidBrush(PanelSyntax.Colors[1]);
            using var sage = new SolidBrush(PanelSyntax.Colors[2]);
            using var muted = new SolidBrush(PanelSyntax.Colors[3]);
            using var state = new SolidBrush(accent);
            using var rule = new Pen(Color.FromArgb(74, 72, 65), .65f);
            using var outline = new Pen(engaged ? Color.FromArgb(203, 236, 128) :
                owner.RuntimeMessageLevel is GH_RuntimeMessageLevel.Warning or GH_RuntimeMessageLevel.Error ? accent : Color.FromArgb(26, 25, 22),
                1.5f);
            using var mono = new Font("Consolas", 12, FontStyle.Regular, GraphicsUnit.Pixel);
            using var ui = new Font("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Pixel);
            using var bold = new Font("Segoe UI", 10, FontStyle.Bold, GraphicsUnit.Pixel);
            using var fmt = new StringFormat(StringFormat.GenericTypographic);
            fmt.Alignment = StringAlignment.Near;
            fmt.FormatFlags |= StringFormatFlags.NoWrap;
            fmt.LineAlignment = StringAlignment.Center;
            fmt.Trimming = StringTrimming.EllipsisCharacter;
            Brush[] inks = [ivory, amber, sage, muted];
            float y = box.Top + Header;
            g.FillRectangle(paper, box);
            g.FillRectangle(bar, box.Left, box.Top, box.Width, Header);
            g.FillRectangle(state, box.Left, box.Top, 2.5f, Header);
            g.DrawLine(rule, box.Left, y, box.Right, y);
            DrawMark(g, box.Left + 6, box.Top + 3, 17, accent);
            g.DrawString("SLG", bold, state, new RectangleF(box.Left + 26, box.Top, 26, Header), fmt);
            float badge = folded.Length == 0 || scrub != null ? 0 : 60;
            if (owner.inline is { } editor)
            {
                badge = ActionWidth * 3;
                fmt.Alignment = StringAlignment.Center;
                string[] labels = ActionWidth < 44 ? ["≡", "×", "▶"] : ["Format", "Cancel", "▶ Run"];
                for (int i = 0; i < 3; i++)
                    g.DrawString(labels[i], i == 2 ? bold : ui, i == 2 ? sage : ivory, ActionBox(i), fmt);
                fmt.Alignment = StringAlignment.Near;
            }
            var caption = owner.inline?.HeaderHint is { Length: > 0 } hint ? hint : owner.errorCaption ?? title;
            g.DrawString(scrub == null ? caption : $"{scrub.Value}   ↔   Esc cancels",
                scrub == null ? ui : bold, scrub == null ? (owner.errorCaption == null ? ivory : state) : amber,
                new RectangleF(box.Left + 54, box.Top, Math.Max(0, box.Width - 82 - badge), Header), fmt);
            if (badge > 0 && owner.positionEditor == null)
            {
                fmt.Alignment = StringAlignment.Far;
                g.DrawString(folded, ui, muted, new RectangleF(toggle.Left - badge, box.Top, badge - 4, Header), fmt);
            }
            float tx = toggle.Left + 12, ty = toggle.Top + Header / 2;
            using var glyph = new Pen(ivory, 1.2f);
            g.DrawLine(glyph, tx - 4, ty, tx + 4, ty);
            if (owner.compact) g.DrawLine(glyph, tx, ty - 4, tx, ty + 4);

            float x = m_innerBounds.Left, top = m_innerBounds.Top + TextTop;
            var draft = owner.inline;
            int first = draft?.FirstRow ?? 0, offset = draft?.FirstColumn ?? 0;
            bool preview = draft == null || (!draft.Dirty && first == draft.InitialRow && offset == 0);
            int count = preview ? lines.Length : Math.Min(VisibleRows, draft!.RowTotal - first);
            var saved = g.Save();
            g.SetClip(m_innerBounds, System.Drawing.Drawing2D.CombineMode.Intersect);
            using var selection = new SolidBrush(Color.FromArgb(85, 98, 65));
            for (int i = 0; i < count; i++)
            {
                int row = first + i;
                float lineY = top + i * Row;
                Line line;
                if (preview) line = lines[i];
                else
                {
                    string text = draft!.RowText(row);
                    line = Highlight(text[Math.Min(offset, text.Length)..].TrimEnd(), draft.Number(row), VisibleColumns);
                }
                if (draft != null && draft.Start != draft.End)
                {
                    int left = Math.Max(0, draft.Column(row, draft.Start) - offset);
                    int right = draft.Column(row, draft.End) - offset;
                    if (right > left) g.FillRectangle(selection, x + 30 + left * Cell, lineY, (right - left) * Cell, Row);
                }
                if (scrub is { } active && i == active.RowIndex)
                    g.DrawLine(glyph, x + 30 + active.Column * Cell, lineY + Row - 1,
                        x + 30 + (active.Column + active.Width) * Cell, lineY + Row - 1);
                fmt.Alignment = StringAlignment.Far;
                g.DrawString(line.Number, ui, muted, new RectangleF(x, lineY, 17, Row), fmt);
                fmt.Alignment = StringAlignment.Near;
                foreach (var run in line.Runs)
                    g.DrawString(run.Text, mono, inks[run.ColorIndex],
                        new PointF(x + 30 + run.Start * Cell, lineY + Row / 2), fmt);
            }
            if (draft != null && draft.Start == draft.End)
            {
                int row = draft.RowOf(draft.Start);
                float cx = x + 30 + (draft.Column(row, draft.Start) - offset) * Cell;
                float cy = top + (row - first) * Row;
                if (row >= first && cx >= x + 30) g.DrawLine(glyph, cx, cy, cx, cy + Row - 1);
            }
            if (!preview && draft is { Marker: >= 0 })
            {
                int row = draft.RowOf(draft.Marker);
                float left = x + 30 + (draft.Column(row, draft.Marker) - offset) * Cell;
                float right = x + 30 + (draft.Column(row, draft.MarkerEnd) - offset) * Cell;
                CodeDiagnostic.Wave(g, Math.Max(x + 30, left), Math.Max(left + Cell, right), top + (row - first + 1) * Row - 1);
            }
            else if (preview && owner.errorSite is { } site && site.Line > previewStart && site.Line <= previewStart + lines.Length)
            {
                int row = site.Line - 1 - previewStart;
                int pos = site.Column - 1;
                int end = Math.Min(previewLimit, pos + Math.Max(1, site.Length));
                CodeDiagnostic.Wave(g, x + 30 + pos * Cell, x + 30 + end * Cell, top + (row + 1) * Row - 1);
            }
            g.Restore(saved);
            g.DrawLine(rule, x + 22, y + 4, x + 22, m_innerBounds.Bottom - 4);
            if (PreviewHeight > 0)
            {
                var inset = new RectangleF(box.Left + 8, m_innerBounds.Bottom + 5, box.Width - 16, PreviewHeight - 6);
                g.DrawLine(rule, box.Left + 8, inset.Top - 4, box.Right - 8, inset.Top - 4);
                if (owner.preview is { } geometry) geometry.Draw(g, inset);
                else
                {
                    fmt.Alignment = StringAlignment.Center;
                    g.DrawString("No geometry to preview", ui, muted, inset, fmt);
                }
            }
            g.DrawRectangle(outline, box.X, box.Y, box.Width, box.Height);
            if (!owner.compact)
                for (int n = 5; n <= 10; n += 4)
                    g.DrawLine(glyph, box.Right - n, box.Bottom - 2, box.Right - 2, box.Bottom - n);
            foreach (var param in owner.Params.Input) Port(param, true);
            foreach (var param in owner.Params.Output) Port(param, false);

            void Port(IGH_Param param, bool input)
            {
                var attr = param.Attributes;
                var grip = input ? attr.InputGrip : attr.OutputGrip;
                var label = attr.Bounds;
                fmt.Alignment = input ? StringAlignment.Near : StringAlignment.Far;
                label.Inflate(-6, 0);
                g.DrawString(param.NickName, ui, input ? muted : sage, label, fmt);
                g.FillEllipse(paper, grip.X - 4, grip.Y - 4, 8, 8);
                g.FillEllipse(input ? ivory : sage, grip.X - 2.5f, grip.Y - 2.5f, 5, 5);
            }
        }

        public override GH_ObjectResponse RespondToMouseDown(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (scrub != null) return EndScrub(sender, false);
            if (e.Button == MouseButtons.Left && Control.ModifierKeys.HasFlag(Keys.Alt) && BeginScrub(sender, e))
                return GH_ObjectResponse.Capture;
            if (e.Button == MouseButtons.Left && OnGrip(e.CanvasLocation))
            {
                resizing = false;
                dragStart = e.CanvasLocation;
                originalPivot = Pivot;
                originalSize = m_innerBounds.Size;
                return GH_ObjectResponse.Capture;
            }
            if (e.Button != MouseButtons.Left || !toggle.Contains(e.CanvasLocation))
                return base.RespondToMouseDown(sender, e);
            owner.RecordUndoEvent("Toggle SLG panel");
            owner.compact = !owner.compact;
            ExpireLayout();
            owner.OnDisplayExpired(true);
            return GH_ObjectResponse.Handled;
        }

        public override GH_ObjectResponse RespondToMouseMove(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (scrub != null)
            {
                scrub.Update(e.ControlX);
                sender.Invalidate();
                return GH_ObjectResponse.Handled;
            }
            if (dragStart is not PointF start)
                return base.RespondToMouseMove(sender, e);
            float width = Math.Clamp(originalSize.Width + e.CanvasX - start.X, 143, 1800);
            float height = Math.Clamp(originalSize.Height + e.CanvasY - start.Y,
                LayoutComponentBox(owner).Height, Math.Max(1600, originalSize.Height));
            if (!resizing)
            {
                if (width == originalSize.Width && height == originalSize.Height) return GH_ObjectResponse.Handled;
                owner.RecordUndoEvent("Resize SLG panel");
                resizing = true;
            }
            if (owner.codeWidth == width && owner.codeHeight == height) return GH_ObjectResponse.Handled;
            owner.codeWidth = width;
            owner.codeHeight = height;
            Pivot = new PointF(originalPivot.X + (owner.codeWidth - originalSize.Width) / 2,
                originalPivot.Y + (owner.codeHeight - originalSize.Height) / 2);
            ExpireLayout();
            owner.OnDisplayExpired(true);
            return GH_ObjectResponse.Handled;
        }

        public override GH_ObjectResponse RespondToMouseUp(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (scrub != null)
            {
                scrub.Update(e.ControlX);
                return EndScrub(sender, e.Button == MouseButtons.Left);
            }
            if (dragStart == null) return base.RespondToMouseUp(sender, e);
            dragStart = null;
            resizing = false;
            return GH_ObjectResponse.Release;
        }

        public override GH_ObjectResponse RespondToMouseDoubleClick(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (e.Button != MouseButtons.Left) return base.RespondToMouseDoubleClick(sender, e);
            if (!toggle.Contains(e.CanvasLocation) && !OnGrip(e.CanvasLocation) && !Control.ModifierKeys.HasFlag(Keys.Alt))
                owner.EditInline(sender, e.CanvasLocation);
            return GH_ObjectResponse.Handled;
        }
    }
}
