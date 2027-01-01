using Rhino.Geometry;

namespace Slg;

/// <summary>Parallel lines inside a region.</summary>
internal static class Hatching
{
    private readonly record struct Span(double From, double To);

    internal static Line[] Lines(OutlineSet region, double spacing, double angle, double tolerance)
    {
        if (!(spacing > 0)) throw new ArgumentException("spacing must be positive.");
        if (region.IsEmpty) return [];
        var (sin, cos) = Math.SinCos(angle);
        // Turn the outlines so the lines are level. Row k lies half a step above k * spacing, counted from the
        // origin of the plane. So neighboring regions line up and edges on round numbers fall between two lines.
        var outlines = Array.ConvertAll(region.Outlines, o =>
            Array.ConvertAll(o, p => new Point2d(p.X * cos + p.Y * sin, p.Y * cos - p.X * sin)));
        double low = outlines.Min(o => o.Min(p => p.Y)), high = outlines.Max(o => o.Max(p => p.Y));
        double rows = Row(high) - Row(low);
        ExpansionBudget.Reserve((long)Math.Min(rows, long.MaxValue / 2));
        if (rows < 1) return [];
        double firstRow = Row(low);
        var start = new int[(int)rows + 1];
        long total = 0;
        foreach (var outline in outlines)
            for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
            {
                var (from, to) = Rows(outline[j], outline[i]);
                total += to - from;
                for (int r = from; r < to; r++) start[r + 1]++;
            }
        ExpansionBudget.Reserve(total / 2);
        for (int r = 0; r + 1 < start.Length; r++) start[r + 1] += start[r];
        var hits = new double[total];
        var filled = new int[start.Length];
        foreach (var outline in outlines)
            for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
            {
                Point2d a = outline[j], b = outline[i];
                var (from, to) = Rows(a, b);
                for (int r = from; r < to; r++) hits[start[r] + filled[r]++] = a.X + (Height(r) - a.Y) * (b.X - a.X) / (b.Y - a.Y);
            }

        var spans = new List<Span>(hits.Length / 2);
        var rowStart = new int[start.Length];
        for (int r = 0; r + 1 < start.Length; r++)
        {
            Array.Sort(hits, start[r], start[r + 1] - start[r]);
            for (int i = start[r]; i + 1 < start[r + 1]; i += 2)
            {
                // Two regions that share an edge get one line across it.
                if (spans.Count > rowStart[r] && hits[i] - spans[^1].To <= tolerance) spans[^1] = spans[^1] with { To = hits[i + 1] };
                else spans.Add(new(hits[i], hits[i + 1]));
            }
            rowStart[r + 1] = spans.Count;
        }
        return InDrawingOrder(spans, rowStart, tolerance, (r, x) =>
        {
            double y = Height(r);
            return region.At(x * cos - y * sin, x * sin + y * cos);
        });

        double Row(double y) => Math.Ceiling(y / spacing - 0.5);
        double Height(int r) => (firstRow + r + 0.5) * spacing;
        (int From, int To) Rows(Point2d a, Point2d b)
        {
            double p = Row(a.Y), q = Row(b.Y);
            return ((int)(Math.Min(p, q) - firstRow), (int)(Math.Max(p, q) - firstRow));
        }
    }

    // Go back and forth through lines that lie beside each other. At a hole this finishes one side first,
    // so the pen hardly travels without drawing.
    private static Line[] InDrawingOrder(List<Span> spans, int[] rowStart, double tolerance, Func<int, double, Point3d> at)
    {
        var lines = new List<Line>(spans.Count);
        var drawn = new bool[spans.Count];
        bool forward = true;
        for (int row = 0; row + 1 < rowStart.Length; row++)
            for (int first = rowStart[row]; first < rowStart[row + 1]; first++)
                for (int s = first, r = row; s >= 0 && !drawn[s]; r++)
                {
                    drawn[s] = true;
                    var span = spans[s];
                    if (span.To - span.From > tolerance)
                    {
                        lines.Add(forward ? new(at(r, span.From), at(r, span.To)) : new(at(r, span.To), at(r, span.From)));
                        forward = !forward;
                    }
                    s = -1;
                    if (r + 2 >= rowStart.Length) break;
                    // The neighbor on the side where the pen is now.
                    for (int n = rowStart[r + 1]; n < rowStart[r + 2]; n++)
                        if (!drawn[n] && spans[n].From < span.To && span.From < spans[n].To && (s < 0 || !forward)) s = n;
                }
        return [.. lines];
    }
}
