using Rhino.Geometry;

namespace Slg;

/// <summary>Voronoi cells inside an outline.</summary>
internal static class Voronoi
{
    /// <summary>Receives the corners of one cell, measured from its point. Nothing is left of a cell that lies
    /// outside the outline.</summary>
    private delegate void Receiver(int index, Point2d point, ReadOnlySpan<Point2d> corners);

    internal static PolyPath[] Cells(Point3d[] points, PlanarRegion outline)
    {
        var flat = Array.ConvertAll(points, outline.Coordinates);
        var cells = new PolyPath[points.Length];
        ForEach(flat, outline, (i, p, corners) =>
        {
            if (corners.Length == 0) throw new ArgumentException($"Point {i} is too far outside the outline to have a cell.");
            var path = new Point3d[corners.Length + 1];
            for (int k = 0; k < corners.Length; k++) path[k] = outline.At(p.X + corners[k].X, p.Y + corners[k].Y);
            path[^1] = path[0];
            cells[i] = new(path);
        });
        return cells;
    }

    /// <summary>Move every point to the center of its cell, again and again.</summary>
    internal static Point3d[] Relax(Point3d[] points, PlanarRegion outline, int count)
    {
        if (count is < 0 or > 1000) throw new ArgumentException("count must be from 0 to 1000.");
        var flat = Array.ConvertAll(points, outline.Coordinates);
        double settled = 1e-9 * Distance(outline.Min, outline.Max);
        for (int step = 0; step < count; step++)
        {
            var next = new Point2d[flat.Length];
            ForEach(flat, outline, (i, p, corners) =>
            {
                if (corners.Length == 0) throw new ArgumentException($"Point {i} is too far outside the outline to have a cell.");
                var center = Center(corners);
                // A concave outline can have the center of a cell outside. Such a point waits for its neighbors.
                next[i] = outline.Contains(p.X + center.X, p.Y + center.Y) ? new(p.X + center.X, p.Y + center.Y) : p;
            });
            bool moved = false;
            for (int i = 0; i < flat.Length; i++) moved |= Distance(next[i], flat[i]) > settled;
            flat = next;
            if (!moved) break;
        }
        return Array.ConvertAll(flat, p => outline.At(p.X, p.Y));
    }

