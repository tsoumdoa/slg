namespace Slg;

// RichEdit owns the text, keyboard, clipboard and undo history. Only the
// completion list gets native screen pixels. GH paints every code row.
internal sealed partial class BlockEditor
{
    private string[] rows = [""];
    private int[] starts = [0];
    private string?[] expanded = [null];
    internal bool CodeFocused => code.Focused;
    private int VisibleRows => grid > 0 && rowCount > 0 && Parent is { } canvas
        ? Math.Clamp((int)(((canvas.ClientSize.Height - Top) / grid - originY) / PanelSyntax.Row), 1, rowCount)
        : rowCount;
    internal bool CanScrollRows => rows.Length > VisibleRows;
    internal bool HasRowsBelow => FirstRow + VisibleRows < rows.Length;
    internal int LongestRowColumns { get; private set; }
    internal Action? DraftChanged { get; set; }
    private int rowCount, columns, anchor;
    private float originY;
    internal int FirstRow { get; private set; }
    internal int FirstColumn { get; private set; }
    internal int RowTotal => rows.Length;
    internal int InitialRow { get; private set; }
    internal int Number(int row) => row + firstLine + 1;
    internal string RowText(int row) => expanded[row] ??= rows[row].Replace("\t", "    ");
    internal int Start => code.SelectionStart;
    internal int End => Start + code.SelectionLength;
    internal int Marker => code.MarkerStart;
    internal int MarkerEnd => Marker + Math.Max(1, code.MarkerLength);
    internal int RowOf(int index)
    {
        int i = Array.BinarySearch(starts, index);
        return i < 0 ? Math.Max(0, ~i - 1) : i;
    }
    internal int Column(int row, int index)
    {
        int length = Math.Clamp(index - starts[row], 0, rows[row].Length);
        return length + 3 * rows[row].AsSpan(0, length).Count('\t');
    }

    private void InstallCanvasInput()
    {
        // Only GH paints the inline editor. The completion list is hosted separately.
        Region = new Region(Rectangle.Empty);
        void ReadRows()
        {
            var text = Source;
            Dirty = text != baseline;
            int count = 1 + text.AsSpan().Count('\n');
            // Reuse row strings, expanded tabs and offsets while editing a line.
            if (count != rows.Length)
            {
                Array.Resize(ref rows, count);
                Array.Resize(ref starts, count);
                Array.Resize(ref expanded, count);
            }
            LongestRowColumns = 0;
            int index = 0;
            for (int i = 0; i < count; i++)
            {
                starts[i] = index;
                int end = i == count - 1 ? text.Length : text.IndexOf('\n', index);
                var line = text.AsSpan(index, end - index);
                if (rows[i] == null || !line.SequenceEqual(rows[i]))
                {
                    rows[i] = line.ToString();
                    expanded[i] = null;
                }
                if (LongestRowColumns < 96)
                    LongestRowColumns = Math.Max(LongestRowColumns, Math.Min(96, line.Length + 3 * line.Count('\t')));
                index = end + 1;
            }
        }
        ReadRows();
        tipDelay.Tick += (_, _) =>
        {
            tipDelay.Stop();
            if (Parent is { } canvas && canvasTip.Length > 0 && !choices.Visible)
                hover.Show(canvasTip, canvas, tipLocation.X + 12, tipLocation.Y + 22, 6000);
        };
        Disposed += (_, _) => tipDelay.Dispose();
        code.KeyDown += (_, _) => ClearCanvasTip();
        code.TextChanged += (_, _) =>
        {
            ReadRows();
            DraftChanged?.Invoke();
            Follow(End);
        };
        code.SelectionChanged += (_, _) =>
        {
            if (selectingOnCanvas) return;
            // A collapsed keyboard selection becomes the next shift-click anchor.
            int start = Start, end = start + code.SelectionLength;
            if (anchor != start && anchor != end) anchor = start;
            Follow(anchor == end ? start : end);
        };
        code.GotFocus += (_, _) => Parent?.Invalidate(Bounds);
        code.LostFocus += (_, _) => Parent?.Invalidate(Bounds);
    }

    internal void SetGrid(int count, int width, float top, int initialRow)
    {
        InitialRow = Math.Clamp(initialRow - firstLine, 0, rows.Length - 1);
        if (rowCount == 0) FirstRow = InitialRow;
        rowCount = Math.Max(1, count);
        columns = Math.Max(1, width);
        originY = top;
    }

