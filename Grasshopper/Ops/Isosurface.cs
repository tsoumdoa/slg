using BitOperations = System.Numerics.BitOperations;
using Rhino.Geometry;

namespace Slg;

/// <summary>A closed mesh around everything below a level, by manifold dual contouring.</summary>
/// <remarks>
/// <para>Marching cubes puts vertices on the edges of the grid, so it cuts every corner of a box. A dual
/// method puts them inside the cells, where the tangent planes of the crossings meet. That keeps sharp edges
/// sharp, leaves round shapes smooth and gives even quads. Its usual weakness is edges with four faces. Here a
/// cell gets one vertex for every separate sheet that passes through it, and every quad belongs to one
/// crossing, so each edge has exactly two faces by construction.</para>
/// <para>The grid has one more layer of cells outside the bounds, without thickness, whose far nodes are always
/// outside the shape. They produce the caps.</para>
/// </remarks>
internal sealed class Isosurface
{
    internal const long MaxCells = 100_000_000;
    private const int MaxFaces = 2_000_000;
    // Values kept at a time. Everything else grows with the surface or takes one bit per sample.
    private const int SlabSamples = 1 << 20;

    /// <summary>Where the surface crosses a grid edge, from 0 to 1, and its outward direction there.</summary>
    private readonly record struct Crossing(double T, float X, float Y, float Z);

    private readonly Func<Point3d, double> field;
    private readonly double level;
    private readonly Delegate[] callbacks;
    private readonly Plane frame;
    // Cells and nodes include the outer layer.
    private readonly int[] cells = new int[3], nodes = new int[3];
    private readonly double[][] positions = new double[3][];
    private readonly double[] steps = new double[3];

    private readonly int words;
    // One bit per node, set inside the shape.
    private readonly ulong[] inside;
    // Crossings before each word of 64 nodes, for the edges along x and y that start there and for the edges
    // along z that end there.
    private readonly int[] starts;
    private Crossing[] crossings = [];
    private int count;

    /// <param name="callbacks">Language functions behind the field.</param>
    /// <returns>Null when nothing lies below the level.</returns>
    internal static PolyMesh? Extract(Func<Point3d, double> field, Box bounds, double size, double level, params Delegate[] callbacks) =>
        new Isosurface(field, bounds, size, level, callbacks).Build();

    private Isosurface(Func<Point3d, double> field, Box bounds, double size, double level, Delegate[] callbacks)
    {
        this.field = field;
        this.level = level;
        this.callbacks = callbacks;
        frame = bounds.Plane;
        Interval[] ranges = [bounds.X, bounds.Y, bounds.Z];
        double[] lengths = Array.ConvertAll(ranges, r => Math.Abs(r.T1 - r.T0));
        if (!Array.TrueForAll(lengths, l => l > 0)) throw new ArgumentException("bounds must have a width, a depth and a height.");
        var divisions = FieldGrid.Divide(size, MaxCells, lengths);
        for (int axis = 0; axis < 3; axis++)
        {
            int n = divisions[axis];
            cells[axis] = n + 2;
            nodes[axis] = n + 3;
            steps[axis] = lengths[axis] / n;
            double low = Math.Min(ranges[axis].T0, ranges[axis].T1);
            var at = positions[axis] = new double[n + 3];
            for (int i = 0; i < at.Length; i++) at[i] = low + Math.Clamp(i - 1, 0, n) * steps[axis];
        }
        words = (nodes[0] + 63) / 64;
        inside = new ulong[(long)nodes[1] * nodes[2] * words];
        starts = new int[3L * inside.Length];
    }

    private Point3d At(double x, double y, double z) => frame.Origin + frame.XAxis * x + frame.YAxis * y + frame.ZAxis * z;

    private Vector3d Axis(int axis) => axis == 0 ? frame.XAxis : axis == 1 ? frame.YAxis : frame.ZAxis;

    private bool IsOuter(int axis, int node) => node == 0 || node == nodes[axis] - 1;

    private PolyMesh? Build()
    {
        Sample();
        if (count == 0) return null;
        ExpansionBudget.Reserve(count);

        int rows = cells[1] * cells[2];
        var first = new int[rows + 1];
        Work.For(rows, 8 * words, (from, to) =>
        {
            for (int row = from; row < to; row++) first[row + 1] = Vertices(row, null, 0, null);
        });
        for (int row = 0; row < rows; row++) first[row + 1] += first[row];
        var vertices = new Point3d[first[rows]];
        var faces = new int[4 * count];
        Work.For(rows, 8 * words + (int)(300L * vertices.Length / rows), (from, to) =>
        {
            for (int row = from; row < to; row++) Vertices(row, vertices, first[row], faces);
        });
        return new PolyMesh(vertices, faces);
    }

