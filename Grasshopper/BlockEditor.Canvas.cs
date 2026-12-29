namespace Slg;

// RichEdit owns the text, keyboard, clipboard and undo history. Only the
// completion list gets native screen pixels. GH paints every code row.
internal sealed partial class BlockEditor
{
    private string[] rows = [""];
    private int[] starts = [0];
    private int rowCount, columns, anchor;
    private float originY;
    internal int FirstRow { get; private set; }
    internal int FirstColumn { get; private set; }
    internal int RowTotal => rows.Length;
    internal int InitialRow { get; private set; }
    internal int Number(int row) => row + firstLine + 1;
    internal string RowText(int row) => rows[row].Replace("\t", "    ");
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
        void Clip() => Region = new Region(choices.Visible ? choices.Bounds : Rectangle.Empty);
        choices.VisibleChanged += (_, _) => Clip();

        Clip();
        void ReadRows()
        {
            rows = Source.Split('\n');
            starts = new int[rows.Length];
            for (int i = 1; i < rows.Length; i++) starts[i] = starts[i - 1] + rows[i - 1].Length + 1;
        }
        ReadRows();
        tipDelay.Tick += (_, _) =>
        {
            tipDelay.Stop();
            if (Parent is { } canvas && canvasTip.Length > 0 && !choices.Visible)
                hover.Show(canvasTip, canvas, tipLocation.X + 12, tipLocation.Y + 22, 2500);
        };
        Disposed += (_, _) => tipDelay.Dispose();
        code.KeyDown += (_, _) => ClearCanvasTip();
        code.TextChanged += (_, _) => { ReadRows(); Follow(End); };
        code.SelectionChanged += (_, _) => Follow(End);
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
        FirstRow = Math.Clamp(FirstRow, Math.Max(0, row - rowCount + 1), row);
        FirstColumn = Math.Clamp(FirstColumn, Math.Max(0, col - columns + 1), col);
        Parent?.Invalidate(Bounds);
    }

    internal void ScrollRows(int delta)
    {
        ClearCanvasTip();
        HideChoices();
        FirstRow = Math.Clamp(FirstRow + delta, 0, Math.Max(0, rows.Length - rowCount));
        Parent?.Invalidate(Bounds);
    }

    private int IndexAt(PointF local)
    {
        int row = Math.Clamp(FirstRow + (int)Math.Floor((local.Y - originY) / PanelSyntax.Row), 0, rows.Length - 1);
        float target = FirstColumn + (local.X - 30) / PanelSyntax.Cell;
        int col = 0, index = 0;
        foreach (char c in rows[row])
        {
            int size = c == '\t' ? 4 : 1;
            if (target < col + size / 2f) break;
            col += size;
            index++;
        }
        return starts[row] + index;
    }

    private bool placing;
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
        code.Select(Math.Min(anchor, index), Math.Abs(index - anchor));
        Follow(index);
    }

    internal void CanvasHover(PointF local, Point location)
    {
        var hint = local.X < 25 ? status.Text + "\n" + header.Text :
            TypeAt(IndexAt(local), false) is { } item ? DescribeHint(item) : "";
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