    private void Follow(int index)
    {
        if (rowCount == 0 || placing || IsDisposed) return;
        int row = RowOf(index), col = Column(row, index);
        int visibleRows = VisibleRows, visibleColumns = columns;
        // A growing panel may extend past the canvas. Scroll the draft within
        // the visible area without moving the block or panning the document.
        if (grid > 0 && Parent is { } canvas)
        {
            float right = (canvas.ClientSize.Width - Left) / grid;
            visibleColumns = Math.Clamp((int)((right - 32) / PanelSyntax.Cell), 1, columns);
        }
        // Undo can replace a scrolled draft with a much shorter one and
        // leave its caret at EOF. Reveal the entire line when it fits.
        if (rows[row].Length < visibleColumns && Column(row, starts[row] + rows[row].Length) < visibleColumns)
            FirstColumn = 0;
        FirstRow = Math.Clamp(FirstRow, Math.Max(0, row - visibleRows + 1), Math.Min(row, Math.Max(0, rows.Length - visibleRows)));
        FirstColumn = Math.Clamp(FirstColumn, Math.Max(0, col - visibleColumns + 1), col);
        Parent?.Invalidate(Bounds);
    }

    internal void ScrollRows(int delta)
    {
        ClearCanvasTip();
        HideChoices();
        int next = Math.Clamp(FirstRow + delta, 0, Math.Max(0, rows.Length - VisibleRows));
        if (next == FirstRow) return;
        FirstRow = next;
        Parent?.Invalidate(Bounds);
    }

    private int IndexAt(PointF local, bool hoverToken = false)
    {
        int visible = (int)Math.Floor((local.Y - originY) / PanelSyntax.Row);
        int row = FirstRow + visible;
        if (hoverToken && (visible < 0 || visible >= rowCount || row >= rows.Length || local.X < 30)) return -1;
        row = Math.Clamp(row, 0, rows.Length - 1);
        float target = FirstColumn + (local.X - 30) / PanelSyntax.Cell;
        int col = 0, index = 0;
        foreach (char c in rows[row])
        {
            int size = c == '\t' ? 4 : 1;
            // Clicks snap to the nearest caret, hover belongs to the whole glyph cell.
            if (target < col + (hoverToken ? size : size / 2f)) break;
            col += size;
            index++;
        }
        return hoverToken && index == rows[row].Length ? -1 : starts[row] + index;
    }

    private bool placing, selectingOnCanvas;
    internal void PlaceCaret(PointF local)
    {
        // The initial click must never scroll the saved preview, even on
        // its final partially visible row or a folded panel.
        placing = true;
        try
        {
            local.Y = Math.Clamp(local.Y, originY, originY + rowCount * PanelSyntax.Row - 1);
            CanvasSelect(local, false);
        }
        finally { placing = false; }
    }

    internal void CanvasSelect(PointF local, bool extend, bool word = false)
    {
        HideChoices();
        ClearCanvasTip();
        code.Focus();
        int index = IndexAt(local);
        if (!extend) anchor = index;
        if (word)
        {
            var text = Source;
            while (anchor > 0 && (char.IsLetterOrDigit(text[anchor - 1]) || text[anchor - 1] == '_')) anchor--;
            while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_')) index++;
        }
        anchor = Math.Min(anchor, code.TextLength);
        // SelectionStart always reports the lower endpoint. During a backwards
        // drag we need to follow the moving endpoint only, never the anchor.
        selectingOnCanvas = true;
        try { code.SelectFrom(anchor, index); }
        finally { selectingOnCanvas = false; }
        Follow(index);
    }

    internal void CanvasHover(PointF local, Point location)
    {
        var hint = local.X < 25 ? status.Text + "\n" + header.Text :
            TypeAt(IndexAt(local, hoverToken: true), false) is { } item ? DescribeHint(item) : "";
        if (hint == canvasTip) return;
        ClearCanvasTip();
        canvasTip = hint;
        tipLocation = location;
        if (hint.Length > 0) tipDelay.Start();
    }

    private readonly System.Windows.Forms.Timer tipDelay = new() { Interval = 450 };
    private Point tipLocation;
    internal void ClearCanvasTip()
    {
        if (canvasTip.Length == 0) return;
        canvasTip = "";
        tipDelay.Stop();
        if (Parent != null) hover.Hide(Parent);
    }

    private string canvasTip = "";

    private Point MenuAnchor()
    {
        if (toolbar != 0) return code.GetPositionFromCharIndex(Start);
        int row = RowOf(Start);
        return Point.Round(new PointF((30 + (Column(row, Start) - FirstColumn) * PanelSyntax.Cell) * grid - code.Left,
            (originY + (row - FirstRow) * PanelSyntax.Row) * grid - code.Top));
    }
}