    // Sampling and crossings --------------------------------------------------------------------------------

    private void Sample()
    {
        int width = nodes[0] - 2, depth = nodes[1] - 2, height = nodes[2] - 2;
        int layer = width * depth;
        int thickness = Math.Clamp(SlabSamples / layer, 1, height);
        // The slab starts with the last layer of the one before.
        var values = new double[(long)layer * (thickness + 1)];
        for (int z = 1; z <= height; z += thickness)
        {
            int layers = Math.Min(thickness, height + 1 - z), start = z;
            if (z > 1) Array.Copy(values, (long)layer * thickness, values, 0, layer);
            Work.For(layers * depth, 40 * width, (from, to) =>
            {
                for (int row = from; row < to; row++) SampleRow(values.AsSpan(layer + row * width, width), 1 + row % depth, start + row / depth);
            }, callbacks);

            // The outer layer on top belongs to the last slab. The one below has nothing under it.
            int end = z + layers > height ? z + layers + 1 : z + layers;
            int before = count;
            for (int row = z * nodes[1]; row < end * nodes[1]; row++)
                for (int word = 0; word < words; word++)
                    for (int axis = 0; axis < 3; axis++)
                    {
                        starts[3 * (row * words + word) + axis] = count;
                        count += BitOperations.PopCount(Crossed(axis, row, word));
                        if (count > MaxFaces)
                            throw new ArgumentException("The surface needs more than 2,000,000 faces. Use a larger size or smaller bounds.");
                    }
            if (count > crossings.Length) Array.Resize(ref crossings, Math.Max(count, 2 * crossings.Length));
            Work.For((end - z) * nodes[1], 8 * words + (int)(300L * (count - before) / ((end - z) * nodes[1])), (from, to) =>
            {
                for (int row = from; row < to; row++) CrossRow(values, start, row % nodes[1], start + row / nodes[1]);
            }, callbacks);
        }
    }

    private void SampleRow(Span<double> values, int y, int z)
    {
        var bits = inside.AsSpan((z * nodes[1] + y) * words, words);
        for (int i = 0; i < values.Length; i++)
        {
            double value = field(At(positions[0][i + 1], positions[1][y], positions[2][z])) - level;
            // A sample exactly on the level counts as outside.
            if (value < 0) bits[(i + 1) >> 6] |= 1UL << (i + 1);
            values[i] = double.IsNaN(value) ? double.PositiveInfinity : value;
        }
    }

    /// <summary>A bit for every edge with one end inside. Edges along x and y start in this row of nodes, edges
    /// along z end in it, since the layer above may not be known yet.</summary>
    private ulong Crossed(int axis, int row, int word)
    {
        ulong here = inside[row * words + word];
        if (axis == 0) return here ^ Next(row, word);
        int other = axis == 1 ? row + 1 : row - nodes[1];
        // The last row in y and the first layer are outside, like everything beyond them.
        return here ^ (other >= 0 && other < nodes[1] * nodes[2] ? inside[other * words + word] : 0);
    }

    // The same bits one node further along x.
    private ulong Next(int row, int word)
    {
        int i = row * words + word;
        return inside[i] >> 1 | (word + 1 < words ? inside[i + 1] << 63 : 0);
    }

    private int Index(int axis, int x, int row)
    {
        int word = x >> 6;
        return starts[3 * (row * words + word) + axis] + BitOperations.PopCount(Crossed(axis, row, word) & ((1UL << x) - 1));
    }

