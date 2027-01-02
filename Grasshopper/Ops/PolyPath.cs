using Rhino.Geometry;

namespace Slg;

/// <summary>An immutable polyline. It costs a fraction of a Rhino curve to make and measure, and
/// becomes one only on a wire or in a kernel operation. Its SLG type is Curve.</summary>
internal sealed class PolyPath : IImmutable
{
    private double[]? lengths;

    /// <summary>Never change these. A closed path repeats its first point at the end.</summary>
    public Point3d[] Points { get; }
    public bool IsClosed => Points.Length > 3 && Points[0] == Points[^1];
    public int SegmentCount => Points.Length - 1;
    public double Length => Lengths[^1];

    /// <summary>The distance along the path to each point.</summary>
    public double[] Lengths => lengths ??= Measure();

    public PolyPath(Point3d[] points)
    {
        if (points.Length < 2) throw new ArgumentException("A polyline needs at least two points.");
        for (int i = 0; i < points.Length; i++)
        {
            if (!points[i].IsValid) throw new ArgumentException($"Point {i} of the polyline is not valid.");
            if (i > 0 && points[i] == points[i - 1])
                throw new ArgumentException($"Points {i - 1} and {i} of the polyline coincide.");
        }
        Points = points;
    }

    private double[] Measure()
    {
        var total = new double[Points.Length];
        for (int i = 1; i < total.Length; i++) total[i] = total[i - 1] + Points[i - 1].DistanceTo(Points[i]);
        return total;
    }

    /// <summary>A new Rhino curve that the caller owns.</summary>
    public Curve ToCurve() => new PolylineCurve(Points);
}
