using Rhino.Geometry;

namespace Slg;

/// <summary>A curve that only the kernel can evaluate, such as the edge of a solid. The Rhino curve is
/// borrowed for the evaluation and never changed.</summary>
internal sealed class RhinoPath(Curve curve) : CurvePath
{
    private readonly Interval domain = curve.Domain;

    internal override object Value => curve;
    public override bool IsClosed { get; } = curve.IsClosed;
    public override double Length => GeometrySolveCache.Length(curve, static c => c.GetLength());
    public override Point3d At(double t) => curve.PointAt(domain.ParameterAt(t));
    internal override T WithCurve<T>(Func<Curve, T> use) => use(curve);
    public override Curve ToCurve() => curve.DuplicateCurve();

    internal override void Derive(double t, out Vector3d first, out Vector3d second)
    {
        var all = curve.DerivativeAt(domain.ParameterAt(t), 2);
        first = all[1] * domain.Length;
        second = all[2] * (domain.Length * domain.Length);
    }

    internal override double AtLength(double length) => AtLengths([length])[0];

    // The kernel measures the whole curve for each call, so ask for all positions at once.
    internal override double[] AtLengths(double[] lengths)
    {
        double total = Length;
        var found = curve.NormalizedLengthParameters(Array.ConvertAll(lengths, l => Math.Clamp(l / total, 0, 1)), 0);
        if (found?.Length != lengths.Length) throw new ArgumentException("This curve cannot be measured.");
        return Array.ConvertAll(found, domain.NormalizedParameterAt);
    }

    internal override double Closest(Point3d point) => curve.ClosestPoint(point, out double t) ? domain.NormalizedParameterAt(t)
        : throw new ArgumentException("This curve has no closest point.");

    internal override BoundingBox Bounds(in Plane frame) => GeometrySolveCache.Bounds(curve, in frame);

    internal override CurvePath Trim(double from, double to) =>
        Made(from == 0 && to == 1 ? curve.DuplicateCurve() : curve.Trim(domain.ParameterAt(from), domain.ParameterAt(to)));

    internal override CurvePath Reversed()
    {
        var copy = curve.DuplicateCurve();
        return copy.Reverse() ? Made(copy) : throw new ArgumentException("This curve cannot be reversed.");
    }

    internal override CurvePath[] Pieces() => curve.DuplicateSegments() is { Length: > 1 } parts ? Array.ConvertAll(parts, Made) : [Owned()];

    internal override CurvePath Owned() => new RhinoPath(curve.DuplicateCurve());

    internal override PolyPath Flatten(double tolerance)
    {
        using var divided = curve.ToPolyline(tolerance, 0, 0, 0) ?? throw new ArgumentException("This curve cannot be divided.");
        return PolyPath.Through(divided.ToPolyline().ToArray(), IsClosed);
    }

    private static CurvePath Made(Curve? result) => Of(result ?? throw new ArgumentException("This curve cannot be divided here."))!;
}