    private void CrossRow(double[] values, int slab, int y, int z)
    {
        int width = nodes[0] - 2, depth = nodes[1] - 2;
        int row = z * nodes[1] + y;
        for (int word = 0; word < words; word++)
            for (int axis = 0; axis < 3; axis++)
            {
                int index = starts[3 * (row * words + word) + axis];
                for (ulong left = Crossed(axis, row, word); left != 0; left &= left - 1)
                    crossings[index++] = Cross(axis, 64 * word + BitOperations.TrailingZeroCount(left), y, axis == 2 ? z - 1 : z);
            }

        Crossing Cross(int axis, int x, int y, int z)
        {
            int end = (axis == 0 ? x : axis == 1 ? y : z) + 1;
            // The cap lies on the bounds and faces out.
            if (IsOuter(axis, end - 1)) return Cap(1, -1);
            if (IsOuter(axis, end)) return Cap(0, 1);

            long at = (long)((z - slab + 1) * depth + y - 1) * width + x - 1;
            double v0 = values[at], v1 = values[at + (axis == 0 ? 1 : axis == 1 ? width : (long)width * depth)];
            var start = At(positions[0][x], positions[1][y], positions[2][z]);
            var along = Axis(axis) * steps[axis];
            double t = FieldGrid.Crossing(field, level, start, along, v0, v1, out double value);
            // The value is known here, so three more samples give the slope.
            var point = start + along * t;
            double h = 1e-4 * steps[axis], known = value + level;
            var slope = new Vector3d(field(point + frame.XAxis * h) - known, field(point + frame.YAxis * h) - known, field(point + frame.ZAxis * h) - known);
            double length = Math.Sqrt(slope * slope);
            return length > 0 && double.IsFinite(length)
                ? new(t, (float)(slope.X / length), (float)(slope.Y / length), (float)(slope.Z / length)) : new(t, 0, 0, 0);

            Crossing Cap(double t, float direction) => new(t, axis == 0 ? direction : 0, axis == 1 ? direction : 0, axis == 2 ? direction : 0);
        }
    }

    // Vertices and faces ------------------------------------------------------------------------------------

    /// <summary>Count the vertices in a row of cells, or place them and enter them into the faces they belong to.</summary>
    private int Vertices(int cellRow, Point3d[]? vertices, int next, int[]? faces)
    {
        int y = cellRow % cells[1], z = cellRow / cells[1], first = next;
        int row = z * nodes[1] + y;
        ReadOnlySpan<int> rows = [row, row + 1, row + nodes[1], row + nodes[1] + 1];
        for (int word = 0; word < words; word++)
        {
            ulong any = 0, all = ulong.MaxValue;
            foreach (int r in rows)
            {
                ulong low = inside[r * words + word], high = Next(r, word);
                any |= low | high;
                all &= low & high;
            }
            for (ulong active = any & ~all; active != 0; active &= active - 1)
            {
                int x = 64 * word + BitOperations.TrailingZeroCount(active);
                int corners = Corners(x, y, z);
                var sheets = CellSheets.Default[corners];
                // Two sheets that meet twice across a face would share an edge with four faces. Crossing that
                // face the other way in both cells separates them.
                if (sheets.Twice >= 0 && CellSheets.Default[Neighbor(x, y, z, sheets.Twice)].Twice == (sheets.Twice ^ 1))
                    sheets = CellSheets.Separated[corners];
                if (vertices != null) Place(x, y, z, corners, sheets, rows, vertices, next, faces!);
                next += sheets.Count;
            }
        }
        return next - first;
    }

    private int Neighbor(int x, int y, int z, int face)
    {
        int step = (face & 1) == 0 ? -1 : 1;
        // A face with two sheets has nodes inside the shape, so there is always a cell behind it.
        return (face >> 1) switch { 0 => Corners(x + step, y, z), 1 => Corners(x, y + step, z), _ => Corners(x, y, z + step) };
    }

    private int Corners(int x, int y, int z)
    {
        int corners = 0, row = z * nodes[1] + y;
        for (int c = 0; c < 8; c++)
        {
            int node = x + (c & 1), at = (row + (c >> 1 & 1) + (c >> 2) * nodes[1]) * words + (node >> 6);
            corners |= (int)(inside[at] >> node & 1) << c;
        }
        return corners;
    }

