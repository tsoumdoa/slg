using Rhino.Geometry;

namespace Slg;

/// <summary>An outline cut into rows at the height of every corner. In a row the outline is a few slanted pieces
/// side by side, which makes inside tests and even random points fast however many corners there are.</summary>
internal sealed class RegionRows
{
    private readonly PlanarRegion region;
    private readonly double[] heights;
    // The edges that cross row k, from left to right, start at starts[k]. Edge i starts at corner i.
    private readonly int[] starts, edges;
    // Between every second pair of edges lies the inside. The area up to and including each such piece.
    private readonly double[] areas;

    internal RegionRows(PlanarRegion region)
    {
        this.region = region;
        var corners = region.Corners;
        heights = corners.Select(c => c.Y).Distinct().Order().ToArray();
        int rows = heights.Length - 1;
        starts = new int[rows + 1];
        for (int i = 0; i < corners.Length; i++)
        {
            var (low, high) = Rows(i);
            for (int row = low; row < high; row++) starts[row + 1]++;
        }
        for (int row = 0; row < rows; row++) starts[row + 1] += starts[row];
        edges = new int[starts[rows]];
        var next = starts[..^1];
        for (int i = 0; i < corners.Length; i++)
        {
            var (low, high) = Rows(i);
            for (int row = low; row < high; row++) edges[next[row]++] = i;
        }
        areas = new double[edges.Length / 2];
        double total = 0;
        for (int row = 0; row < rows; row++)
        {
            double middle = (heights[row] + heights[row + 1]) / 2;
            var crossing = edges.AsSpan(starts[row], starts[row + 1] - starts[row]);
            crossing.Sort((a, b) => Across(a, middle).CompareTo(Across(b, middle)));
            for (int k = 0; k + 1 < crossing.Length; k += 2)
                areas[(starts[row] + k) / 2] = total += (heights[row + 1] - heights[row]) * (Across(crossing[k + 1], middle) - Across(crossing[k], middle));
        }
    }

    private (int Low, int High) Rows(int edge)
    {
        double a = region.Corners[edge].Y, b = Next(edge).Y;
        return (Array.BinarySearch(heights, Math.Min(a, b)), Array.BinarySearch(heights, Math.Max(a, b)));
    }

    private Point2d Next(int edge) => region.Corners[edge + 1 == region.Corners.Length ? 0 : edge + 1];

    private double Across(int edge, double y)
    {
        Point2d a = Next(edge), b = region.Corners[edge];
        return (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X;
    }

    /// <summary>The same answer as the region gives.</summary>
    internal bool Contains(double x, double y)
    {
        int row = Array.BinarySearch(heights, y);
        if (row < 0) row = ~row - 1;
        if (row < 0 || row >= starts.Length - 1) return false;
        bool inside = false;
        for (int k = starts[row]; k < starts[row + 1]; k++) if (x < Across(edges[k], y)) inside = !inside;
        return inside;
    }

    /// <summary>A random point, equally likely everywhere inside.</summary>
    internal Point2d Pick(ref Rng random)
    {
        while (true)
        {
            int piece = Array.BinarySearch(areas, random.Next() * areas[^1]);
            if (piece < 0) piece = ~piece;
            piece = Math.Min(piece, areas.Length - 1);
            int left = edges[2 * piece], right = edges[2 * piece + 1];
            int row = Array.BinarySearch(starts, 2 * piece);
            row = row < 0 ? ~row - 1 : row;
            double low = heights[row], high = heights[row + 1];
            double bottom = Across(right, low) - Across(left, low), top = Across(right, high) - Across(left, high);
            // More of the piece is where it is wider. This solves the quadratic for the share of the area below.
            double share = random.Next(), t = bottom + top > 0
                ? share * (bottom + top) / (bottom + Math.Sqrt(Math.Max(0, bottom * bottom + share * (top * top - bottom * bottom)))) : 0;
            double y = low + Math.Min(t, 1) * (high - low);
            double a = Across(left, y), x = a + random.Next() * (Across(right, y) - a);
            // Rounding can put a point just outside, and edges that cross each other spoil a row.
            if (Contains(x, y)) return new(x, y);
        }
    }

    /// <summary>The distance to the nearest edge.</summary>
    internal double Clearance(Point2d p)
    {
        double nearest = double.PositiveInfinity;
        var corners = region.Corners;
        var a = corners[^1];
        foreach (var b in corners)
        {
            double x = b.X - a.X, y = b.Y - a.Y, px = p.X - a.X, py = p.Y - a.Y;
            double square = x * x + y * y, t = square > 0 ? Math.Clamp((px * x + py * y) / square, 0, 1) : 0;
            px -= t * x;
            py -= t * y;
            nearest = Math.Min(nearest, px * px + py * py);
            a = b;
        }
        return Math.Sqrt(nearest);
    }
}
