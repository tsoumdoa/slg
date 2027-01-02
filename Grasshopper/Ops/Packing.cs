using Rhino.Geometry;

namespace Slg;

/// <summary>Circles and rectangles placed side by side.</summary>
internal static class Packing
{
    /// <summary>Fill outlines with circles of varied size that never overlap.</summary>
    internal static Circle[] FillWithCircles(PlanarRegion[] outlines, int count, int seed)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        if (outlines.Length == 0) return [];
        // Each circle is centered on one of many random places. What matters about a place is its clearance:
        // the distance to an outline or to the nearest circle, which is also the largest radius it can take.
        int places = Math.Max(5000, 60 * (int)Math.Min(count, int.MaxValue / 60));
        ExpansionBudget.Check(places);
        var random = new Rng(seed);
        var area = new RegionRows(outlines);
        var centers = new Point3d[places];
        for (int i = 0; i < places; i++)
        {
            var p = area.Pick(ref random);
            centers[i] = new(p.X, p.Y, 0);
        }
        var clearance = new double[places];
        Work.For(places, 10 * area.Edges.Length, (from, to) =>
        {
            for (int i = from; i < to; i++) clearance[i] = area.Clearance(new(centers[i].X, centers[i].Y));
        });
        var tree = new PointTree(centers);
        var open = Enumerable.Range(0, places).Where(i => clearance[i] > 0).ToList();
        var circles = new List<Circle>();
        var close = new List<int>();
        // Equal circles would have this radius if they left no space between them.
        double average = Math.Sqrt(area.Area / (Math.PI * Math.Max(1, count))), largest = 0;
        while (circles.Count < count && open.Count > 0)
        {
            // Without a limit the first circle takes most of the area.
            double limit = average * random.Next(0.5, 2.5);
            // Places only lose clearance, so an old maximum is safe and is renewed now and then.
            if (circles.Count == 0 || System.Numerics.BitOperations.IsPow2(circles.Count)) largest = open.Max(i => clearance[i]);
            // Of a few places take the one where this circle fits most tightly, or else the widest.
            int best = -1;
            for (int k = 0; k < 12; k++)
            {
                int at = random.Next(open.Count), place = open[at];
                // Places inside a circle are dropped when they come up.
                if (clearance[place] <= 0)
                {
                    open[at] = open[^1];
                    open.RemoveAt(open.Count - 1);
                    if (open.Count == 0) break;
                    k--;
                    continue;
                }
                if (best < 0 || (clearance[best] < limit ? clearance[place] > clearance[best]
                    : clearance[place] >= limit && clearance[place] < clearance[best])) best = place;
            }
            if (best < 0) break;
            var center = centers[best];
            double radius = Math.Min(limit, clearance[best]);
            var plane = area.Plane;
            plane.Origin = area.At(new(center.X, center.Y));
            circles.Add(new(plane, radius));
            close.Clear();
            tree.Within(center, radius + largest, close);
            foreach (int i in close) clearance[i] = Math.Min(clearance[i], centers[i].DistanceTo(center) - radius);
        }
        return [.. circles];
    }

    /// <summary>Push circles apart until none overlap. The shorter list repeats its last item.</summary>
    internal static Circle[] PushApart(Point3d[] centers, double[] radii, Units units)
    {
        if (centers.Length == 0 || radii.Length == 0) return [];
        int count = Math.Max(centers.Length, radii.Length);
        ExpansionBudget.Check(count);
        var circles = new Disc[count];
        double largest = 0;
        for (int i = 0; i < count; i++)
        {
            var p = centers[Math.Min(i, centers.Length - 1)];
            double radius = radii[Math.Min(i, radii.Length - 1)];
            if (!p.IsValid) throw new ArgumentException($"Center {i} is not valid.");
            if (!(radius > 0)) throw new ArgumentException("radii must be positive.");
            circles[i] = new() { X = p.X, Y = p.Y, Z = p.Z, Radius = radius, Index = i };
            largest = Math.Max(largest, radius);
        }
        // Aim for a hair more than touching, so the last overlaps vanish instead of halving forever.
        double slack = units.Tolerance / 2;
        bool overlap = true;
        for (int step = 0; overlap && step < 5000; step++)
        {
            // Sorted by x, only the next few can overlap. They hardly move, so inserting sorts quickly.
            for (int i = 1; i < count; i++)
            {
                var moving = circles[i];
                int j = i;
                for (; j > 0 && circles[j - 1].X > moving.X; j--) circles[j] = circles[j - 1];
                circles[j] = moving;
            }
            overlap = false;
            // A few circles end up touching. A large crowd spreads many times faster when pushed farther than needed.
            double far = step < 100 ? 1 : 1.6;
            for (int i = 0; i < count; i++)
            {
                ref var a = ref circles[i];
                for (int j = i + 1; j < count && circles[j].X - a.X < a.Radius + largest; j++)
                {
                    ref var b = ref circles[j];
                    double x = b.X - a.X, y = b.Y - a.Y, apart = a.Radius + b.Radius, square = x * x + y * y;
                    if (square >= apart * apart) continue;
                    overlap = true;
                    double distance = Math.Sqrt(square), missing = apart + slack - distance;
                    // Circles on the same spot leave in different directions, like the seeds of a sunflower.
                    if (distance < 1e-9 * apart)
                    {
                        (y, x) = Math.SinCos(2.399963229728653 * Math.Max(a.Index, b.Index));
                        distance = 1;
                    }
                    double push = far * missing / 2 / distance;
                    a.X -= x * push;
                    a.Y -= y * push;
                    b.X += x * push;
                    b.Y += y * push;
                }
            }
        }
        var result = new Circle[count];
        foreach (var c in circles) result[c.Index] = new(new Point3d(c.X, c.Y, c.Z), c.Radius);
        return result;
    }

    private struct Disc { public double X, Y, Z, Radius; public int Index; }

    /// <summary>Place rectangles on a strip that starts at the origin and grows along y.</summary>
    internal static Rectangle3d[] OnStrip(Rectangle3d[] rectangles, double width, double gap)
    {
        if (!(width > 0)) throw new ArgumentException("width must be positive.");
        if (!(gap >= 0)) throw new ArgumentException("gap must not be negative.");
        // With the gap on the right and on top of every rectangle and of the strip, only plain packing is left.
        var sizes = Array.ConvertAll(rectangles, r => (Width: r.Width + gap, Height: r.Height + gap));
        for (int i = 0; i < sizes.Length; i++)
        {
            double side = Math.Min(rectangles[i].Width, rectangles[i].Height);
            if (side > width) throw new ArgumentException($"Rectangle {i} does not fit. width must be at least {side:0.###}.");
        }
        // The first try follows the rule. The others now and then pass over a rectangle that the rule would take,
        // and the shortest strip wins. Short lists gain most and are quick, so they get more tries.
        var tries = new (Spot[] Spots, double Length)[(int)Math.Clamp(4_000_000 / Math.Max(1, (long)sizes.Length * sizes.Length), 1, 2000)];
        Work.For(tries.Length, 10 * sizes.Length * sizes.Length, (from, to) =>
        {
            for (int i = from; i < to; i++) tries[i] = Fill(sizes, width + gap, i);
        });
        var best = tries.MinBy(t => t.Length).Spots;
        var result = new Rectangle3d[rectangles.Length];
        for (int i = 0; i < result.Length; i++)
        {
            var (x, y, turned) = best[i];
            var plane = Plane.WorldXY;
            plane.Origin = new(x, y, 0);
            result[i] = turned ? new(plane, rectangles[i].Height, rectangles[i].Width) : new(plane, rectangles[i].Width, rectangles[i].Height);
        }
        return result;
    }

    private record struct Spot(double X, double Y, bool Turned);

    // Best fit, after Burke, Kendall and Whitwell: the widest rectangle that fits goes into the lowest gap.
    private static (Spot[] Spots, double Length) Fill((double Width, double Height)[] sizes, double width, int attempt)
    {
        var random = new Rng(attempt);
        var spots = new Spot[sizes.Length];
        var left = Enumerable.Range(0, sizes.Length).ToList();
        // The upper border of what is placed, as steps from left to right.
        var steps = new List<(double X, double Y)> { (0, 0) };
        double length = 0, same = 1e-9 * width;
        while (left.Count > 0)
        {
            int low = 0;
            for (int k = 1; k < steps.Count; k++) if (steps[k].Y < steps[low].Y) low = k;
            var (x, y) = steps[low];
            double end = low + 1 < steps.Count ? steps[low + 1].X : width;
            int best = -1;
            double wide = 0, high = 0;
            bool turned = false;
            for (int k = 0; k < left.Count; k++)
            {
                // On an empty row everything must get its chance.
                if (attempt > 0 && steps.Count > 1 && random.Next(10) == 0) continue;
                var (w, h) = sizes[left[k]];
                for (int side = 0; side < 2; side++, (w, h) = (h, w))
                {
                    if (w > end - x + same || w < wide - same || w <= wide + same && h <= high) continue;
                    (best, wide, high, turned) = (k, w, h, side == 1);
                }
            }
            if (best >= 0)
            {
                spots[left[best]] = new(x, y, turned);
                left.RemoveAt(best);
                length = Math.Max(length, y + high);
                steps[low] = (x, y + high);
                if (x + wide < end - same) steps.Insert(low + 1, (x + wide, y));
            }
            // Nothing fits, so the gap closes up to its lower neighbor.
            else steps[low] = (x, Math.Min(low > 0 ? steps[low - 1].Y : double.PositiveInfinity,
                low + 1 < steps.Count ? steps[low + 1].Y : double.PositiveInfinity));
            for (int k = steps.Count - 1; k > 0; k--)
                if (Math.Abs(steps[k].Y - steps[k - 1].Y) <= same) steps.RemoveAt(k);
        }
        return (spots, length);
    }
}