    private void Place(int x, int y, int z, int corners, CellSheets sheets, ReadOnlySpan<int> rows, Point3d[] vertices, int next, int[] faces)
    {
        Span<Vector3d> points = stackalloc Vector3d[12], normals = stackalloc Vector3d[12];
        var size = new Vector3d(positions[0][x + 1] - positions[0][x], positions[1][y + 1] - positions[1][y], positions[2][z + 1] - positions[2][z]);
        for (int sheet = 0; sheet < sheets.Count; sheet++)
        {
            int n = 0;
            for (int edge = 0; edge < 12; edge++)
            {
                if (sheets.Of[edge] != sheet) continue;
                int axis = edge >> 2, low = CellSheets.Start(edge);
                int index = Index(axis, x + (low & 1), rows[(low >> 1) + (axis == 2 ? 2 : 0)]);
                // The four cells around an edge fill the corners of its quad, counterclockwise around the axis.
                // Reverse them where the axis points into the shape.
                int corner = (edge & 3) switch { 0 => 0, 1 => 1, 3 => 2, _ => 3 };
                faces[4 * index + ((corners >> low & 1) != 0 ? corner : 3 - corner)] = next + sheet;

                var crossing = crossings[index];
                var point = new Vector3d((low & 1) * size.X, (low >> 1 & 1) * size.Y, (low >> 2) * size.Z);
                if (axis == 0) point.X = crossing.T * size.X;
                else if (axis == 1) point.Y = crossing.T * size.Y;
                else point.Z = crossing.T * size.Z;
                points[n] = point;
                normals[n++] = new Vector3d(crossing.X, crossing.Y, crossing.Z);
            }
            var at = Meet(points[..n], normals[..n], size);
            vertices[next + sheet] = At(Keep(0, x, at.X), Keep(1, y, at.Y), Keep(2, z, at.Z));
        }
    }

    // No vertex leaves the bounds, and those of a cap stay in its plane.
    private double Keep(int axis, int cell, double at)
    {
        var all = positions[axis];
        return all[cell] == all[cell + 1] ? all[cell] : Math.Clamp(all[cell] + at, all[0], all[^1]);
    }

    /// <summary>The point closest to all tangent planes, near the middle of the crossings where they leave a choice.</summary>
    private static Vector3d Meet(ReadOnlySpan<Vector3d> points, ReadOnlySpan<Vector3d> normals, Vector3d size)
    {
        var middle = Vector3d.Zero;
        foreach (var p in points) middle += p;
        middle /= points.Length;
        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        var right = Vector3d.Zero;
        for (int i = 0; i < points.Length; i++)
        {
            var n = normals[i];
            xx += n.X * n.X; xy += n.X * n.Y; xz += n.X * n.Z;
            yy += n.Y * n.Y; yz += n.Y * n.Z; zz += n.Z * n.Z;
            right += n * (n * (points[i] - middle));
        }

        // Solve along the principal directions, strongest first: one for a flat or round part, two for an edge,
        // three for a corner. Weak ones only carry noise. An edge can pass just outside a cell that has both of
        // its sides, so the point may leave the cell. Further away it would fold the mesh.
        Span<double> strength = stackalloc double[3];
        Span<Vector3d> direction = stackalloc Vector3d[3];
        Principal(xx, xy, xz, yy, yz, zz, strength, direction);
        Vector3d best = middle, sum = middle;
        for (int k = 0; k < 3 && strength[k] > 0.01 * strength[0]; k++)
        {
            sum += direction[k] * (direction[k] * right / strength[k]);
            if (Near(sum.X, size.X) && Near(sum.Y, size.Y) && Near(sum.Z, size.Z)) best = sum;
        }
        return best;

        // The outer cells have no thickness, so allow for rounding at the scale of the others.
        bool Near(double at, double length)
        {
            double slack = length > 0 ? 0.5 * length : 1e-3 * Math.Max(size.X, Math.Max(size.Y, size.Z));
            return at >= -slack && at <= length + slack;
        }
    }

    // Eigenvectors of a symmetric matrix by Jacobi rotations, strongest first.
    private static void Principal(double xx, double xy, double xz, double yy, double yz, double zz, Span<double> strength, Span<Vector3d> direction)
    {
        Vector3d x = new(1, 0, 0), y = new(0, 1, 0), z = new(0, 0, 1);
        double enough = 1e-12 * (xx + yy + zz);
        for (int sweep = 0; sweep < 12 && Math.Abs(xy) + Math.Abs(xz) + Math.Abs(yz) > enough; sweep++)
        {
            Rotate(ref xx, ref yy, ref xy, ref xz, ref yz, ref x, ref y);
            Rotate(ref xx, ref zz, ref xz, ref xy, ref yz, ref x, ref z);
            Rotate(ref yy, ref zz, ref yz, ref xy, ref xz, ref y, ref z);
        }
        (strength[0], strength[1], strength[2]) = (xx, yy, zz);
        (direction[0], direction[1], direction[2]) = (x, y, z);
        Order(strength, direction, 0, 1);
        Order(strength, direction, 1, 2);
        Order(strength, direction, 0, 1);

        static void Order(Span<double> strength, Span<Vector3d> direction, int a, int b)
        {
            if (strength[a] >= strength[b]) return;
            (strength[a], strength[b]) = (strength[b], strength[a]);
            (direction[a], direction[b]) = (direction[b], direction[a]);
        }

        // Turn the axes p and q until pq is zero. The other two entries mix.
        static void Rotate(ref double pp, ref double qq, ref double pq, ref double pr, ref double qr, ref Vector3d p, ref Vector3d q)
        {
            if (pq == 0) return;
            double theta = (qq - pp) / (2 * pq);
            double t = (theta >= 0 ? 1 : -1) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
            double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
            pp -= t * pq;
            qq += t * pq;
            pq = 0;
            (pr, qr) = (c * pr - s * qr, s * pr + c * qr);
            (p, q) = (p * c - q * s, p * s + q * c);
        }
    }
}

