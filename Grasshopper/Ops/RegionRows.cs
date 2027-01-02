using Rhino.Geometry;

namespace Slg;

/// <summary>The area that one or more outlines in a plane describe together. A place belongs to it when an odd
/// number of outlines surround it, so a hole is one more outline inside. It is cut into rows wherever an edge
/// ends or two edges cross. In a row the area is a few slanted pieces side by side, which makes inside tests and
/// even random points fast however many corners there are.</summary>
internal sealed class RegionRows
{
    private readonly PlanarRegion frame;
    private readonly double[] heights;
    // The edges that cross row k, from left to right, start at starts[k].
    private readonly int[] starts, crossing;
    // Between every second pair of edges lies the inside. The area up to and including each such piece.
    private readonly double[] areas;

    /// <summary>In the coordinates of the plane, in the order of the outlines. Never change these.</summary>
    internal (Point2d From, Point2d To)[] Edges { get; }
    internal Point2d Min { get; }
    internal Point2d Max { get; }
    internal Plane Plane => frame.Plane;
    internal double Area => areas[^1];

    internal RegionRows(PlanarRegion[] outlines)
    {
        frame = outlines[0];
        Edges = outlines.SelectMany(In).ToArray();
        Min = new(Edges.Min(e => e.From.X), Edges.Min(e => e.From.Y));
        Max = new(Edges.Max(e => e.From.X), Edges.Max(e => e.From.Y));

        var ends = Edges.Select(e => e.From.Y).Distinct().Order().ToArray();
        var inRow = new List<int>[ends.Length - 1];
        for (int row = 0; row < inRow.Length; row++) inRow[row] = [];
        for (int i = 0; i < Edges.Length; i++)
        {
            int a = Array.BinarySearch(ends, Edges[i].From.Y), b = Array.BinarySearch(ends, Edges[i].To.Y);
            for (int row = Math.Min(a, b); row < Math.Max(a, b); row++) inRow[row].Add(i);
        }
        List<double> allHeights = [ends[0]], allAreas = [];
        List<int> allStarts = [0], allCrossing = [];
        double total = 0;
        for (int row = 0; row < inRow.Length; row++)
        {
            var edges = inRow[row];
            double low = ends[row], top = ends[row + 1], least = 1e-9 * (top - low);
            while (low < top)
            {
                edges.Sort((a, b) => (Across(a, low), Across(a, top)).CompareTo((Across(b, low), Across(b, top))));
                // The lowest crossing is always between two edges next to each other.
                double high = top;
                for (int k = 1; k < edges.Count; k++)
                {
                    double before = Across(edges[k], low) - Across(edges[k - 1], low), after = Across(edges[k - 1], top) - Across(edges[k], top);
                    if (after > 0 && low + (top - low) * (before / (before + after)) is var height && height > low + least) high = Math.Min(high, height);
                }
                allHeights.Add(high);
                allCrossing.AddRange(edges);
                allStarts.Add(allCrossing.Count);
                double middle = (low + high) / 2;
                for (int k = 0; k + 1 < edges.Count; k += 2)
                    allAreas.Add(total += (high - low) * Math.Max(0, Across(edges[k + 1], middle) - Across(edges[k], middle)));
                low = high;
            }
        }
        (heights, starts, crossing, areas) = ([.. allHeights], [.. allStarts], [.. allCrossing], [.. allAreas]);
        if (!(total > 1e-12 * (Max.X - Min.X) * (Max.Y - Min.Y))) throw new ArgumentException("The outlines leave no area between them.");
    }

    private IEnumerable<(Point2d, Point2d)> In(PlanarRegion outline)
    {
        var corners = outline.Corners;
        if (outline != frame)
        {
            double size = Math.Max(Math.Max(frame.Max.X - frame.Min.X, frame.Max.Y - frame.Min.Y), Math.Max(outline.Max.X - outline.Min.X, outline.Max.Y - outline.Min.Y));
            corners = Array.ConvertAll(corners, c =>
            {
                var p = outline.At(c.X, c.Y);
                var flat = frame.Coordinates(p);
                return frame.At(flat.X, flat.Y).DistanceTo(p) <= 1e-6 * size ? flat : throw new ArgumentException("All outlines must lie in one plane.");
            });
        }
        return corners.Select((c, i) => (c, corners[i + 1 == corners.Length ? 0 : i + 1]));
    }

    internal Point3d At(Point2d p) => frame.At(p.X, p.Y);

    private double Across(int edge, double y)
    {
        var (b, a) = Edges[edge];
        return (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X;
    }

    /// <summary>The same answer as a region gives.</summary>
    internal bool Contains(double x, double y)
    {
        int row = Array.BinarySearch(heights, y);
        if (row < 0) row = ~row - 1;
        if (row < 0 || row >= starts.Length - 1) return false;
        bool inside = false;
        for (int k = starts[row]; k < starts[row + 1]; k++) if (x < Across(crossing[k], y)) inside = !inside;
        return inside;
    }

    /// <summary>A random point, equally likely everywhere inside.</summary>
    internal Point2d Pick(ref Rng random)
    {
        while (true)
        {
            int piece = Array.BinarySearch(areas, random.Next() * Area);
            if (piece < 0) piece = ~piece;
            piece = Math.Min(piece, areas.Length - 1);
            int left = crossing[2 * piece], right = crossing[2 * piece + 1];
            int row = Array.BinarySearch(starts, 2 * piece);
            row = row < 0 ? ~row - 1 : row;
            double low = heights[row], high = heights[row + 1];
            double bottom = Across(right, low) - Across(left, low), top = Across(right, high) - Across(left, high);
            // More of the piece is where it is wider. This solves the quadratic for the share of the area below.
            double share = random.Next(), t = bottom + top > 0
                ? share * (bottom + top) / (bottom + Math.Sqrt(Math.Max(0, bottom * bottom + share * (top * top - bottom * bottom)))) : 0;
            double y = low + Math.Min(t, 1) * (high - low);
            double a = Across(left, y), x = a + random.Next() * (Across(right, y) - a);
            // Rounding can put a point just outside.
            if (Contains(x, y)) return new(x, y);
        }
    }

    /// <summary>The distance to the nearest edge.</summary>
    internal double Clearance(Point2d p)
    {
        double nearest = double.PositiveInfinity;
        foreach (var (a, b) in Edges)
        {
            double x = b.X - a.X, y = b.Y - a.Y, px = p.X - a.X, py = p.Y - a.Y;
            double square = x * x + y * y, t = square > 0 ? Math.Clamp((px * x + py * y) / square, 0, 1) : 0;
            px -= t * x;
            py -= t * y;
            nearest = Math.Min(nearest, px * px + py * py);
        }
        return Math.Sqrt(nearest);
    }
}
