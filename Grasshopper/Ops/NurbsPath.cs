using Rhino.Geometry;

namespace Slg;

/// <summary>An immutable NURBS curve. It evaluates without the kernel and becomes a Rhino curve only on a
/// wire or in a kernel operation. Its SLG type is Curve.</summary>
internal sealed class NurbsPath : CurvePath
{
    // A control point times its weight, followed by the weight.
    private readonly record struct Weighted(double X, double Y, double Z, double W)
    {
        internal static Weighted Of(Point3d p, double w) => new(p.X * w, p.Y * w, p.Z * w, w);
        internal Point3d Point => new(X / W, Y / W, Z / W);
        internal Vector3d Vector => new(X, Y, Z);
        internal static Weighted Blend(in Weighted a, in Weighted b, double t) =>
            new(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y), a.Z + t * (b.Z - a.Z), a.W + t * (b.W - a.W));
        internal static Weighted Slope(in Weighted a, in Weighted b, double f) =>
            new((b.X - a.X) * f, (b.Y - a.Y) * f, (b.Z - a.Z) * f, (b.W - a.W) * f);
    }

    private readonly Weighted[] controls;
    // Point i acts between knots i and i + Degree + 1. The first and last knot are never used.
    private readonly double[] knots;
    private readonly double start, span;
    private double[]? breaks;

    internal int Degree { get; }
    public override bool IsClosed { get; }
    internal override int Size => controls.Length;

    private NurbsPath(int degree, Weighted[] controls, double[] knots)
    {
        if (controls.Length <= degree || knots.Length != controls.Length + degree + 1)
            throw new ArgumentException($"A curve of degree {degree} needs at least {degree + 1} points.");
        foreach (var c in controls)
            if (!c.Point.IsValid) throw new ArgumentException("A point of the curve is not valid.");
        Degree = degree;
        this.controls = controls;
        this.knots = knots;
        start = knots[degree];
        span = knots[controls.Length] - start;
        double size = 0;
        foreach (var c in controls) size = Math.Max(size, c.Point.DistanceTo(controls[0].Point));
        if (!(size > 0 && span > 0)) throw new ArgumentException("All points of the curve are in the same place.");
        IsClosed = At(0).DistanceTo(At(1)) <= 1e-10 * size;
    }

    internal NurbsPath(int degree, Point3d[] points, double[] knots)
        : this(degree, Array.ConvertAll(points, p => Weighted.Of(p, 1)), knots) { }

    internal static NurbsPath From(NurbsCurve curve)
    {
        var controls = new Weighted[curve.Points.Count];
        for (int i = 0; i < controls.Length; i++)
        {
            var point = curve.Points[i];
            controls[i] = Weighted.Of(point.Location, point.Weight);
        }
        // Rhino leaves out the first and the last knot, which have no effect.
        var knots = new double[curve.Knots.Count + 2];
        for (int i = 1; i < knots.Length - 1; i++) knots[i] = curve.Knots[i - 1];
        knots[0] = knots[1];
        knots[^1] = knots[^2];
        return new(curve.Degree, controls, knots);
    }

    public override Curve ToCurve()
    {
        bool weighted = Array.Exists(controls, c => c.W != 1);
        var curve = new NurbsCurve(3, weighted, Degree + 1, controls.Length);
        for (int i = 0; i < controls.Length; i++) curve.Points.SetPoint(i, controls[i].Point, controls[i].W);
        for (int i = 1; i < knots.Length - 1; i++) curve.Knots[i - 1] = knots[i];
        return curve;
    }

    /// <summary>The curve after a transform, which only has to move the control points.</summary>
    internal NurbsPath Mapped(in Affine transform)
    {
        var moved = new Weighted[controls.Length];
        for (int i = 0; i < moved.Length; i++) moved[i] = Weighted.Of(transform.Of(controls[i].Point), controls[i].W);
        return new(Degree, moved, knots);
    }

    /// <summary>The control points. A smooth closed curve lists each one once.</summary>
    internal Point3d[] Vertices()
    {
        int count = controls.Length;
        if (IsClosed)
        {
            int repeated = 1;
            while (repeated < Degree && controls[repeated] == controls[count - Degree + repeated] && controls[0] == controls[count - Degree]) repeated++;
            count -= repeated == Degree ? Degree : 1;
        }
        return Array.ConvertAll(controls[..count], c => c.Point);
    }

    // Evaluation ----------------------------------------------------------------------------------------

    private int Span(double u)
    {
        int low = Degree, high = controls.Length;
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (knots[middle] <= u) low = middle; else high = middle;
        }
        // The end of the curve belongs to the last span that has a length.
        while (knots[low + 1] <= knots[low]) low--;
        return low;
    }

    public override Point3d At(double t)
    {
        double u = start + t * span;
        int j = Span(u);
        Span<Weighted> d = stackalloc Weighted[Degree + 1];
        controls.AsSpan(j - Degree, Degree + 1).CopyTo(d);
        for (int r = 1; r <= Degree; r++) Step(d, j, r, u);
        return d[Degree].Point;
    }

    // One round of de Boor's algorithm. It leaves the next round's points at the end of d.
    private void Step(Span<Weighted> d, int j, int r, double u)
    {
        for (int k = Degree; k >= r; k--)
        {
            int i = j - Degree + k;
            d[k] = Weighted.Blend(d[k - 1], d[k], (u - knots[i]) / (knots[i + Degree - r + 1] - knots[i]));
        }
    }

    internal override void Derive(double t, out Vector3d first, out Vector3d second)
    {
        double u = start + t * span;
        int j = Span(u), p = Degree;
        Span<Weighted> d = stackalloc Weighted[p + 1];
        controls.AsSpan(j - p, p + 1).CopyTo(d);
        for (int r = 1; r <= p - 2; r++) Step(d, j, r, u);
        double width = knots[j + 1] - knots[j];
        Weighted bend = default;
        if (p >= 2)
        {
            var left = Weighted.Slope(d[p - 2], d[p - 1], 1 / (knots[j + 1] - knots[j - 1]));
            var right = Weighted.Slope(d[p - 1], d[p], 1 / (knots[j + 2] - knots[j]));
            bend = Weighted.Slope(left, right, p * (p - 1) / width * span * span);
            Step(d, j, p - 1, u);
        }
        var slope = Weighted.Slope(d[p - 1], d[p], p / width * span);
        Step(d, j, p, u);
        double w = d[p].W;
        var point = d[p].Vector / w;
        first = (slope.Vector - slope.W * point) / w;
        second = (bend.Vector - 2 * slope.W * first - bend.W * point) / w;
    }

    private protected override double[] Breaks => breaks ??= FindBreaks();

    private double[] FindBreaks()
    {
        // A span of a higher degree can wave, so look at it in several places.
        int parts = Math.Max(1, Degree - 1);
        var result = new List<double> { 0 };
        for (int i = Degree; i < controls.Length; i++)
        {
            if (!(knots[i + 1] > knots[i])) continue;
            for (int k = 1; k <= parts; k++)
                result.Add(Math.Min(1, (knots[i] + (knots[i + 1] - knots[i]) * k / parts - start) / span));
        }
        result[^1] = 1;
        return [.. result];
    }

    // Editing -------------------------------------------------------------------------------------------

    internal override CurvePath Trim(double from, double to)
    {
        double a = start + from * span, b = start + to * span, near = 1e-12 * span;
        var inner = knots[(Degree + 1)..controls.Length].Where(k => k > a + near && k < b - near).ToArray();
        double[] refined = [.. Enumerable.Repeat(a, Degree + 1), .. inner, .. Enumerable.Repeat(b, Degree + 1)];
        var result = new Weighted[refined.Length - Degree - 1];
        var d = new Weighted[Degree + 1];
        for (int i = 0; i < result.Length; i++)
        {
            // A control point is the polar form at the knots inside its range, on any span of that range.
            int k = i;
            while (refined[k + 1] <= refined[k]) k++;
            int j = Span((refined[k] + refined[k + 1]) / 2);
            Array.Copy(controls, j - Degree, d, 0, Degree + 1);
            for (int r = 1; r <= Degree; r++) Step(d, j, r, refined[i + r]);
            result[i] = d[Degree];
        }
        return new NurbsPath(Degree, result, refined);
    }

    internal override CurvePath Reversed()
    {
        var points = (Weighted[])controls.Clone();
        Array.Reverse(points);
        var mirrored = Array.ConvertAll(knots, k => -k);
        Array.Reverse(mirrored);
        return new NurbsPath(Degree, points, mirrored);
    }

    internal override CurvePath[] Pieces()
    {
        // The curve can only turn sharply where a knot repeats as often as the degree.
        var corners = new List<double> { 0 };
        for (int i = Degree + 1; i + Degree <= controls.Length; i++)
        {
            if (knots[i + Degree - 1] > knots[i] || knots[i] <= start || knots[i] >= start + span) continue;
            Vector3d before = controls[i - 1].Point - controls[i - 2].Point, after = controls[i].Point - controls[i - 1].Point;
            if (Vector3d.CrossProduct(before, after).Length > 1e-6 * before.Length * after.Length || before * after < 0)
                corners.Add((knots[i] - start) / span);
        }
        if (corners.Count == 1) return [this];
        corners.Add(1);
        return corners.Skip(1).Select((to, i) => Trim(corners[i], to)).ToArray();
    }

    /// <summary>A curve between two others with the same structure, or null when they differ.</summary>
    internal NurbsPath? Blend(NurbsPath other, double t)
    {
        if (Degree != other.Degree || controls.Length != other.controls.Length) return null;
        for (int i = 1; i < knots.Length - 1; i++)
            if (Math.Abs((knots[i] - start) / span - (other.knots[i] - other.start) / other.span) > 1e-9) return null;
        return new(Degree, controls.Select((c, i) => Weighted.Blend(c, other.controls[i], t)).ToArray(), knots);
    }

    // Construction --------------------------------------------------------------------------------------

    /// <summary>Evenly spaced knots. A closed curve repeats its first points, so its ends meet smoothly.</summary>
    internal static NurbsPath Even(Point3d[] points, int degree, bool closed)
    {
        int count = closed ? points.Length + degree : points.Length;
        var knots = new double[count + degree + 1];
        for (int i = 0; i < knots.Length; i++) knots[i] = closed ? i - degree : Math.Clamp(i - degree, 0, count - degree);
        if (!closed) return new(degree, points, knots);
        var all = new Point3d[count];
        for (int i = 0; i < count; i++) all[i] = points[i % points.Length];
        return new(degree, all, knots);
    }

    /// <summary>A smooth chain of cubics through points with given derivatives. All take one unit of the parameter.</summary>
    internal static NurbsPath Chain(Point3d[] points, Vector3d[] slopes)
    {
        int pieces = points.Length - 1;
        var controls = new Point3d[2 * pieces + 2];
        var knots = new double[2 * pieces + 6];
        for (int i = 0; i < pieces; i++)
        {
            controls[2 * i + 1] = points[i] + slopes[i] / 3;
            controls[2 * i + 2] = points[i + 1] - slopes[i + 1] / 3;
        }
        controls[0] = points[0];
        controls[^1] = points[^1];
        for (int i = 0; i < knots.Length; i++) knots[i] = Math.Clamp(i / 2 - 1, 0, pieces);
        return new(3, controls, knots);
    }

    /// <summary>Part of an ellipse, exactly.</summary>
    internal static NurbsPath Arc(Plane plane, double radiusX, double radiusY, double from, double to)
    {
        int pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(to - from) / (Math.PI / 2) - 1e-9));
        double half = (to - from) / (2 * pieces), weight = Math.Cos(half);
        var controls = new Weighted[2 * pieces + 1];
        var knots = new double[controls.Length + 3];
        for (int i = 0; i < controls.Length; i++)
        {
            // Every other point is where the directions at both ends of its piece meet.
            var (sin, cos) = Math.SinCos(from + i * half);
            double w = i % 2 == 1 ? weight : 1;
            controls[i] = Weighted.Of(plane.Origin + plane.XAxis * (radiusX * cos / w) + plane.YAxis * (radiusY * sin / w), w);
        }
        for (int i = 0; i < knots.Length; i++) knots[i] = Math.Clamp((i - 1) / 2, 0, pieces);
        return new(2, controls, knots);
    }

    /// <summary>The smoothest cubic through all points. The parameter follows the distance between them, so a
    /// short step next to a long one does not make the curve swing out.</summary>
    internal static NurbsPath Through(Point3d[] points, bool closed)
    {
        int count = points.Length, steps = closed ? count : count - 1;
        var step = new double[steps];
        var chord = new Vector3d[steps];
        for (int i = 0; i < steps; i++)
        {
            chord[i] = points[(i + 1) % count] - points[i];
            step[i] = chord[i].Length;
            chord[i] /= step[i];
        }
        var slopes = Slopes(step, chord, closed);

        // D(i) is the control point for the knots before, at and after point i.
        Point3d Control(int i)
        {
            int now = closed ? (i % count + count) % count : i, before = (now + steps - 1) % steps, next = (now + 1) % count;
            var near = points[now] + slopes[now] * (step[now] / 3);
            var far = points[next] - slopes[next] * (step[now] / 3);
            return near - (far - near) * (step[before] / step[now]);
        }

        var controls = new Point3d[steps + 3];
        var knots = new double[steps + 7];
        if (closed)
        {
            for (int i = 0; i < controls.Length; i++) controls[i] = Control(i - 1);
            for (int i = 4; i < knots.Length; i++) knots[i] = knots[i - 1] + step[(i - 4) % steps];
            for (int i = 2; i >= 0; i--) knots[i] = knots[i + 1] - step[(steps * 3 + i - 3) % steps];
            return new(3, controls, knots);
        }
        controls[0] = points[0];
        controls[1] = points[0] + slopes[0] * (step[0] / 3);
        for (int i = 1; i < steps; i++) controls[i + 1] = Control(i);
        controls[^2] = points[^1] - slopes[^1] * (step[^1] / 3);
        controls[^1] = points[^1];
        for (int i = 4; i < knots.Length; i++) knots[i] = i < steps + 4 ? knots[i - 1] + step[i - 4] : knots[i - 1];
        return new(3, controls, knots);
    }

    // The direction at each point that makes neighboring cubics bend alike. Each equation links three
    // neighbors, so one sweep forward and one back solve them all.
    private static Vector3d[] Slopes(double[] step, Vector3d[] chord, bool closed)
    {
        int steps = step.Length, count = closed ? steps : steps + 1;
        if (steps == 1) return [chord[0], chord[0]];
        double[] low = new double[count], middle = new double[count], high = new double[count];
        var right = new Vector3d[count];
        for (int i = 0; i < count; i++)
        {
            if (!closed && (i == 0 || i == count - 1))
            {
                // The parabola through the three points at this end gives its direction.
                int a = i == 0 ? 0 : steps - 1, b = i == 0 ? 1 : steps - 2;
                middle[i] = 1;
                right[i] = chord[a] + (chord[a] - chord[b]) * (step[a] / (step[a] + step[b]));
                continue;
            }
            int before = (i + steps - 1) % steps;
            low[i] = step[i];
            high[i] = step[before];
            middle[i] = 2 * (low[i] + high[i]);
            right[i] = (chord[before] * low[i] + chord[i] * high[i]) * 3;
        }
        if (!closed) return Solve(low, middle, high, right);

        // A closed curve also links the last point to the first. Solve without that link, then correct for it.
        double corner = -middle[0];
        var ends = new Vector3d[count];
        ends[0] = new(corner, 0, 0);
        ends[^1] += new Vector3d(high[^1], 0, 0);
        double ratio = low[0] / corner;
        middle[0] -= corner;
        middle[^1] -= high[^1] * ratio;
        var result = Solve(low, middle, high, right);
        var link = Solve(low, middle, high, ends);
        var scale = (result[0] + result[^1] * ratio) / (1 + link[0].X + link[^1].X * ratio);
        for (int i = 0; i < count; i++) result[i] -= scale * link[i].X;
        return result;
    }

    private static Vector3d[] Solve(double[] low, double[] middle, double[] high, Vector3d[] right)
    {
        int count = right.Length;
        var factor = new double[count];
        var result = new Vector3d[count];
        factor[0] = high[0] / middle[0];
        result[0] = right[0] / middle[0];
        for (int i = 1; i < count; i++)
        {
            double pivot = middle[i] - low[i] * factor[i - 1];
            factor[i] = high[i] / pivot;
            result[i] = (right[i] - result[i - 1] * low[i]) / pivot;
        }
        for (int i = count - 2; i >= 0; i--) result[i] -= result[i + 1] * factor[i];
        return result;
    }

    /// <summary>A curve with this many control points that meets the given one in as many places.</summary>
    internal static NurbsPath Fit(CurvePath curve, int count, int degree)
    {
        bool closed = curve.IsClosed;
        // The even curve that the unknown control points belong to. Any points will do to read its knots.
        var even = Even([.. Enumerable.Range(0, count).Select(i => new Point3d(i, 0, 0))], degree, closed);
        var first = new int[count];
        var weights = new double[count][];
        var lengths = new double[count];
        for (int i = 0; i < count; i++)
        {
            // Each control point pulls most where its own knots are centered.
            double u = closed ? i + (degree % 2 == 0 ? 0.5 : 0) : even.knots.AsSpan(i + 1, degree).ToArray().Average();
            int j = even.Span(u);
            first[i] = j - degree;
            weights[i] = even.Shares(j, u);
            lengths[i] = (u - even.start) / even.span * curve.Length;
        }
        var targets = Array.ConvertAll(curve.AtLengths(lengths), t => new Vector3d(curve.At(t)));
        var center = targets[0];
        for (int i = 0; i < count; i++) targets[i] -= center;

        // Conjugate gradients on the normal equations. Every row has only a few entries, and both the open
        // and the closed system settle within a few dozen rounds.
        var result = new Vector3d[count];
        var residual = (Vector3d[])targets.Clone();
        var direction = Transposed(residual);
        var gradient = (Vector3d[])direction.Clone();
        double size = Square(gradient), goal = size * 1e-28;
        for (int round = 0; round < 1000 && size > goal; round++)
        {
            var moved = Applied(direction);
            double length = size / Square(moved);
            for (int i = 0; i < count; i++)
            {
                result[i] += direction[i] * length;
                residual[i] -= moved[i] * length;
            }
            gradient = Transposed(residual);
            double next = Square(gradient);
            for (int i = 0; i < count; i++) direction[i] = gradient[i] + direction[i] * (next / size);
            size = next;
        }
        var points = Array.ConvertAll(result, v => new Point3d(v + center));
        if (!closed) (points[0], points[^1]) = (curve.At(0), curve.At(1));
        return Even(points, degree, closed);

        Vector3d[] Applied(Vector3d[] x)
        {
            var y = new Vector3d[count];
            for (int i = 0; i < count; i++)
                for (int k = 0; k <= degree; k++) y[i] += x[(first[i] + k) % count] * weights[i][k];
            return y;
        }

        Vector3d[] Transposed(Vector3d[] x)
        {
            var y = new Vector3d[count];
            for (int i = 0; i < count; i++)
                for (int k = 0; k <= degree; k++) y[(first[i] + k) % count] += x[i] * weights[i][k];
            return y;
        }

        static double Square(Vector3d[] x)
        {
            double sum = 0;
            foreach (var v in x) sum += v * v;
            return sum;
        }
    }

    // How much each of the control points from j - Degree to j contributes at u.
    private double[] Shares(int j, double u)
    {
        var shares = new double[Degree + 1];
        shares[0] = 1;
        for (int r = 1; r <= Degree; r++)
        {
            double carried = 0;
            for (int k = 0; k < r; k++)
            {
                double after = knots[j + k + 1] - u, before = u - knots[j + k + 1 - r];
                double part = shares[k] / (after + before);
                shares[k] = carried + after * part;
                carried = before * part;
            }
            shares[r] = carried;
        }
        return shares;
    }
}