/// <summary>Which crossed edges of a cell belong to the same sheet of the surface, for each of the 256 ways its
/// corners can lie inside or outside.</summary>
internal sealed class CellSheets
{
    /// <summary>The sheet of each edge, or -1. Edge 4 * axis + u + 2 * v is shifted by u and v along the next two axes.</summary>
    internal sbyte[] Of { get; } = new sbyte[12];
    internal int Count { get; }
    /// <summary>A face that one sheet passes twice, or -1. Face 2 * axis + 1 is the far one. No cell has more than one.</summary>
    internal int Twice { get; } = -1;

    /// <summary>Where a face has two opposite corners inside, the shape connects them, so thin parts hold together.</summary>
    internal static readonly CellSheets[] Default = Enumerable.Range(0, 256).Select(corners => new CellSheets(corners, -1)).ToArray();
    /// <summary>The same with those corners apart on the face that a sheet would pass twice.</summary>
    internal static readonly CellSheets[] Separated = Default.Select((sheets, corners) => new CellSheets(corners, sheets.Twice)).ToArray();

    /// <summary>The corner where an edge starts. The bits of a corner are its steps along x, y and z.</summary>
    internal static int Start(int edge)
    {
        int axis = edge >> 2;
        return (edge & 1) << (axis + 1) % 3 | (edge >> 1 & 1) << (axis + 2) % 3;
    }

    private CellSheets(int corners, int apart)
    {
        var group = Enumerable.Range(0, 12).ToArray();
        for (int face = 0; face < 6; face++)
        {
            var (around, edges) = Face(face);
            int crossed = 0;
            for (int i = 0; i < 4; i++) if (Inside(around[i]) != Inside(around[(i + 1) % 4])) crossed++;
            if (crossed == 2)
            {
                int a = Array.FindIndex(edges, IsCrossed), b = Array.FindLastIndex(edges, IsCrossed);
                Join(edges[a], edges[b]);
            }
            // The surface goes around the outside corners, or around the inside ones to keep those apart.
            if (crossed == 4)
                for (int i = 0; i < 4; i++)
                    if (Inside(around[i]) == (face == apart)) Join(edges[(i + 3) % 4], edges[i]);
        }

        for (int edge = 0; edge < 12; edge++)
            Of[edge] = !IsCrossed(edge) ? (sbyte)-1 : group[edge] == edge ? (sbyte)Count++ : Of[group[edge]];
        for (int face = 0; face < 6; face++)
        {
            var edges = Face(face).Edges;
            if (face != apart && Array.TrueForAll(edges, IsCrossed) && Of[edges[0]] == Of[edges[1]] && Of[edges[1]] == Of[edges[2]]) Twice = face;
        }

        bool Inside(int corner) => (corners >> corner & 1) != 0;
        bool IsCrossed(int edge) => Inside(Start(edge)) != Inside(Start(edge) | 1 << (edge >> 2));
        // The first edge of a group stands for it.
        void Join(int a, int b)
        {
            int low = Math.Min(group[a], group[b]), high = Math.Max(group[a], group[b]);
            for (int i = 0; i < 12; i++) if (group[i] == high) group[i] = low;
        }
    }

    // The corners of a face in order, and the edge from each to the next.
    private static (int[] Corners, int[] Edges) Face(int face)
    {
        int axis = face >> 1, side = face & 1, u = (axis + 1) % 3, v = (axis + 2) % 3, at = side << axis;
        // Along u the next two axes are v and axis. Along v they are axis and u.
        return ([at, at | 1 << u, at | 1 << u | 1 << v, at | 1 << v],
            [4 * u + 2 * side, 4 * v + side + 2, 4 * u + 1 + 2 * side, 4 * v + side]);
    }
}
