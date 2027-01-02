using Rhino.Geometry;

namespace Slg;

/// <summary>An immutable chain of curves, such as the lines and arcs of a rounded outline. Its SLG type is Curve.</summary>
internal sealed class JoinedPath : CurvePath
{
    private readonly CurvePath[] parts;
    // The position where each part starts, and the distance along the curve to it. Both end with the total.
    private readonly double[] positions;
    private double[]? lengths;
    public override bool IsClosed { get; }

    internal override int Size => parts.Sum(p => p.Size);

    private JoinedPath(CurvePath[] parts, double[] positions, bool closed)
    {
        this.parts = parts;
        this.positions = positions;
        IsClosed = closed;
    }

    /// <summary>Curves that already follow each other. The parameter follows their length.</summary>
    internal static CurvePath Of(CurvePath[] parts, bool closed)
    {
        parts = Array.ConvertAll(parts, p => p.Owned());
        if (parts.Length == 1) return parts[0];
        if (Array.TrueForAll(parts, p => p is PolyPath))
            return PolyPath.Through(parts.SelectMany(p => ((PolyPath)p).Points).ToArray(), closed);
        var positions = new double[parts.Length + 1];
        for (int i = 0; i < parts.Length; i++) positions[i + 1] = positions[i] + parts[i].Length;
        double total = positions[^1];
        for (int i = 0; i < positions.Length; i++) positions[i] /= total;
        return new JoinedPath(parts, positions, closed);
    }

    internal static JoinedPath From(PolyCurve curve)
    {
        var domain = curve.Domain;
        var parts = new CurvePath[curve.SegmentCount];
        var positions = new double[parts.Length + 1];
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = CurvePath.Of((object)curve.SegmentCurve(i))!;
            positions[i] = domain.NormalizedParameterAt(curve.SegmentDomain(i).T0);
        }
        positions[^1] = 1;
        return new(parts, positions, curve.IsClosed);
    }

    /// <summary>The chain with every part changed and its parameter kept.</summary>
    internal JoinedPath Mapped(Func<CurvePath, CurvePath> change) => new(Array.ConvertAll(parts, p => change(p)), positions, IsClosed);

    private double[] Lengths
    {
        get
        {
            if (lengths is { } known) return known;
            var total = new double[parts.Length + 1];
            for (int i = 0; i < parts.Length; i++) total[i + 1] = total[i] + parts[i].Length;
            return lengths = total;
        }
    }

    public override double Length => Lengths[^1];

    // The part at a position or distance, and the value within it from 0 to its full size.
    private static int Find(double[] starts, double value)
    {
        int i = Array.BinarySearch(starts, value);
        return Math.Clamp(i < 0 ? ~i - 1 : i, 0, starts.Length - 2);
    }

    private double Within(int part, double t) =>
        Math.Clamp((t - positions[part]) / (positions[part + 1] - positions[part]), 0, 1);

    private double Position(int part, double t) => t >= 1 ? positions[part + 1] : positions[part] + t * (positions[part + 1] - positions[part]);

    public override Point3d At(double t)
    {
        int i = Find(positions, t);
        return parts[i].At(Within(i, t));
    }

    internal override void Derive(double t, out Vector3d first, out Vector3d second)
    {
        int i = Find(positions, t);
        parts[i].Derive(Within(i, t), out first, out second);
        double scale = 1 / (positions[i + 1] - positions[i]);
        first *= scale;
        second *= scale * scale;
    }

    internal override double AtLength(double length)
    {
        if (length >= Length) return 1;
        int i = Find(Lengths, length);
        return Position(i, parts[i].AtLength(length - Lengths[i]));
    }

    internal override double Closest(Point3d point)
    {
        double best = 0, distance = double.MaxValue;
        for (int i = 0; i < parts.Length; i++)
        {
            double t = parts[i].Closest(point), other = parts[i].At(t).DistanceTo(point);
            if (other < distance) (best, distance) = (Position(i, t), other);
        }
        return best;
    }

    internal override BoundingBox Bounds(in Plane frame)
    {
        var box = parts[0].Bounds(frame);
        foreach (var part in parts.AsSpan(1)) box.Union(part.Bounds(frame));
        return box;
    }

    internal override CurvePath Trim(double from, double to)
    {
        int first = Find(positions, from), last = Find(positions, to);
        // A cut exactly between two parts leaves nothing of the second.
        if (last > first && to <= positions[last]) last--;
        var kept = parts[first..(last + 1)];
        double start = Within(first, from), end = Within(last, to);
        if (first == last) return start == 0 && end == 1 ? kept[0].Owned() : kept[0].Trim(start, end);
        if (start > 0) kept[0] = kept[0].Trim(start, 1);
        if (end < 1) kept[^1] = kept[^1].Trim(0, end);
        return Of(kept, IsClosed && from == 0 && to == 1);
    }

    internal override CurvePath Reversed()
    {
        var turned = Array.ConvertAll(parts, p => p.Reversed());
        Array.Reverse(turned);
        return Of(turned, IsClosed);
    }

    internal override CurvePath[] Pieces() => parts.SelectMany(p => p.Pieces()).ToArray();

    internal override PolyPath Flatten(double tolerance) =>
        PolyPath.Through(parts.SelectMany(p => p.Flatten(tolerance).Points).ToArray(), IsClosed);

    /// <summary>Each part with the distance along the curve to its start.</summary>
    internal IEnumerable<(CurvePath Part, double Start)> Parts() => parts.Select((p, i) => (p, Lengths[i]));

    public override Curve ToCurve()
    {
        var curve = new PolyCurve();
        for (int i = 0; i < parts.Length; i++)
        {
            using var part = parts[i].ToCurve();
            part.Domain = new Interval(positions[i], positions[i + 1]);
            curve.AppendSegment(part);
        }
        return curve;
    }
}
