using Rhino.Geometry;

namespace Slg;

/// <summary>Any curve, evaluated without calls into Rhino unless nothing else can. A parameter of this type
/// accepts every curve and shape outline. Positions t run from 0 to 1 over the curve's own parameter.
/// Its SLG type is Curve.</summary>
internal abstract class CurvePath : IImmutable
{
    private Table? table;
    private Outline? outline;

    private protected CurvePath() { }

    public abstract bool IsClosed { get; }
    public abstract Point3d At(double t);
    /// <summary>The first and second derivative by t.</summary>
    internal abstract void Derive(double t, out Vector3d first, out Vector3d second);
    /// <summary>The part between two positions.</summary>
    internal abstract CurvePath Trim(double from, double to);
    internal abstract CurvePath Reversed();
    /// <summary>A new Rhino curve that the caller owns.</summary>
    public abstract Curve ToCurve();

    /// <summary>How many points it is made of, which count toward the evaluation budget.</summary>
    internal virtual int Size => 1;
    /// <summary>What the language sees when an operation returns this curve.</summary>
    internal virtual object Value => this;
    /// <summary>A version that can outlive the evaluation, when this one borrows a curve from a wire.</summary>
    internal virtual CurvePath Owned() => this;
    /// <summary>The parts between corners.</summary>
    internal virtual CurvePath[] Pieces() => [this];
    /// <summary>Positions that divide the curve into smooth, simple parts.</summary>
    private protected virtual double[] Breaks => [0, 1];

    /// <summary>The value as a curve, or null when it is something else.</summary>
    internal static CurvePath? Of(object value) => value switch
    {
        CurvePath path => path,
        Line line => new PolyPath([line.From, line.To]),
        Rectangle3d r => new PolyPath([r.Corner(0), r.Corner(1), r.Corner(2), r.Corner(3), r.Corner(0)]),
        Circle circle => new OvalPath(circle),
        Arc arc => new OvalPath(arc),
        Ellipse ellipse => new OvalPath(ellipse),
        Curve curve => Derived.Of(curve, static source => Of((Curve)source)),
        _ => null
    };

    private static CurvePath Of(Curve curve)
    {
        if (curve.TryGetPolyline(out var points, out double[] parameters) && PolyPath.From(points, parameters) is { } path) return path;
        return curve switch
        {
            ArcCurve arc => new OvalPath(arc.Arc),
            NurbsCurve nurbs => NurbsPath.From(nurbs),
            PolyCurve { SegmentCount: > 0 } joined => JoinedPath.From(joined),
            _ => new RhinoPath(curve)
        };
    }

    /// <summary>Lend a Rhino curve to an operation that only the kernel has.</summary>
    internal virtual T WithCurve<T>(Func<Curve, T> use)
    {
        using var curve = ToCurve();
        return use(curve);
    }

    /// <summary>The unit direction. A corner belongs to the side after it.</summary>
    internal Vector3d Tangent(double t)
    {
        Derive(t, out var first, out _);
        // Control points that coincide stop the curve for a moment. Its direction still has a limit.
        if (first.Length <= 1e-9 * Length) first = At(Math.Min(1, t + 1e-5)) - At(Math.Max(0, t - 1e-5));
        return VectorMath.Unit(first);
    }

    // Measuring -----------------------------------------------------------------------------------------

    private sealed record Table(double[] Positions, double[] Lengths);

    public virtual double Length => (table ??= Measure()).Lengths[^1];

    /// <summary>The position at a distance along the curve.</summary>
    internal virtual double AtLength(double length)
    {
        var (positions, lengths) = table ??= Measure();
        if (length <= 0) return 0;
        if (length >= lengths[^1]) return 1;
        int i = Array.BinarySearch(lengths, length);
        if (i >= 0) return positions[i];
        i = ~i - 1;
        double start = positions[i], low = start, high = positions[i + 1], target = length - lengths[i];
        double t = low + (high - low) * target / (lengths[i + 1] - lengths[i]);
        for (int step = 0; step < 40; step++)
        {
            double error = Gauss(start, t) - target;
            if (Math.Abs(error) <= 1e-13 * lengths[^1]) break;
            if (error > 0) high = t; else low = t;
            double next = t - error / Speed(t);
            t = next > low && next < high ? next : (low + high) / 2;
        }
        return t;
    }

