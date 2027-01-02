using Rhino.Geometry;

namespace Slg;

/// <summary>
/// Fills closed planar outlines with a constrained Delaunay triangulation, which avoids thin triangles where
/// it can. Corners are rounded to a grid of 2^28 steps across the outlines, so that every decision is exact in
/// whole numbers. Outlines may touch, overlap or cross themselves: a place is inside when an odd number of
/// them surrounds it.
/// </summary>
internal sealed class PolygonFill
{
    private const long Steps = 1L << 28;
    // Points this close are one. That is far more than the rounding, so a triangle can only be flat along
    // its longest side, and far less than a model tolerance.
    private const long Near = 8;
    private const byte Fixed = 1, Toggles = 2; // flags of an edge: it must stay, and it divides inside from outside

    // A side is a triangle times three plus the corner it starts from, counterclockwise.
    private int[] corners = new int[192], twins = new int[192];
    private byte[] flags = new byte[192];
    private int count;
    private readonly List<(long X, long Y)> grid = [];
    private readonly List<Point2d> positions = [];
    private readonly List<int> leaving = []; // one side that starts at each vertex
    private readonly Stack<int> doubtful = new();
    private readonly Dictionary<(long, long), int> cells = []; // vertices by position. Each cell has room for one
    private double scale;
    private Point2d low;

    internal static PolyMesh Of(PlanarRegion[] outlines, double tolerance)
    {
        if (outlines.Length == 0) throw new ArgumentException("triangulate needs at least one outline.");
        var plane = outlines[0];
        int total = outlines.Sum(o => o.Corners.Length);
        ExpansionBudget.Check(2L * total);
        var rings = new Point2d[outlines.Length][];
        for (int i = 0; i < rings.Length; i++)
        {
            var outline = outlines[i];
            rings[i] = new Point2d[outline.Corners.Length];
            for (int k = 0; k < rings[i].Length; k++)
            {
                var point = outline.At(outline.Corners[k].X, outline.Corners[k].Y);
                if (Math.Abs((point - plane.Plane.Origin) * plane.Plane.ZAxis) > tolerance)
                    throw new ArgumentException($"Outline {i} is not in the plane of outline 0.");
                rings[i][k] = plane.Coordinates(point);
            }
        }
        return new PolygonFill().Run(plane, rings);
    }

