using Rhino.Geometry;

namespace Slg;

/// <summary>The area that a list of outlines in one plane describes together. A place belongs to it when an odd
/// number of outlines surround it, so a hole is one more outline inside. Its SLG type is Curve[].</summary>
internal sealed class OutlineSet
{
    private Index? index;

    internal Plane Plane { get; }
    /// <summary>In plane coordinates, without repeating the first corner. Each runs counterclockwise.</summary>
    internal Point2d[][] Outlines { get; }
    internal bool IsEmpty => Outlines.Length == 0;

    private OutlineSet(Plane plane, Point2d[][] outlines) => (Plane, Outlines) = (plane, outlines);

    internal static object? From(object value)
    {
        var items = value as object[] ?? [value];
        if (items.Length == 0) return new OutlineSet(Plane.WorldXY, []);
        var parts = new PlanarRegion[items.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (items[i] is object[] || PlanarRegion.From(items[i]) is not { } part) return null;
            parts[i] = part;
        }
        var plane = parts[0].Plane;
        double size = Array.ConvertAll(parts, p => Outline.Distance(p.Max, p.Min)).Max();
        return new OutlineSet(plane, Array.ConvertAll(parts, p => Move(p.Corners, p.Plane, plane, size)));
    }

    internal static OutlineSet Of(Plane plane, Point2d[] corners) => new(plane, [corners]);

    /// <summary>The outlines in the coordinates of another region.</summary>
    internal Point2d[][] In(OutlineSet other)
    {
        if (IsEmpty || SamePlane(Plane, other.Plane)) return Outlines;
        double size = Math.Max(Size(), other.Size());
        return Array.ConvertAll(Outlines, o => Move(o, Plane, other.Plane, size));
    }

    private double Size() => Outlines.Max(Outline.Size);

    private static bool SamePlane(Plane a, Plane b) => a.Origin == b.Origin && a.XAxis == b.XAxis && a.YAxis == b.YAxis;

    private static Point2d[] Move(Point2d[] outline, Plane from, Plane to, double size)
    {
        if (SamePlane(from, to)) return outline;
        return Array.ConvertAll(outline, p => Drop(from.Origin + from.XAxis * p.X + from.YAxis * p.Y, to, 1e-6 * size));
    }

    /// <summary>Plane coordinates of a point that has to lie in the plane.</summary>
    internal static Point2d Drop(Point3d point, Plane plane, double tolerance)
    {
        var offset = point - plane.Origin;
        // Coordinates far from the world origin carry rounding noise of their own.
        double noise = 1e-14 * (Math.Abs(point.X) + Math.Abs(point.Y) + Math.Abs(point.Z));
        if (Math.Abs(offset * plane.ZAxis) > tolerance + noise) throw new ArgumentException("All outlines must lie in one plane.");
        return new(offset * plane.XAxis, offset * plane.YAxis);
    }

    internal Point3d At(double x, double y) => Plane.Origin + Plane.XAxis * x + Plane.YAxis * y;

    internal PolyPath Path(Point2d[] outline)
    {
        var points = new Point3d[outline.Length + 1];
        for (int i = 0; i < outline.Length; i++) points[i] = At(outline[i].X, outline[i].Y);
        points[^1] = points[0];
        return new(points);
    }

    internal PolyPath[] Paths(Point2d[][] outlines) => Array.ConvertAll(outlines, Path);

    /// <summary>The same area in outlines that neither cross themselves nor each other, holes clockwise.</summary>
    internal Point2d[][] Clean(double tolerance) => Outlines is [] || Outlines is [var single] && Outline.IsConvex(single) ? Outlines
        : new Arrangement(Outlines, [], [], tolerance).Outlines(static (a, _) => (a & 1) != 0);

    /// <summary>Whether a point belongs to the area once it is dropped onto the plane. The outline itself does.</summary>
    internal bool Contains(Point3d point, double tolerance)
    {
        if (IsEmpty) return false;
        var offset = point - Plane.Origin;
        return (index ??= new Index(Outlines, tolerance)).Contains(offset * Plane.XAxis, offset * Plane.YAxis);
    }

    // The edges that reach into each of many level strips, so a question only looks at the edges beside it.
    private sealed class Index
    {
        private readonly double tolerance, low, high, scale;
        private readonly int[] start;
        private readonly Line2[] edges;

        private readonly record struct Line2(double Ax, double Ay, double Bx, double By);

        internal Index(Point2d[][] outlines, double tolerance)
        {
            this.tolerance = tolerance;
            low = outlines.Min(o => o.Min(p => p.Y)) - tolerance;
            high = outlines.Max(o => o.Max(p => p.Y)) + tolerance;
            var all = new List<Line2>();
            double climb = 0;
            foreach (var outline in outlines)
                for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
                {
                    all.Add(new(outline[j].X, outline[j].Y, outline[i].X, outline[i].Y));
                    climb += Math.Abs(outline[i].Y - outline[j].Y);
                }
            // Tall edges lie in many strips. Fewer strips keep the lists together within a few times the edges.
            int strips = (int)Math.Clamp(4 * all.Count * (high - low) / (climb + (high - low)), 1, all.Count);
            scale = strips / (high - low);
            start = new int[strips + 1];
            foreach (var e in all)
                for (int s = Strip(Math.Min(e.Ay, e.By) - tolerance); s <= Strip(Math.Max(e.Ay, e.By) + tolerance); s++) start[s + 1]++;
            for (int s = 0; s < strips; s++) start[s + 1] += start[s];
            edges = new Line2[start[strips]];
            var filled = new int[strips];
            foreach (var e in all)
                for (int s = Strip(Math.Min(e.Ay, e.By) - tolerance); s <= Strip(Math.Max(e.Ay, e.By) + tolerance); s++)
                    edges[start[s] + filled[s]++] = e;
        }