    /// <summary>The positions at many distances.</summary>
    internal virtual double[] AtLengths(double[] lengths)
    {
        var result = new double[lengths.Length];
        // Measure once, before several threads need it.
        AtLength(Length / 2);
        Work.For(result.Length, this is PolyPath ? 20 : 2000, (from, to) =>
        {
            for (int i = from; i < to; i++) result[i] = AtLength(lengths[i]);
        });
        return result;
    }

    private Table Measure()
    {
        var breaks = Breaks;
        List<double> positions = [breaks[0]], lengths = [0];
        for (int i = 1; i < breaks.Length; i++) Add(breaks[i - 1], breaks[i], Gauss(breaks[i - 1], breaks[i]), 0);
        return new([.. positions], [.. lengths]);

        void Add(double a, double b, double whole, int depth)
        {
            double middle = (a + b) / 2, left = Gauss(a, middle), right = Gauss(middle, b);
            if (depth < 24 && Math.Abs(left + right - whole) > 1e-11 * (left + right))
            {
                Add(a, middle, left, depth + 1);
                Add(middle, b, right, depth + 1);
                return;
            }
            positions.Add(b);
            lengths.Add(lengths[^1] + left + right);
        }
    }

    private double Speed(double t)
    {
        Derive(t, out var first, out _);
        return first.Length;
    }

    private static readonly double[] Nodes = [0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363];
    private static readonly double[] Weights = [0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763];

    private double Gauss(double a, double b)
    {
        double middle = (a + b) / 2, half = (b - a) / 2, sum = 0;
        for (int i = 0; i < 4; i++) sum += Weights[i] * (Speed(middle - half * Nodes[i]) + Speed(middle + half * Nodes[i]));
        return sum * half;
    }

    // Searching -----------------------------------------------------------------------------------------

    // Chords that stay within Slack of the curve. They narrow a search down before it is solved exactly.
    private sealed record Outline(double[] Positions, Point3d[] Points, SegmentTree Tree, double Slack);

    private Outline Chords()
    {
        if (outline is { } known) return known;
        double slack = 1e-4 * Length;
        var positions = Divisions(slack);
        var points = Array.ConvertAll(positions, At);
        return outline = new(positions, points, new SegmentTree(points), 2 * slack);
    }

    /// <summary>The position closest to a point.</summary>
    internal virtual double Closest(Point3d point)
    {
        var (positions, _, tree, slack) = Chords();
        int first = tree.Closest(point, out double along);
        double best = Refine(first, along), distance = At(best).DistanceTo(point);
        foreach (int i in tree.Near(point, distance + slack))
        {
            if (i == first) continue;
            double t = Refine(i, 0.5), other = At(t).DistanceTo(point);
            if (other < distance) (best, distance) = (t, other);
        }
        return best;

        double Refine(int i, double along)
        {
            double low = positions[i], high = positions[i + 1];
            if (Slope(low, out _) >= 0) return low;
            if (Slope(high, out _) <= 0) return high;
            double t = low + (high - low) * Math.Clamp(along, 0.01, 0.99);
            for (int step = 0; step < 60; step++)
            {
                double slope = Slope(t, out double bend);
                if (slope > 0) high = t; else low = t;
                double next = bend > 0 ? t - slope / bend : low;
                if (!(next > low && next < high)) next = (low + high) / 2;
                if (Math.Abs(next - t) <= 1e-15) break;
                t = next;
            }
            return t;
        }

        // Half the derivative of the squared distance, and its own derivative.
        double Slope(double t, out double bend)
        {
            var offset = At(t) - point;
            Derive(t, out var first, out var second);
            bend = first * first + offset * second;
            return offset * first;
        }
    }

