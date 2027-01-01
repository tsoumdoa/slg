using Rhino.Geometry;

namespace Slg;

/// <summary>Curves through equal values of a field on a rectangle, by marching squares.</summary>
internal sealed class Isolines
{
    internal const long MaxCells = 20_000_000;

    private readonly Func<Point3d, double> field;
    private readonly Delegate[] callbacks;
    private readonly Plane frame;
    private readonly int columns, rows; // of cells
    private readonly double left, bottom, stepX, stepY;
    private readonly double[] values;

    /// <summary>Sample once, then draw any number of levels.</summary>
    /// <param name="callbacks">Language functions behind the field.</param>
    internal Isolines(Func<Point3d, double> field, Rectangle3d rectangle, double size, params Delegate[] callbacks)
    {
        this.field = field;
        this.callbacks = callbacks;
        frame = rectangle.Plane;
        double width = Math.Abs(rectangle.X.T1 - rectangle.X.T0), height = Math.Abs(rectangle.Y.T1 - rectangle.Y.T0);
        if (!(width > 0 && height > 0)) throw new ArgumentException("rectangle must have a width and a height.");
        var divisions = FieldGrid.Divide(size, MaxCells, width, height);
        (columns, rows) = (divisions[0], divisions[1]);
        (stepX, stepY) = (width / columns, height / rows);
        (left, bottom) = (Math.Min(rectangle.X.T0, rectangle.X.T1), Math.Min(rectangle.Y.T0, rectangle.Y.T1));
        values = GC.AllocateUninitializedArray<double>((columns + 1) * (rows + 1));
        Work.For(rows + 1, 40 * columns, (from, to) =>
        {
            for (int y = from, at = from * (columns + 1); y < to; y++)
                for (int x = 0; x <= columns; x++)
                {
                    double value = this.field(Node(x, y));
                    values[at++] = double.IsNaN(value) ? double.PositiveInfinity : value;
                }
        }, callbacks);
    }

    private Point3d Node(int x, int y) => frame.Origin + frame.XAxis * (left + x * stepX) + frame.YAxis * (bottom + y * stepY);

    /// <summary>Joined polylines with the lower values on their left.</summary>
    internal PolyPath[] Draw(double level)
    {
        // Number the crossings row by row: first those along x, then those going up to the next row.
        var starts = new int[2 * rows + 3];
        Work.For(rows + 1, 2 * columns, (from, to) =>
        {
            for (int y = from; y < to; y++)
            {
                var row = values.AsSpan(y * (columns + 1), columns + 1);
                var above = y < rows ? values.AsSpan((y + 1) * (columns + 1), columns + 1) : row;
                int along = 0, up = 0;
                bool before = row[0] < level;
                for (int x = 0; x < row.Length; x++)
                {
                    bool here = row[x] < level;
                    if (here != before) along++;
                    if (here != above[x] < level) up++;
                    before = here;
                }
                starts[2 * y + 1] = along;
                starts[2 * y + 2] = up;
            }
        });
        for (int i = 1; i < starts.Length; i++) starts[i] += starts[i - 1];
        int count = starts[^1];
        if (count == 0) return [];
        ExpansionBudget.Reserve(count);

        var points = new Point3d[count];
        // The crossing that follows each one, and whether one comes before it. Each has a single writer.
        var next = new int[count];
        var follows = new bool[count];
        Array.Fill(next, -1);
        Work.For(rows + 1, 2 * columns + (int)(200L * count / rows), (from, to) =>
        {
            for (int y = from; y < to; y++) Link(y, level, starts, points, next, follows);
        }, callbacks);
        return Join(points, next, follows);
    }

    private void Link(int y, double level, int[] starts, Point3d[] points, int[] next, bool[] follows)
    {
        var row = values.AsSpan(y * (columns + 1), columns + 1);
        int bottom = starts[2 * y];
        if (y == rows)
        {
            for (int x = 0; x < columns; x++)
                if (row[x] < level != row[x + 1] < level) points[bottom++] = Cross(x, y, frame.XAxis * stepX, row[x], row[x + 1]);
            return;
        }

        var above = values.AsSpan((y + 1) * (columns + 1), columns + 1);
        int side = starts[2 * y + 1], top = starts[2 * y + 2];
        bool a = row[0] < level, d = above[0] < level;
        if (a != d) points[side++] = Cross(0, y, frame.YAxis * stepY, row[0], above[0]);
        for (int x = 0; x < columns; x++)
        {
            bool b = row[x + 1] < level, c = above[x + 1] < level;
            if (a == b && b == c && c == d) continue;
            // Corners a b c d run counterclockwise. Here are the crossings between them.
            int ab = bottom, bc = side, cd = top, da = side - 1;
            if (a != b) points[bottom++] = Cross(x, y, frame.XAxis * stepX, row[x], row[x + 1]);
            if (b != c) points[side++] = Cross(x + 1, y, frame.YAxis * stepY, row[x + 1], above[x + 1]);
            if (c != d) top++;
            if (a != b && b != c && c != d && d != a)
            {
                // Two opposite corners are low. The middle of the cell decides whether they connect.
                bool connected = row[x] - level + (row[x + 1] - level) + (above[x] - level) + (above[x + 1] - level) < 0;
                if (a == connected) { Follow(a ? ab : bc, a ? bc : ab); Follow(a ? cd : da, a ? da : cd); }
                else { Follow(a ? ab : da, a ? da : ab); Follow(a ? cd : bc, a ? bc : cd); }
            }
            else
            {
                // A line enters where a low corner is followed by a high one, which keeps the low side on its left.
                int from = a && !b ? ab : b && !c ? bc : c && !d ? cd : da;
                int to = !a && b ? ab : !b && c ? bc : !c && d ? cd : da;
                Follow(from, to);
            }
            (a, d) = (b, c);
        }

        void Follow(int from, int to)
        {
            next[from] = to;
            follows[to] = true;
        }

        Point3d Cross(int x, int y, Vector3d along, double v0, double v1)
        {
            var start = Node(x, y);
            return start + along * FieldGrid.Crossing(field, level, start, along, v0 - level, v1 - level, out _);
        }
    }

    private PolyPath[] Join(Point3d[] points, int[] next, bool[] follows)
    {
        // Samples exactly on the level give several crossings in one place.
        double apart = 1e-9 * (stepX + stepY);
        var paths = new List<PolyPath>();
        var line = new List<Point3d>();
        // Open lines start at the border. Only loops are left after them.
        for (int i = 0; i < next.Length; i++) if (!follows[i] && next[i] >= 0) Walk(i, false);
        for (int i = 0; i < next.Length; i++) if (next[i] >= 0) Walk(i, true);
        return [.. paths];

        void Walk(int at, bool loop)
        {
            line.Clear();
            while (at >= 0)
            {
                if (line.Count == 0 || points[at].DistanceTo(line[^1]) > apart) line.Add(points[at]);
                int after = next[at];
                next[at] = -1;
                at = after;
            }
            if (loop)
            {
                while (line.Count > 1 && line[0].DistanceTo(line[^1]) <= apart) line.RemoveAt(line.Count - 1);
                if (line.Count < 3) return;
                line.Add(line[0]);
            }
            if (line.Count > 1) paths.Add(new PolyPath([.. line]));
        }
    }
}
