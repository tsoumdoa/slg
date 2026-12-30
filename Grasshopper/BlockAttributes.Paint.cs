using System.Runtime.CompilerServices;
using Grasshopper.GUI.Canvas;

namespace Slg;

public sealed partial class BlockComponent
{
    private sealed partial class BlockAttributes
    {
        // Canvas painting runs on its UI thread. One fixed palette belongs to
        // that canvas, irrespective of panel count, zoom level or DPI.
        private sealed class CanvasInk
        {
            private static readonly ConditionalWeakTable<GH_Canvas, CanvasInk> Palettes = new();
            internal static CanvasInk For(GH_Canvas canvas) => Palettes.GetValue(canvas, static c => new(c));

            private readonly List<IDisposable> resources = [];
            private T Own<T>(T resource) where T : IDisposable
            {
                resources.Add(resource);
                return resource;
            }

            internal readonly Font Mono, Ui, Bold;
            internal readonly SolidBrush Paper, HeaderBar, ActiveBar, Selection;
            internal readonly SolidBrush[] Syntax;
            internal readonly StringFormat Left, Center, Right;
            internal readonly Pen Rule, Glyph, SelectedOutline, Plus, Minus;
            internal readonly record struct Theme(SolidBrush Accent, Pen Outline, Pen Logo);
            internal readonly Theme Normal, Locked, Warning, Error;

            private CanvasInk(GH_Canvas canvas)
            {
                Mono = Own(new Font("Consolas", 12, FontStyle.Regular, GraphicsUnit.Pixel));
                Ui = Own(new Font("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Pixel));
                Bold = Own(new Font("Segoe UI", 10, FontStyle.Bold, GraphicsUnit.Pixel));
                Paper = Own(new SolidBrush(Color.FromArgb(37, 36, 33)));
                HeaderBar = Own(new SolidBrush(Color.FromArgb(48, 47, 43)));
                ActiveBar = Own(new SolidBrush(Color.FromArgb(52, 61, 41)));
                Selection = Own(new SolidBrush(Color.FromArgb(63, 78, 46)));
                // Small canvas labels and comments must also read over selected text.
                Syntax = PanelSyntax.Colors.Select((c, i) => Own(new SolidBrush(
                    i == 3 ? Color.FromArgb(194, 189, 176) : c))).ToArray();
                Rule = Own(new Pen(Color.FromArgb(74, 72, 65), .65f));
                Plus = Own(new Pen(Syntax[2], 1.1f));
                Minus = Own(new Pen(Syntax[3], 1.1f));
                Glyph = Own(new Pen(Syntax[0], 1.2f));
                SelectedOutline = Own(new Pen(Color.FromArgb(203, 236, 128), 1.5f));
                Normal = State(PanelSyntax.Colors[2], false);
                Locked = State(Color.FromArgb(190, 190, 190), false);
                Warning = State(Color.FromArgb(252, 193, 100), true);
                Error = State(Color.FromArgb(255, 165, 137), true);
                Left = Format(StringAlignment.Near);
                Center = Format(StringAlignment.Center);
                Right = Format(StringAlignment.Far);
                canvas.Disposed += OnDisposed;

                Theme State(Color accent, bool alert) => new(Own(new SolidBrush(accent)),
                    Own(new Pen(alert ? accent : Color.FromArgb(26, 25, 22), 1.5f)),
                    Own(new Pen(accent, 2.6f * MarkScale)));

                StringFormat Format(StringAlignment alignment)
                {
                    // GDI+ generic formats can share native state even through
                    // distinct managed wrappers. Never mutate that shared state.
                    using var template = StringFormat.GenericTypographic;
                    var format = Own(new StringFormat(template));
                    format.Alignment = alignment;
                    format.FormatFlags |= StringFormatFlags.NoWrap;
                    format.LineAlignment = StringAlignment.Center;
                    format.Trimming = StringTrimming.EllipsisCharacter;
                    return format;
                }
            }

            private const float MarkScale = 17f / 24;
            private readonly PointF[] chevron = new PointF[3];
            internal void Logo(Graphics g, Pen pen, float x, float y)
            {
                PointF At(int u, int v) => new(x + u * MarkScale, y + v * MarkScale);
                g.DrawLine(pen, At(5, 4), At(5, 20));
                chevron[0] = At(10, 5);
                chevron[1] = At(19, 12);
                chevron[2] = At(10, 19);
                g.DrawLines(pen, chevron);
            }

            private void OnDisposed(object? sender, EventArgs e)
            {
                if (sender is GH_Canvas canvas)
                {
                    canvas.Disposed -= OnDisposed;
                    Palettes.Remove(canvas);
                }
                foreach (var resource in resources) resource.Dispose();
                resources.Clear();
            }
        }

        // No inactive panel retains an editor, a draft or a per-zoom raster.
        private sealed class DraftLines
        {
            private static readonly ConditionalWeakTable<BlockEditor, DraftLines> Sessions = new();
            private record struct Entry(string Text, int Number, int Offset, int Limit, Line Line);
            private Entry[] entries = [];

            internal static DraftLines For(BlockEditor editor, int count)
            {
                var cache = Sessions.GetValue(editor, static _ => new());
                if (cache.entries.Length < count) Array.Resize(ref cache.entries, count);
                return cache;
            }

            internal Line Get(BlockEditor editor, int slot, int row, int offset, int limit)
            {
                string text = editor.RowText(row);
                int number = editor.Number(row);
                ref var entry = ref entries[slot];
                if (entry.Text != text || entry.Number != number || entry.Offset != offset || entry.Limit != limit)
                {
                    var line = Highlight(text[Math.Min(offset, text.Length)..].TrimEnd(), number, limit);
                    entry = new(text, number, offset, limit, line);
                }
                return entry.Line;
            }
        }
    }
}
