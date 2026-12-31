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
        private float TextTop => owner.compact ? (m_innerBounds.Height - Row) / 2 : 6;
        private int VisibleRows => owner.compact ? 1 : Math.Max(1, (int)((m_innerBounds.Height - 12) / Row));
        private int VisibleColumns => Math.Max(1, (int)((m_innerBounds.Width - 32) / Cell));
        private SizeF draftSize;
        internal void ConfigureGrid(BlockEditor editor)
        {
            editor.SetGrid(VisibleRows, VisibleColumns, TextTop, previewStart);
            if (editor.DraftChanged != null) return;
            editor.DraftChanged = ResizeDraft;
            editor.Disposed += (_, _) =>
            {
                editor.DraftChanged = null;
                if (draftSize.IsEmpty) return;
                draftSize = SizeF.Empty;
                ExpireLayout();
                PerformLayout();
            };
        }

        private void ResizeDraft()
        {
            if (owner.inline is not { } draft || owner.compact || owner.codeWidth > 0) return;
            // Anchor the existing top left and expand only when text no longer
            // fits. No pivot or persistent size change before Run.
            var size = !draft.Dirty ? SizeF.Empty : new SizeF(
                Math.Max(m_innerBounds.Width, draft.LongestRowColumns * Cell + 42),
                Math.Max(m_innerBounds.Height, Math.Min(12, draft.RowTotal) * Row + 12));
            if (size == draftSize || (draftSize.IsEmpty && size == m_innerBounds.Size)) return;
            draftSize = size;
            ExpireLayout();
            PerformLayout();
            owner.OnDisplayExpired(true);
        }

        internal void CommitDraftSize()
        {
            if (draftSize.IsEmpty) return;
            var anchor = Bounds.Location;
            draftSize = SizeF.Empty;
            ExpireLayout();
            PerformLayout();
            Pivot = new PointF(Pivot.X + anchor.X - Bounds.Left, Pivot.Y + anchor.Y - Bounds.Top);
            ExpireLayout();
            PerformLayout();
        }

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

        private static readonly string[] Actions = ["Format", "Cancel", "▶ Run"];
        private static readonly string[] ShortActions = ["≡", "×", "▶"];
        internal int HoverAction { get; set; } = -1;
        private float ActionWidth => Bounds.Width >= 330 ? 49 : 21;
        internal RectangleF HintBounds =>
            new(Bounds.Left + 54, Bounds.Top, Math.Max(0, Bounds.Width - 82 - 3 * ActionWidth), Header);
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
                source = PanelSyntax.DisplayLines(sourceCache).TrimEnd().Replace("\t", "    ").Split('\n');
                previewLimit = 0;
            }
            bool caption = PanelSyntax.IsTitle(source[0]);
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
            if (!draftSize.IsEmpty && !resized && !owner.compact)
                m_innerBounds.Size = draftSize;
            LayoutInputParams(owner, m_innerBounds);
            LayoutOutputParams(owner, m_innerBounds);
            // Reserve room for complete port labels even when GH abbreviates them.
            ExpandPorts(owner.Params.Input, true);
            ExpandPorts(owner.Params.Output, false);
            AlignPipeOutputs();
            var body = LayoutBounds(owner, m_innerBounds);
            Bounds = RectangleF.FromLTRB(body.Left, body.Top - Header, body.Right, body.Bottom + footer);
            toggle = new RectangleF(Bounds.Right - 25, Bounds.Top, 25, Header);
            owner.positionEditor?.Invoke();
        }

        // Link new parameters before GH caches attributes for picking, including undo/redo.
        internal void LinkSockets()
        {
            for (int i = 0; i < owner.Params.Input.Count - 1; i++)
                LinkLabel(owner.Params.Input[i], true);
            foreach (var output in owner.Params.Output) LinkLabel(output, false);

            void LinkLabel(IGH_Param port, bool input)
            {
                if (port.Attributes is not SocketLabel existing || existing.Parent != this)
                    port.Attributes = new SocketLabel(port, this, owner, input);
            }
        }

        private const float TypeWidth = 58;
        private bool ShowPipeTypes => !owner.compact && owner.pipeLines.Count > 0;

        // A folded, clipped or single-line pipeline still needs distinct grips.
        // Keep GH's even spacing unless every output has a visible row of its own.
        private void AlignPipeOutputs()
        {
            var rows = owner.pipeLines;
            if (!ShowPipeTypes || rows.Count != owner.Params.Output.Count || rows[0] <= previewStart ||
                rows[^1] > previewStart + lines.Length) return;
            for (int i = 1; i < rows.Count; i++)
                if (rows[i] <= rows[i - 1]) return;
            for (int i = 0; i < rows.Count; i++)
            {
                var attr = owner.Params.Output[i].Attributes;
                var rect = attr.Bounds;
                rect.Y = m_innerBounds.Top + TextTop + (rows[i] - previewStart - 1) * Row;
                rect.Height = Row;
                attr.Bounds = rect;
            }
        }

        private void ExpandPorts(List<IGH_Param> ports, bool input)
        {
            if (ports.Count == 0) return;
            float width = 12 + Math.Min(24, ports.Max(p => p.NickName.Length)) * 5.8f;
            if (!input && ShowPipeTypes) width += TypeWidth;
            foreach (var port in ports)
            {
                var rect = port.Attributes.Bounds;
                // Keep a fixed action lane between the label and the code at all zooms.
                rect.X = input ? rect.Right - width - Lane : rect.Left + Lane;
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
            var palette = CanvasInk.For(canvas);
            var draft = owner.inline;
            var theme = owner.RuntimeMessageLevel switch
            {
                _ when draft is { Dirty: true } => draft.HasError ? palette.Error :
                    draft.HasPortWarning ? palette.Warning : palette.Normal,
                GH_RuntimeMessageLevel.Error => palette.Error,
                GH_RuntimeMessageLevel.Warning => palette.Warning,
                _ when owner.Locked => palette.Locked,
                _ => palette.Normal
            };
            var state = theme.Accent;
            var paper = palette.Paper;
            var bar = Selected ? palette.ActiveBar : palette.HeaderBar;
            var outline = Selected ? palette.SelectedOutline : theme.Outline;
            var rule = palette.Rule;
            var glyph = palette.Glyph;
            var mono = palette.Mono;
            var ui = palette.Ui;
            var bold = palette.Bold;
            var inks = palette.Syntax;
            var ivory = inks[0];
            var amber = inks[1];
            var sage = inks[2];
            var muted = inks[3];
            var fmt = palette.Left;
            // Below five screen pixels per code em, retain the shape, state
            // and handles. Keep the same threshold during inline editing.
            bool overview = canvas.Viewport.Zoom * 12 < 5 && owner.inline is not { Dirty: true } && scrub == null;
            float y = box.Top + Header;
            g.FillRectangle(paper, box);
            g.FillRectangle(bar, box.Left, box.Top, box.Width, Header);
            g.FillRectangle(state, box.Left, box.Top, 2.5f, Header);
            g.DrawLine(rule, box.Left, y, box.Right, y);
            palette.Logo(g, theme.Logo, box.Left + 6, box.Top + 3);
            if (overview && owner.inline == null)
            {
                DrawFrame();
                return;
            }
            if (!overview) g.DrawString("SLG", bold, state, new RectangleF(box.Left + 26, box.Top, 26, Header), fmt);
            float badge = folded.Length == 0 || scrub != null ? 0 : 60;
            float editMark = 0;
            if (owner.inline is { } editor)
            {
                badge = ActionWidth * 3;
                fmt = palette.Center;
                var labels = ActionWidth < 44 ? ShortActions : Actions;
                editMark = box.Width - 82 - badge >= 92 ? 36 : 12;
                float markX = ActionBox(0).Left - editMark;
                if (editMark > 12)
                    g.DrawString(editor.Dirty ? "EDIT •" : "EDIT", bold, editor.Dirty ? amber : sage,
                        new RectangleF(markX, box.Top, editMark, Header), fmt);
                else g.FillEllipse(editor.Dirty ? amber : sage, markX + 2, box.Top + 9, 5, 5);
                for (int i = 0; i < 3; i++)
                {
                    var action = ActionBox(i);
                    if (i == 2)
                    {
                        var fill = action;
                        fill.Inflate(-1, -3);
                        g.FillRectangle(HoverAction == i ? ivory : sage, fill);
                    }
                    else if (HoverAction == i) g.FillRectangle(palette.Selection, action);
                    g.DrawString(labels[i], i == 2 ? bold : ui, i == 2 ? paper : ivory, action, fmt);
                }
                if (editor.CanScrollRows)
                {
                    bool above = editor.FirstRow > 0, below = editor.HasRowsBelow;
                    var boxHint = HintBounds;
                    g.DrawString(above && below ? "↕" : above ? "↑" : "↓", bold, sage,
                        new RectangleF(boxHint.Right - editMark - 12, boxHint.Y, 12, boxHint.Height), fmt);
                    badge += 12;
                }
                fmt = palette.Left;
            }
            if (overview)
            {
                // Even at overview scales the active Run/Cancel buttons must
                // be visible. Restore detail as soon as the draft changes.
                DrawFrame();
                return;
            }
            float available = Math.Max(0, box.Width - 82 - badge - editMark);
            var caption = title;
            var captionInk = ivory;
            if (draft != null)
            {
                string hint = draft.HeaderHint;
                if (hint.Length * 5.8f > available && draft.CompactHint is { Length: > 0 } concise) hint = concise;
                if (hint.Length > 0) caption = hint;
                if (draft.HasError) captionInk = palette.Error.Accent;
                else if (draft.HasPortWarning) captionInk = palette.Warning.Accent;
            }
            else if (owner.errorCaption is { } error)
            {
                caption = error;
                captionInk = palette.Error.Accent;
            }
            else if (owner.warningCaption is { } warning)
            {
                caption = warning;
                captionInk = palette.Warning.Accent;
            }
            else if (owner.performanceCaption != null) caption = owner.performanceCaption;
            if (available >= 20) g.DrawString(scrub == null ? caption : $"{scrub.Value}   ↔   Esc cancels",
                scrub == null ? ui : bold, scrub == null ? captionInk : amber,
                new RectangleF(box.Left + 54, box.Top, available, Header), fmt);
            if (badge > 0 && owner.positionEditor == null)
            {
                fmt = palette.Right;
                g.DrawString(folded, ui, muted, new RectangleF(toggle.Left - badge, box.Top, badge - 4, Header), fmt);
            }
            float tx = toggle.Left + 12, ty = toggle.Top + Header / 2;
            g.DrawLine(glyph, tx - 4, ty, tx + 4, ty);
            if (owner.compact) g.DrawLine(glyph, tx, ty - 4, tx, ty + 4);

            float x = m_innerBounds.Left, top = m_innerBounds.Top + TextTop;
            int first = draft?.FirstRow ?? 0, offset = draft?.FirstColumn ?? 0;
            bool preview = draft == null || (!draft.Dirty && first == draft.InitialRow && offset == 0);
            int count = preview ? lines.Length : Math.Min(VisibleRows, draft!.RowTotal - first);
            var saved = g.Save();
            g.SetClip(m_innerBounds, System.Drawing.Drawing2D.CombineMode.Intersect);
            var cache = preview ? null : DraftLines.For(draft!, count);
            int start = draft?.Start ?? 0, endSelection = draft?.End ?? 0;
            int startRow = draft?.RowOf(start) ?? 0, endRow = draft?.RowOf(endSelection) ?? 0;
            for (int i = 0; i < count; i++)
            {
                int row = first + i;
                float lineY = top + i * Row;
                var line = preview ? lines[i] : cache!.Get(draft!, i, row, offset, VisibleColumns);
                if (draft != null && start != endSelection && row >= startRow && row <= endRow)
                {
                    int left = Math.Max(0, draft.Column(row, start) - offset);
                    int right = draft.Column(row, endSelection) - offset;
                    // A newline occupies one selection cell even on an empty line.
                    if (row < endRow) right++;
                    if (right > left) g.FillRectangle(palette.Selection, x + 30 + left * Cell, lineY, (right - left) * Cell, Row);
                }
                if (scrub is { } active && i == active.RowIndex)
                    g.DrawLine(glyph, x + 30 + active.Column * Cell, lineY + Row - 1,
                        x + 30 + (active.Column + active.Width) * Cell, lineY + Row - 1);
                fmt = palette.Right;
                g.DrawString(line.Number, ui, muted, new RectangleF(x, lineY, 17, Row), fmt);
                fmt = palette.Left;
                foreach (var run in line.Runs)
                    g.DrawString(run.Text, mono, inks[run.ColorIndex],
                        new PointF(x + 30 + run.Start * Cell, lineY + Row / 2), fmt);
            }
            if (draft is { CodeFocused: true } && start == endSelection)
            {
                int row = draft.RowOf(start);
                float cx = x + 30 + (draft.Column(row, start) - offset) * Cell;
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
                    fmt = palette.Center;
                    g.DrawString("No geometry to preview", ui, muted, inset, fmt);
                }
            }
            DrawFrame();

            void DrawFrame()
            {
                g.DrawRectangle(outline, box.X, box.Y, box.Width, box.Height);
                if (!owner.compact)
                    for (int n = 5; n <= 10; n += 4)
                        g.DrawLine(glyph, box.Right - n, box.Bottom - 2, box.Right - 2, box.Bottom - n);
                foreach (var param in owner.Params.Input) Port(param, true);
                foreach (var param in owner.Params.Output) Port(param, false);
                DrawSocketActions(canvas, g, palette);
                if (!overview) DrawWireTarget(canvas, g, palette);
            }

            void Port(IGH_Param param, bool input)
            {
                var attr = param.Attributes;
                var grip = input ? attr.InputGrip : attr.OutputGrip;
                bool unused = owner.IsUnused(param);
                if (!overview)
                {
                    var label = attr.Bounds;
                    label.Inflate(-6, 0);
                    if (!input && ShowPipeTypes && owner.pipeTypes.TryGetValue(param.NickName, out var type))
                    {
                        g.DrawString(type, ui, muted, new RectangleF(label.X, label.Y, TypeWidth - 4, label.Height), palette.Left);
                        label.X += TypeWidth;
                        label.Width -= TypeWidth;
                    }
                    g.DrawString(param.NickName, ui, unused ? palette.Warning.Accent : input ? muted : sage, label, input ? palette.Left : palette.Right);
                }
                g.FillEllipse(paper, grip.X - 4, grip.Y - 4, 8, 8);
                if (unused) g.FillRectangle(palette.Warning.Accent, grip.X - 2.5f, grip.Y - 2.5f, 5, 5);
                else g.FillEllipse(input ? ivory : sage, grip.X - 2.5f, grip.Y - 2.5f, 5, 5);
            }
        }

        public override void SetupTooltip(PointF point, GH_TooltipDisplayEventArgs e)
        {
            if (SocketHit(point) is { } hit)
            {
                string side = hit.Input ? "input" : "output";
                e.Title = hit.Existing ? $"Edit {side}" : $"Insert {side}";
                e.Text = hit.Existing ? "Edit the name and socket settings or remove this socket."
                    : hit.Input ? "Choose a name and an optional type guard." : "Enter an output name and expression.";
                return;
            }
            if (owner.inline == null && (toggle.Contains(point) || OnGrip(point)))
            {
                e.Title = OnGrip(point) ? "Resize SLG panel" : owner.compact ? "Expand SLG panel" : "Collapse SLG panel";
                e.Text = OnGrip(point) ? "Drag the corner to resize. Use Fit panel to code to restore automatic sizing."
                    : "Keep the existing inputs, outputs and wires.";
                return;
            }
            base.SetupTooltip(point, e);
        }

        public override GH_ObjectResponse RespondToMouseDown(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (scrub != null) return EndScrub(sender, false);
            if (e.Button == MouseButtons.Left && SocketHit(e.CanvasLocation, sender.Viewport.Zoom) is { } hit)
            {
                hoveredSocket = null;
                if (hit.Existing)
                    owner.EditPort(sender, hit.Input, (hit.Input ? owner.Params.Input : owner.Params.Output)[hit.Index]);
                else owner.EditPort(sender, hit.Input, null, hit.Index);
                return GH_ObjectResponse.Handled;
            }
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
            if (owner.compact) owner.preview = null;
            ExpireLayout();
            if (!owner.compact && owner.showGeometry) owner.ExpireSolution(true);
            owner.OnDisplayExpired(true);
            return GH_ObjectResponse.Handled;
        }

        private static bool IsNumber(Line line, int column)
        {
            foreach (var run in line.Runs)
                if (run.ColorIndex == 1 && column >= run.Start && column < run.Start + run.Text.Length &&
                    (char.IsAsciiDigit(run.Text[0]) || run.Text[0] == '.')) return true;
            return false;
        }

        public override GH_ObjectResponse RespondToMouseMove(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (scrub != null)
            {
                string previous = scrub.Value;
                scrub.Update(e.ControlX);
                if (previous != scrub.Value)
                {
                    var top = sender.Viewport.ProjectPoint(Bounds.Location);
                    var bottom = sender.Viewport.ProjectPoint(new PointF(Bounds.Right, Bounds.Top + Header));
                    sender.Invalidate(Rectangle.FromLTRB((int)Math.Floor(top.X) - 2, (int)Math.Floor(top.Y) - 2,
                        (int)Math.Ceiling(bottom.X) + 2, (int)Math.Ceiling(bottom.Y) + 2));
                }
                return GH_ObjectResponse.Handled;
            }
            if (dragStart is not PointF start)
            {
                // Handled mouse moves skip GH's generic invalidation pass.
                if (InvalidateCanvas(sender, e)) sender.Invalidate();
                if (owner.inline == null && e.Button == MouseButtons.None &&
                    (toggle.Contains(e.CanvasLocation) || OnGrip(e.CanvasLocation) ||
                        SocketHit(e.CanvasLocation, sender.Viewport.Zoom) != null))
                {
                    Cursor.Current = OnGrip(e.CanvasLocation) ? Cursors.SizeNWSE : Cursors.Hand;
                    return GH_ObjectResponse.Handled;
                }
                if (e.Button == MouseButtons.None && (Control.ModifierKeys & Keys.Alt) != 0 &&
                    !owner.compact && !owner.Locked && owner.inline == null && m_innerBounds.Contains(e.CanvasLocation))
                {
                    int row = (int)Math.Floor((e.CanvasY - m_innerBounds.Top - TextTop) / Row);
                    int col = (int)Math.Floor((e.CanvasX - m_innerBounds.Left - 30) / Cell);
                    if (row >= 0 && row < lines.Length && col >= 0 && IsNumber(lines[row], col) &&
                        NumericScrub.TryStart(owner.source, previewStart + row, row, col, previewLimit, e.ControlX) != null)
                    {
                        Cursor.Current = Cursors.SizeWE;
                        return GH_ObjectResponse.Handled;
                    }
                }
                return base.RespondToMouseMove(sender, e);
            }
            Cursor.Current = Cursors.SizeNWSE;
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
            if (SocketHit(e.CanvasLocation, sender.Viewport.Zoom) != null || EditLabel(sender, e.CanvasLocation)) return GH_ObjectResponse.Handled;
            if (!toggle.Contains(e.CanvasLocation) && !OnGrip(e.CanvasLocation) && !Control.ModifierKeys.HasFlag(Keys.Alt))
                owner.EditInline(sender, e.CanvasLocation);
            return GH_ObjectResponse.Handled;
        }
    }
}