    // The length of a Vector2d is a call into Rhino.
    private static double Distance(Point2d a, Point2d b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

    private static Point2d Center(ReadOnlySpan<Point2d> corners)
    {
        double area = 0, x = 0, y = 0;
        var o = corners[0];
        for (int i = 2; i < corners.Length; i++)
        {
            Vector2d a = corners[i - 1] - o, b = corners[i] - o;
            double cross = a.X * b.Y - a.Y * b.X;
            area += cross;
            x += cross * (a.X + b.X);
            y += cross * (a.Y + b.Y);
        }
        return area == 0 ? o : new(o.X + x / (3 * area), o.Y + y / (3 * area));
    }

    private static void ForEach(Point2d[] points, PlanarRegion outline, Receiver receive)
    {
        var triangulation = new Triangulation(points);
        for (int i = 0; i < points.Length; i++)
            if (triangulation.Firsts[i] != i)
                throw new ArgumentException($"Points {triangulation.Firsts[i]} and {i} are at the same place. Remove repeats with distinct(points).");
        var (starts, others) = triangulation.Neighbors();
        Point2d min = outline.Min, max = outline.Max;
        double size = Distance(min, max);
        // Well outside the outline, so a cell that reaches this frame always crosses the outline too.
        Point2d[] frame = [new(min.X - size, min.Y - size), new(max.X + size, min.Y - size),
            new(max.X + size, max.Y + size), new(min.X - size, max.Y + size)];
        Work.For(points.Length, 300 + 2 * outline.Corners.Length, (from, to) =>
        {
            var cell = new Cell();
            for (int i = from; i < to; i++)
            {
                var near = others.AsSpan(starts[i], starts[i + 1] - starts[i]);
                cell.Cut(frame, points, i, near);
                // Most cells lie inside. Only the others need the outline itself, which can have many corners.
                if (cell.Meets(outline.Corners, points[i])) cell.CutLargest(outline.Corners, points, i, near);
                else if (!cell.IsInside(outline, points[i])) cell.Clear();
                receive(i, points[i], cell.Corners(1e-10 * size));
            }
        });
    }

    // One polygon after another, measured from its point, in the same space.
    private sealed class Cell
    {
        private Point2d[] corners = new Point2d[32], spare = new Point2d[32];
        private int count;

        internal void Clear() => count = 0;

        /// <summary>Keep the part of a convex shape that is closer to one point than to its neighbors.</summary>
        internal void Cut(Point2d[] shape, Point2d[] points, int index, ReadOnlySpan<int> neighbors)
        {
            var p = points[index];
            count = shape.Length;
            if (corners.Length < count) corners = new Point2d[2 * count];
            for (int k = 0; k < count; k++) corners[k] = new(shape[k].X - p.X, shape[k].Y - p.Y);
            foreach (int neighbor in neighbors)
            {
                var toward = points[neighbor] - p;
                double limit = (toward.X * toward.X + toward.Y * toward.Y) / 2;
                if (spare.Length < 2 * count) spare = new Point2d[4 * count];
                int kept = 0;
                var a = count > 0 ? corners[count - 1] : default;
                double beyondA = a.X * toward.X + a.Y * toward.Y - limit;
                for (int k = 0; k < count; k++)
                {
                    var b = corners[k];
                    double beyondB = b.X * toward.X + b.Y * toward.Y - limit;
                    if (beyondA < 0 && beyondB > 0 || beyondA > 0 && beyondB < 0)
                    {
                        double t = beyondA / (beyondA - beyondB);
                        spare[kept++] = new(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y));
                    }
                    if (beyondB <= 0) spare[kept++] = b;
                    (a, beyondA) = (b, beyondB);
                }
                (corners, spare, count) = (spare, corners, kept);
            }
        }

        /// <summary>The same for a shape with dents, which can fall into several parts. Only the largest stays.</summary>
        internal void CutLargest(Point2d[] shape, Point2d[] points, int index, ReadOnlySpan<int> neighbors)
        {
            var p = points[index];
            List<Point2d[]> parts = [Array.ConvertAll(shape, c => new Point2d(c.X - p.X, c.Y - p.Y))];
            foreach (int neighbor in neighbors)
            {
                var toward = points[neighbor] - p;
                var kept = new List<Point2d[]>();
                foreach (var part in parts) Split(part, toward, (toward.X * toward.X + toward.Y * toward.Y) / 2, kept);
                parts = kept;
            }
            count = 0;
            double largest = 0;
            foreach (var part in parts)
                if (Area(part) is var area && area > largest) (largest, corners, count) = (area, part, part.Length);
        }

        // Cut one part along a line. What stays is a few chains of corners from the line back to the line. Where
        // the line runs through the inside it joins the end of one chain to the start of another.
        private static void Split(Point2d[] part, Vector2d toward, double limit, List<Point2d[]> kept)
        {
            var beyond = Array.ConvertAll(part, c => c.X * toward.X + c.Y * toward.Y - limit);
            int first = Array.FindIndex(beyond, b => b > 0);
            if (first < 0) { kept.Add(part); return; }
            var chains = new List<List<Point2d>>();
            List<(double Along, int Chain)> starts = [], ends = [];
            for (int i = 0; i < part.Length; i++)
            {
                int a = (first + i) % part.Length, b = (a + 1) % part.Length;
                if (beyond[a] > 0 != beyond[b] > 0)
                {
                    double t = beyond[a] / (beyond[a] - beyond[b]);
                    var cut = new Point2d(part[a].X + t * (part[b].X - part[a].X), part[a].Y + t * (part[b].Y - part[a].Y));
                    bool enters = beyond[b] <= 0;
                    if (enters) chains.Add([]);
                    chains[^1].Add(cut);
                    (enters ? starts : ends).Add((cut.Y * toward.X - cut.X * toward.Y, chains.Count - 1));
                }
                if (beyond[b] <= 0) chains[^1].Add(part[b]);
            }
            // Along the line the two kinds take turns, so equal places in the order belong together.
            starts.Sort();
            ends.Sort();
            var next = new int[chains.Count];
            for (int i = 0; i < next.Length; i++) next[ends[i].Chain] = starts[i].Chain;
            for (int i = 0; i < next.Length; i++)
            {
                var loop = new List<Point2d>();
                for (int chain = i; next[chain] >= 0;)
                {
                    loop.AddRange(chains[chain]);
                    (chain, next[chain]) = (next[chain], -1);
                }
                if (loop.Count > 0) kept.Add([.. loop]);
            }
        }

        private static double Area(Point2d[] part)
        {
            double area = 0;
            for (int i = 2; i < part.Length; i++)
            {
                Vector2d a = part[i - 1] - part[0], b = part[i] - part[0];
                area += (a.X * b.Y - a.Y * b.X) / 2;
            }
            return area;
        }

        /// <summary>Whether an edge of the outline can cross this convex cell.</summary>
        internal bool Meets(Point2d[] outline, Point2d p)
        {
            double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
            for (int k = 0; k < count; k++)
            {
                left = Math.Min(left, corners[k].X);
                right = Math.Max(right, corners[k].X);
                bottom = Math.Min(bottom, corners[k].Y);
                top = Math.Max(top, corners[k].Y);
            }
            left += p.X; right += p.X; bottom += p.Y; top += p.Y;
            var a = outline[^1];
            foreach (var b in outline)
            {
                if (Math.Max(a.X, b.X) >= left && Math.Min(a.X, b.X) <= right
                    && Math.Max(a.Y, b.Y) >= bottom && Math.Min(a.Y, b.Y) <= top && Straddles(a - p, b - a)) return true;
                a = b;
            }
            return false;
        }

        // The cell has corners on both sides of a line.
        private bool Straddles(Vector2d from, Vector2d along)
        {
            bool left = false, right = false;
            for (int k = 0; k < count; k++)
            {
                double side = along.X * (corners[k].Y - from.Y) - along.Y * (corners[k].X - from.X);
                left |= side >= 0;
                right |= side <= 0;
            }
            return left && right;
        }

        internal bool IsInside(PlanarRegion outline, Point2d p) => count > 0 && outline.Contains(p.X + corners[0].X, p.Y + corners[0].Y);

        /// <summary>The corners without those that coincide, where four or more cells meet.</summary>
        internal ReadOnlySpan<Point2d> Corners(double same)
        {
            int kept = 0;
            for (int k = 0; k < count; k++)
                if (kept == 0 || Distance(corners[k], corners[kept - 1]) > same) corners[kept++] = corners[k];
            while (kept > 1 && Distance(corners[0], corners[kept - 1]) <= same) kept--;
            return corners.AsSpan(0, kept < 3 ? 0 : kept);
        }
    }
}
