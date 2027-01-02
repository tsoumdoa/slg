using Rhino.Geometry;

namespace Slg;

/// <summary>An immutable polyline. It costs a fraction of a Rhino curve to make and measure, and
/// becomes one only on a wire or in a kernel operation. Its SLG type is Curve.</summary>
internal sealed class PolyPath : CurvePath
{
    private double[]? lengths;
    private double length;
    private SegmentTree? tree;
    // The position of each point, for a Rhino polyline whose sides do not share the parameter equally.
    private readonly double[]? positions;

    /// <summary>Never change these. A closed path repeats its first point at the end.</summary>
    public Point3d[] Points { get; }
    public override bool IsClosed => Points.Length > 3 && Points[0] == Points[^1];
    internal override int Size => Points.Length;
    public int SegmentCount => Points.Length - 1;
    /// <summary>Adds up the sides. Only places along the path need the array of lengths.</summary>
    public override double Length
    {
        get
        {
            // No polyline has length 0, so that means not measured yet.
            if (length > 0) return length;
            double total = 0;
            for (int i = 1; i < Points.Length; i++) total += Points[i - 1].DistanceTo(Points[i]);
            return length = total;
        }
    }

    /// <summary>The distance along the path to each point.</summary>
    public double[] Lengths => lengths ??= Measure();

    internal SegmentTree Tree => tree ??= new(Points);

    public PolyPath(Point3d[] points) : this(points, null) { }

    private PolyPath(Point3d[] points, double[]? positions)
    {
        if (points.Length < 2) throw new ArgumentException("A polyline needs at least two points.");
        for (int i = 0; i < points.Length; i++)
        {
            if (!points[i].IsValid) throw new ArgumentException($"Point {i} of the polyline is not valid.");
            if (i > 0 && points[i] == points[i - 1])
                throw new ArgumentException($"Points {i - 1} and {i} of the polyline coincide.");
        }
        Points = points;
        this.positions = positions;
    }

    /// <summary>A polyline through the points, without those that repeat the one before.</summary>
    internal static PolyPath Through(ReadOnlySpan<Point3d> points, bool closed)
    {
        var kept = new Point3d[points.Length + 1];
        int count = 0;
        foreach (var p in points)
            if (count == 0 || p != kept[count - 1]) kept[count++] = p;
        if (closed && count > 1)
        {
            if (Meets(kept[0], kept[count - 1])) count--;
            kept[count++] = kept[0];
        }
        return new(kept[..count]);
    }

    /// <summary>Whether rounding is all that separates the last point of a closed curve from the first.</summary>
    internal static bool Meets(Point3d first, Point3d last) => first.DistanceTo(last) <= 1e-12 * (1 + first.DistanceTo(Point3d.Origin));

    /// <summary>A Rhino polyline that keeps its own parameter, or null when points coincide.</summary>
    internal static PolyPath? From(Polyline polyline, double[] parameters)
    {
        Point3d[] points = [.. polyline];
        if (points.Length < 2 || parameters.Length != points.Length) return null;
        for (int i = 1; i < points.Length; i++)
            if (points[i] == points[i - 1]) return null;
        double start = parameters[0], span = parameters[^1] - start;
        var positions = Array.ConvertAll(parameters, p => (p - start) / span);
        bool even = true;
        for (int i = 0; i < positions.Length; i++)
            even &= Math.Abs(positions[i] - (double)i / (points.Length - 1)) < 1e-12;
        return new(points, even ? null : positions);
    }

    private double[] Measure()
    {
        var total = new double[Points.Length];
        for (int i = 1; i < total.Length; i++) total[i] = total[i - 1] + Points[i - 1].DistanceTo(Points[i]);
        return total;
    }

    private int Locate(double t, out double along)
    {
        int segment;
        if (positions == null)
        {
            double at = t * SegmentCount;
            segment = Math.Clamp((int)at, 0, SegmentCount - 1);
            along = at - segment;
            return segment;
        }
        segment = Array.BinarySearch(positions, t);
        segment = Math.Clamp(segment < 0 ? ~segment - 1 : segment, 0, SegmentCount - 1);
        along = (t - positions[segment]) / (positions[segment + 1] - positions[segment]);
        return segment;
    }

    /// <summary>The position of a place on one segment.</summary>
    internal double Position(int segment, double along) => positions == null ? (segment + along) / SegmentCount
        : along >= 1 ? positions[segment + 1] : positions[segment] + along * (positions[segment + 1] - positions[segment]);

    /// <summary>The segment at a position. A corner belongs to the one after it.</summary>
    internal int Side(double t) => Locate(t, out _);

    private Point3d At(int segment, double along)
    {
        // Both ends stay exact.
        Point3d a = Points[segment], b = Points[segment + 1];
        return along >= 1 ? b : new(a.X + along * (b.X - a.X), a.Y + along * (b.Y - a.Y), a.Z + along * (b.Z - a.Z));
    }

    public override Point3d At(double t)
    {
        int segment = Locate(t, out double along);
        return At(segment, along);
    }

    internal override void Derive(double t, out Vector3d first, out Vector3d second)
    {
        int segment = Locate(t, out _);
        first = (Points[segment + 1] - Points[segment]) / (Position(segment, 1) - Position(segment, 0));
        second = Vector3d.Zero;
    }

    internal override double AtLength(double length)
    {
        if (length <= 0) return 0;
        if (length >= Length) return 1;
        int segment = Array.BinarySearch(Lengths, length);
        if (segment >= 0) return Position(segment, 0);
        segment = ~segment - 1;
        return Position(segment, (length - Lengths[segment]) / (Lengths[segment + 1] - Lengths[segment]));
    }

    internal override double Closest(Point3d point)
    {
        int found = Tree.Closest(point, out double along);
        return Position(found, along);
    }

    internal override BoundingBox Bounds(in Plane frame)
    {
        var box = new Extents(frame);
        box.Add(Points);
        return box.Box;
    }

    internal override CurvePath Trim(double from, double to)
    {
        int first = Locate(from, out double start), last = Locate(to, out double end);
        var points = new List<Point3d>(last - first + 2) { At(first, start) };
        for (int i = first + 1; i <= last; i++)
            if (Points[i] != points[^1]) points.Add(Points[i]);
        var tip = At(last, end);
        if (tip != points[^1]) points.Add(tip);
        return new PolyPath([.. points]);
    }

    internal override CurvePath Reversed()
    {
        var points = (Point3d[])Points.Clone();
        Array.Reverse(points);
        return new PolyPath(points);
    }

    internal override CurvePath[] Pieces()
    {
        ExpansionBudget.Check(SegmentCount);
        var pieces = new CurvePath[SegmentCount];
        for (int i = 0; i < pieces.Length; i++) pieces[i] = new PolyPath([Points[i], Points[i + 1]]);
        return pieces;
    }

    internal override PolyPath Flatten(double tolerance) => this;

    public override Curve ToCurve() => new PolylineCurve(Points);
}