        private int Strip(double y) => Math.Clamp((int)((y - low) * scale), 0, start.Length - 2);

        internal bool Contains(double x, double y)
        {
            if (!(y >= low && y <= high)) return false;
            int s = Strip(y);
            bool inside = false;
            for (int i = start[s]; i < start[s + 1]; i++)
            {
                ref var e = ref edges[i];
                if (e.Ax + tolerance < x && e.Bx + tolerance < x) continue;
                if (e.Ay > y != e.By > y && x < (e.Bx - e.Ax) * (y - e.Ay) / (e.By - e.Ay) + e.Ax) inside = !inside;
                if (e.Ax - tolerance > x && e.Bx - tolerance > x) continue;
                double dx = e.Bx - e.Ax, dy = e.By - e.Ay, squared = dx * dx + dy * dy;
                double t = squared > 0 ? Math.Clamp(((x - e.Ax) * dx + (y - e.Ay) * dy) / squared, 0, 1) : 0;
                double offX = e.Ax + t * dx - x, offY = e.Ay + t * dy - y;
                if (offX * offX + offY * offY <= tolerance * tolerance) return true;
            }
            return inside;
        }
    }
}

/// <summary>Small calculations on closed outlines in a plane, without a repeated first corner.</summary>
internal static class Outline
{
    internal static double Size(Point2d[] outline)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in outline)
        {
            x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X);
            y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y);
        }
        return Math.Max(x1 - x0, y1 - y0);
    }

    /// <summary>The signed area with the sums that lead to the center.</summary>
    internal static (double Area, double X, double Y) Moments(Point2d[] outline)
    {
        double area = 0, x = 0, y = 0;
        var o = outline[0];
        for (int i = 1; i + 1 < outline.Length; i++)
        {
            Point2d a = outline[i], b = outline[i + 1];
            double cross = Cross(o, a, b);
            area += cross / 2;
            x += cross / 6 * (a.X - o.X + (b.X - o.X));
            y += cross / 6 * (a.Y - o.Y + (b.Y - o.Y));
        }
        return (area, x + area * o.X, y + area * o.Y);
    }

    // The one on Point2d calls the kernel.
    internal static double Distance(Point2d a, Point2d b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    internal static double Cross(Point2d a, Point2d b, Point2d c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    /// <summary>Turns left at every corner and goes around once, so it cannot cross itself.</summary>
    internal static bool IsConvex(Point2d[] outline)
    {
        int turns = 0;
        bool right = false, known = false;
        for (int i = 0; i < outline.Length + 1; i++)
        {
            Point2d a = outline[i % outline.Length], b = outline[(i + 1) % outline.Length], c = outline[(i + 2) % outline.Length];
            if (Cross(a, b, c) < 0) return false;
            if (a.X == b.X) continue;
            bool now = b.X > a.X;
            if (known && now != right) turns++;
            (right, known) = (now, true);
        }
        return turns <= 2;
    }

    /// <summary>Remove corners within a small distance of a straight line and start at the leftmost one.</summary>
    internal static Point2d[] Simplify(List<Point2d> outline, double tolerance)
    {
        // Removing a corner can straighten the one before it.
        for (bool changed = true; changed;)
        {
            var bent = new List<Point2d>(outline.Count);
            for (int i = 0; i < outline.Count; i++)
            {
                // Measure to corners that stay. Of two close together, both could seem to lie on the line to the other.
                var before = bent.Count > 0 ? bent[^1] : outline[^1];
                var after = i + 1 < outline.Count ? outline[i + 1] : bent.Count > 0 ? bent[0] : outline[0];
                if (!IsFlat(before, outline[i], after, tolerance)) bent.Add(outline[i]);
            }
            changed = bent.Count < outline.Count && bent.Count > 2;
            outline = bent;
        }
        int first = 0;
        for (int i = 1; i < outline.Count; i++)
            if (outline[i].X < outline[first].X || outline[i].X == outline[first].X && outline[i].Y < outline[first].Y) first = i;
        var result = new Point2d[outline.Count];
        for (int i = 0; i < result.Length; i++) result[i] = outline[(first + i) % result.Length];
        return result;
    }

    private static bool IsFlat(Point2d a, Point2d b, Point2d c, double tolerance)
    {
        double dx = c.X - a.X, dy = c.Y - a.Y;
        return (a.X - b.X) * (c.X - b.X) + (a.Y - b.Y) * (c.Y - b.Y) <= 0
            && Math.Abs(Cross(a, b, c)) <= tolerance * Math.Sqrt(dx * dx + dy * dy);
    }
}