    private PolyMesh Run(PlanarRegion plane, Point2d[][] rings)
    {
        low = rings[0][0];
        var high = low;
        foreach (var ring in rings)
            foreach (var p in ring)
            {
                low = new(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y));
                high = new(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y));
            }
        scale = Steps / Math.Max(high.X - low.X, high.Y - low.Y);

        // Two triangles far around everything.
        foreach (var (x, y) in new[] { (-Steps, -Steps), (2 * Steps, -Steps), (2 * Steps, 2 * Steps), (-Steps, 2 * Steps) })
        {
            grid.Add((x, y));
            positions.Add(default);
            leaving.Add(0);
        }
        Set(0, 0, 1, 2);
        Set(1, 0, 2, 3);
        count = 2;
        for (int side = 0; side < 6; side++) twins[side] = -1;
        Link(2, 3);

        var segments = new Stack<(int From, int To, bool Toggles)>();
        foreach (var ring in rings)
        {
            // Spread the points evenly from coarse to fine by counting with the binary digits reversed. In their
            // own order every point of a round outline would change most triangles. Each starts next to an earlier one.
            var ids = new int[ring.Length];
            ids[0] = Insert(ring[0], leaving[0]);
            int digits = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)ring.Length);
            for (int k = 1; k < 1 << digits; k++)
            {
                int i = 0;
                for (int digit = 0; digit < digits; digit++) i |= (k >> digit & 1) << digits - 1 - digit;
                if (i < ring.Length) ids[i] = Insert(ring[i], leaving[ids[i & i - 1]]);
            }
            for (int i = 0; i < ids.Length; i++) segments.Push((ids[i], ids[(i + 1) % ids.Length], true));
        }
        while (segments.TryPop(out var s)) if (s.From != s.To) Connect(s.From, s.To, s.Toggles, segments);

        // Spread from the outside and change sides at every outline.
        var inside = new sbyte[count]; // 0 unknown, 1 inside, -1 outside
        var queue = new Stack<int>();
        queue.Push(leaving[0] / 3);
        inside[leaving[0] / 3] = -1;
        while (queue.TryPop(out int triangle))
            for (int side = 3 * triangle; side < 3 * triangle + 3; side++)
            {
                int other = twins[side] / 3;
                if (twins[side] < 0 || inside[other] != 0) continue;
                inside[other] = (flags[side] & Toggles) != 0 ? (sbyte)-inside[triangle] : inside[triangle];
                queue.Push(other);
            }
        RemoveSlivers(inside);
        var faces = new List<int>(4 * count);
        for (int i = 0; i < 3 * count; i += 3)
            if (inside[i / 3] > 0) faces.AddRange([corners[i], corners[i + 1], corners[i + 2], corners[i + 2]]);
        if (faces.Count == 0) throw new ArgumentException("The outlines cancel each other out, so there is nothing to fill.");
        var points = new Point3d[positions.Count];
        for (int i = 4; i < points.Length; i++) points[i] = plane.At(positions[i].X, positions[i].Y);
        return MeshShaping.Compact(points, [.. faces], null);
    }

    private static int After(int side) => side % 3 == 2 ? side - 2 : side + 1;
    private static int Before(int side) => side % 3 == 0 ? side + 2 : side - 1;

    private void Set(int triangle, int a, int b, int c)
    {
        int side = 3 * triangle;
        (corners[side], corners[side + 1], corners[side + 2]) = (a, b, c);
        (leaving[a], leaving[b], leaving[c]) = (side, side + 1, side + 2);
        flags[side] = flags[side + 1] = flags[side + 2] = 0;
    }

    private void Link(int side, int twin, byte flag = 0)
    {
        twins[side] = twin;
        flags[side] = flag;
        if (twin < 0) return;
        twins[twin] = side;
        flags[twin] = flag;
    }

    /// <summary>The vertex at this position, new or not.</summary>
    private int Insert(Point2d position, int start)
    {
        long x = (long)Math.Round((position.X - low.X) * scale), y = (long)Math.Round((position.Y - low.Y) * scale);
        var p = (x, y);
        for (long i = -1; i <= 1; i++)
            for (long j = -1; j <= 1; j++)
                if (cells.TryGetValue(((x >> 3) + i, (y >> 3) + j), out int near) && Math.Abs(grid[near].X - x) < Near && Math.Abs(grid[near].Y - y) < Near)
                    return near;
        int side = Locate(p, start);
        int vertex = grid.Count;
        cells[(x >> 3, y >> 3)] = vertex;
        grid.Add(p);
        positions.Add(position);
        leaving.Add(0);
        if (3 * (count + 2) > corners.Length)
        {
            Array.Resize(ref corners, 2 * corners.Length);
            Array.Resize(ref twins, corners.Length);
            Array.Resize(ref flags, corners.Length);
        }

        int t = side / 3, ab = side, bc = After(side), ca = Before(side);
        int a = corners[ab], b = corners[bc], c = corners[ca];
        var (bcTwin, bcFlag, caTwin, caFlag) = (twins[bc], flags[bc], twins[ca], flags[ca]);
        if (Turn(grid[a], grid[b], p) != 0)
        {
            // Inside: three triangles around the new vertex.
            var (abTwin, abFlag) = (twins[ab], flags[ab]);
            int u = count++, v = count++;
            Set(t, a, b, vertex);
            Set(u, b, c, vertex);
            Set(v, c, a, vertex);
            Link(3 * t, abTwin, abFlag);
            Link(3 * u, bcTwin, bcFlag);
            Link(3 * v, caTwin, caFlag);
            Link(3 * t + 1, 3 * u + 2);
            Link(3 * u + 1, 3 * v + 2);
            Link(3 * v + 1, 3 * t + 2);
            doubtful.Push(3 * t);
            doubtful.Push(3 * u);
            doubtful.Push(3 * v);
        }
        else
        {
            // On an edge: divide the triangles on both sides of it.
            int ba = twins[ab], s = ba / 3, ad = After(ba), db = Before(ba), d = corners[db];
            byte flag = flags[ab];
            var (adTwin, adFlag, dbTwin, dbFlag) = (twins[ad], flags[ad], twins[db], flags[db]);
            int u = count++, v = count++;
            Set(t, b, c, vertex);
            Set(u, c, a, vertex);
            Set(s, a, d, vertex);
            Set(v, d, b, vertex);
            Link(3 * t, bcTwin, bcFlag);
            Link(3 * u, caTwin, caFlag);
            Link(3 * s, adTwin, adFlag);
            Link(3 * v, dbTwin, dbFlag);
            Link(3 * t + 1, 3 * u + 2);
            Link(3 * u + 1, 3 * s + 2, flag);
            Link(3 * s + 1, 3 * v + 2);
            Link(3 * v + 1, 3 * t + 2, flag);
            doubtful.Push(3 * t);
            doubtful.Push(3 * u);
            doubtful.Push(3 * s);
            doubtful.Push(3 * v);
        }
        Flip(vertex);
        return vertex;
    }

    // Turn the diagonal of two triangles while the corner across lies in the circle of the new one.
    private void Flip(int vertex)
    {
        while (doubtful.TryPop(out int side))
        {
            int twin = twins[side];
            if (twin < 0 || (flags[side] & Fixed) != 0) continue;
            if (InCircle(grid[corners[side]], grid[corners[After(side)]], grid[vertex], grid[corners[Before(twin)]]) <= 0) continue;
            Swap(side);
            doubtful.Push(side / 3 * 3);
            doubtful.Push(twin / 3 * 3);
        }
    }

    // Replace the edge between two triangles by the one between their other corners. That corner of the
    // first triangle comes last in both.
    private void Swap(int side)
    {
        int twin = twins[side], t = side / 3, s = twin / 3;
        int bc = After(side), ca = Before(side), ad = After(twin), db = Before(twin);
        int a = corners[side], b = corners[bc], c = corners[ca], d = corners[db];
        var (bcTwin, bcFlag, caTwin, caFlag) = (twins[bc], flags[bc], twins[ca], flags[ca]);
        var (adTwin, adFlag, dbTwin, dbFlag) = (twins[ad], flags[ad], twins[db], flags[db]);
        Set(t, a, d, c);
        Set(s, d, b, c);
        Link(3 * t, adTwin, adFlag);
        Link(3 * t + 1, 3 * s + 2);
        Link(3 * t + 2, caTwin, caFlag);
        Link(3 * s, dbTwin, dbFlag);
        Link(3 * s + 1, bcTwin, bcFlag);
    }

    // Points along a straight side are only on one line before rounding. Triangles between them have no
    // area and a meaningless normal. Turn their long side away, or drop them where it is the outline.
    private void RemoveSlivers(sbyte[] inside)
    {
        var queue = new Stack<int>();
        for (int i = 0; i < count; i++) if (inside[i] > 0) queue.Push(i);
        for (int steps = 0; steps < 20 * count && queue.TryPop(out int triangle); steps++)
        {
            if (inside[triangle] < 0 || Sliver(triangle) is var side && side < 0) continue;
            // In a row of them, begin where the long side meets a proper triangle or the outline.
            while (inside[twins[side] / 3] > 0 && Sliver(twins[side] / 3) is var next and >= 0 && next != twins[side]) side = next;
            int other = twins[side] / 3;
            queue.Push(triangle);
            queue.Push(side / 3);
            if (inside[other] < 0) { inside[side / 3] = -1; continue; }
            Swap(side);
            queue.Push(other);
        }
    }

    /// <summary>The longest side of a triangle without an area, or -1 for a proper one.</summary>
    private int Sliver(int triangle)
    {
        int longest = -1;
        double squared = 0;
        for (int s = 3 * triangle; s < 3 * triangle + 3; s++)
        {
            Point2d p = positions[corners[s]], q = positions[corners[After(s)]];
            double l = (q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y);
            if (l > squared) (longest, squared) = (s, l);
        }
        Point2d a = positions[corners[longest]], b = positions[corners[After(longest)]], c = positions[corners[Before(longest)]];
        return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) > 1.5 / scale * Math.Sqrt(squared) ? -1 : longest;
    }

    /// <summary>A side of the triangle that contains a point, and the one it lies on if there is one.</summary>
    private int Locate((long X, long Y) p, int start)
    {
        int side = start / 3 * 3;
        for (int steps = 0; steps < 3 * count + 10; steps++)
        {
            int cross = -1, on = side;
            // Begin with another corner each time, which keeps the walk from going in circles.
            for (int k = 0; k < 3; k++)
            {
                int s = side / 3 * 3 + (k + steps) % 3;
                int turn = Turn(grid[corners[s]], grid[corners[After(s)]], p);
                if (turn < 0) { cross = s; break; }
                if (turn == 0) on = s;
            }
            if (cross < 0) return on;
            side = twins[cross];
        }
        throw new ArgumentException("These outlines could not be filled.");
    }

    /// <summary>Make the line between two vertices an edge. What it meets on the way splits it.</summary>
    private void Connect(int from, int to, bool toggles, Stack<(int, int, bool)> segments)
    {
        var (p, q) = (grid[from], grid[to]);
        // Find the triangle through which the line leaves.
        int side = leaving[from], start = side;
        while (true)
        {
            int next = corners[After(side)], other = corners[Before(side)];
            if (next == to) { Mark(side, toggles); return; }
            int turn = Turn(p, q, grid[next]);
            if (turn == 0 && Ahead(p, q, grid[next]))
            {
                Mark(side, toggles);
                segments.Push((next, to, toggles));
                return;
            }
            if (turn < 0 && Turn(p, q, grid[other]) > 0) break;
            side = twins[Before(side)];
            if (side == start) throw new ArgumentException("These outlines could not be filled.");
        }

        // Collect the crossed triangles and the corners on both sides of the line.
        var crossed = new List<int> { side / 3 };
        List<int> left = [from, corners[Before(side)]], right = [from, corners[After(side)]];
        int edge = After(side), end;
        while (true)
        {
            if ((flags[edge] & Fixed) != 0) { Cross(from, to, toggles, edge, segments); return; }
            int twin = twins[edge];
            crossed.Add(twin / 3);
            end = corners[Before(twin)];
            int turn = Turn(p, q, grid[end]);
            if (turn == 0) break;
            (turn > 0 ? left : right).Add(end);
            edge = turn > 0 ? After(twin) : Before(twin);
        }
        left.Add(end);
        left.Reverse();
        right.Add(end);

        // The outline of these triangles stays, with its neighbors and flags.
        var gone = new HashSet<int>(crossed);
        var outline = new Dictionary<(int, int), (int Twin, byte Flag)>();
        foreach (int triangle in crossed)
            for (int s = 3 * triangle; s < 3 * triangle + 3; s++)
                outline[(corners[s], corners[After(s)])] = (gone.Contains(twins[s] / 3) ? -1 : twins[s], flags[s]);
        var made = new Dictionary<(int, int), int>();
        int free = 0;
        Fill(right, 0, right.Count - 1);
        Fill(left, 0, left.Count - 1);
        Mark(made[(from, end)], toggles);
        if (end != to) segments.Push((end, to, toggles));

        // Fill a chain of corners, which runs counterclockwise around the area between it and its closing line.
        void Fill(List<int> chain, int lower, int upper)
        {
            if (upper - lower < 2) return;
            int a = chain[lower], b = chain[upper], best = -1;
            for (int i = lower + 1; i < upper; i++)
                if (Turn(grid[a], grid[chain[i]], grid[b]) > 0
                    && (best < 0 || InCircle(grid[a], grid[chain[best]], grid[b], grid[chain[i]]) > 0)) best = i;
            if (best < 0) throw new ArgumentException("These outlines could not be filled.");
            int triangle = crossed[free++];
            Set(triangle, a, chain[best], b);
            for (int s = 3 * triangle; s < 3 * triangle + 3; s++)
            {
                var (u, v) = (corners[s], corners[After(s)]);
                if (!outline.TryGetValue((u, v), out var old)) old = (-1, 0);
                made[(u, v)] = s;
                Link(s, made.TryGetValue((v, u), out int twin) ? twin : old.Twin, old.Flag);
            }
            Fill(chain, lower, best);
            Fill(chain, best, upper);
        }
    }

    // Two outlines cross. Both continue from a new vertex there.
    private void Cross(int from, int to, bool toggles, int edge, Stack<(int, int, bool)> segments)
    {
        ExpansionBudget.Check(2L * grid.Count);
        int a = corners[edge], b = corners[After(edge)];
        bool other = (flags[edge] & Toggles) != 0;
        double before = Math.Abs(Area(grid[a], grid[b], grid[from])), after = Math.Abs(Area(grid[a], grid[b], grid[to]));
        double t = before / (before + after);
        Point2d p = positions[from], q = positions[to];
        Link(edge, twins[edge]);
        int vertex = Insert(new(p.X + t * (q.X - p.X), p.Y + t * (q.Y - p.Y)), edge);
        segments.Push((a, vertex, other));
        segments.Push((vertex, b, other));
        segments.Push((from, vertex, toggles));
        segments.Push((vertex, to, toggles));
    }

    // Two outlines along the same edge cancel each other out.
    private void Mark(int side, bool toggles)
    {
        flags[side] |= Fixed;
        if (toggles) flags[side] ^= Toggles;
        flags[twins[side]] = flags[side];
    }

    private static bool Ahead((long X, long Y) from, (long X, long Y) to, (long X, long Y) p) =>
        (to.X - from.X) * (p.X - from.X) + (to.Y - from.Y) * (p.Y - from.Y) > 0;

    // Differences stay below 2^30, so this cannot exceed a long and the circle test fits 128 bits.
    private static long Area((long X, long Y) a, (long X, long Y) b, (long X, long Y) p) =>
        (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    /// <summary>1 when p lies to the left of the line from a to b, 0 on it, -1 to the right.</summary>
    private static int Turn((long X, long Y) a, (long X, long Y) b, (long X, long Y) p) => Math.Sign(Area(a, b, p));

    /// <summary>1 when p lies inside the circle through a, b and c, which run counterclockwise.</summary>
    private static int InCircle((long X, long Y) a, (long X, long Y) b, (long X, long Y) c, (long X, long Y) p)
    {
        long ax = a.X - p.X, ay = a.Y - p.Y, bx = b.X - p.X, by = b.Y - p.Y, cx = c.X - p.X, cy = c.Y - p.Y;
        long a2 = ax * ax + ay * ay, b2 = bx * bx + by * by, c2 = cx * cx + cy * cy;
        long bc = bx * cy - by * cx, ca = cx * ay - cy * ax, ab = ax * by - ay * bx;
        double value = (double)a2 * bc + (double)b2 * ca + (double)c2 * ab;
        double bound = 1e-15 * ((double)a2 * Math.Abs(bc) + (double)b2 * Math.Abs(ca) + (double)c2 * Math.Abs(ab));
        return Math.Abs(value) > bound ? Math.Sign(value) : Int128.Sign((Int128)a2 * bc + (Int128)b2 * ca + (Int128)c2 * ab);
    }
}