    /// <summary>The smallest box in the coordinates of a plane.</summary>
    internal virtual BoundingBox Bounds(in Plane frame)
    {
        var (positions, points, _, slack) = Chords();
        var box = new Extents(frame);
        foreach (var p in points) box.Add(p);
        var min = box.Min;
        var max = box.Max;
        for (int axis = 0; axis < 3; axis++)
        {
            var direction = axis == 0 ? frame.XAxis : axis == 1 ? frame.YAxis : frame.ZAxis;
            double before = (points[0] - frame.Origin) * direction;
            for (int i = 1; i < points.Length; i++)
            {
                double after = (points[i] - frame.Origin) * direction;
                // Only a turn near the outside can move the box.
                if (Math.Max(before, after) + slack >= max[axis] || Math.Min(before, after) - slack <= min[axis])
                    if (Turn(positions[i - 1], positions[i], direction) is double t) box.Add(At(t));
                before = after;
            }
        }
        return box.Box;

        double? Turn(double low, double high, Vector3d direction)
        {
            double Rate(double t) { Derive(t, out var first, out _); return first * direction; }
            double a = Rate(low), b = Rate(high);
            if (!(a * b < 0)) return null;
            for (int step = 0; step < 60 && high - low > 1e-15; step++)
            {
                // Halving is enough: the box depends on this position only to second order.
                double middle = (low + high) / 2, rate = Rate(middle);
                if (rate * a > 0) low = middle; else high = middle;
            }
            return (low + high) / 2;
        }
    }

    /// <summary>A polyline that stays within a tolerance.</summary>
    internal virtual PolyPath Flatten(double tolerance) => PolyPath.Through(Array.ConvertAll(Divisions(tolerance), At), IsClosed);

    private double[] Divisions(double tolerance)
    {
        var breaks = Breaks;
        List<double> result = [breaks[0]];
        for (int i = 1; i < breaks.Length; i++) Add(breaks[i - 1], At(breaks[i - 1]), breaks[i], At(breaks[i]), 0);
        ExpansionBudget.Check(result.Count);
        return [.. result];

        void Add(double a, Point3d from, double b, Point3d to, int depth)
        {
            double middle = (a + b) / 2;
            var p = At(middle);
            if (depth < 16 && (Off(p) || Off(At((a + middle) / 2)) || Off(At((middle + b) / 2))))
            {
                Add(a, from, middle, p, depth + 1);
                Add(middle, p, b, to, depth + 1);
            }
            else result.Add(b);

            bool Off(Point3d q) => SegmentTree.Distance(q, from, to, out _) > tolerance * tolerance;
        }
    }
}

/// <summary>Collects a bounding box in the coordinates of a plane.</summary>
internal struct Extents(Plane frame)
{
    private readonly Point3d origin = frame.Origin;
    private readonly Vector3d x = frame.XAxis, y = frame.YAxis, z = frame.ZAxis;
    private double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue;
    private double x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;

    internal readonly Point3d Min => new(x0, y0, z0);
    internal readonly Point3d Max => new(x1, y1, z1);
    internal readonly BoundingBox Box => new(Min, Max);

    internal void Add(Point3d p)
    {
        double px = p.X - origin.X, py = p.Y - origin.Y, pz = p.Z - origin.Z;
        double a = px * x.X + py * x.Y + pz * x.Z, b = px * y.X + py * y.Y + pz * y.Z, c = px * z.X + py * z.Y + pz * z.Z;
        if (a < x0) x0 = a;
        if (a > x1) x1 = a;
        if (b < y0) y0 = b;
        if (b > y1) y1 = b;
        if (c < z0) z0 = c;
        if (c > z1) z1 = c;
    }

    internal void Add(Point3d[] points)
    {
        foreach (var p in points) Add(p);
    }
}
