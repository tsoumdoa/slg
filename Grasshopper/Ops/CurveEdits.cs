using Rhino.Geometry;

namespace Slg;

/// <summary>Curves made from other curves.</summary>
internal static class CurveEdits
{
    internal static readonly Op[] All =
    [
        new("trim", "Keep the part of a curve between two positions from 0 to 1, as in point_at.", "line(origin, point(4m, 0))\n  |> trim(0.2, 0.8)",
            (Line line, double from, double to) => Trim(line, from, to),
            (CurvePath curve, double from, double to) => Trim(curve, from, to)),
        new("split_curve", "Cut a curve in two at a position from 0 to 1, as in point_at.", "line(origin, point(4m, 0))\n  |> split_curve(0.25)",
            (Line line, double t) => new[] { Trim(line, 0, Inside(t)), Trim(line, t, 1) },
            (CurvePath curve, double t) => new[] { Trim(curve, 0, Inside(t)), Trim(curve, t, 1) }),
        new("reverse_curve", "Turn a curve around, so it starts where it ended.", "line(origin, point(4m, 0))\n  |> reverse_curve()",
            (Line line) => new Line(line.To, line.From),
            (CurvePath curve) => curve.Reversed()),
        new("extend_curve", "Make an open curve longer by a length at its start and at its end. An arc keeps its radius and other curves continue straight.",
            "line(origin, point(4m, 0))\n  |> extend_curve(1m, 500mm)",
            (Line line, double start, double end) => Extend(line, start, end),
            (CurvePath curve, double start, double end) => Extend(curve, start, end)),
        new("join_curves", "Connect curves whose ends meet, whatever their order and direction.",
            "join_curves([line(origin, point(3m, 0)), line(point(3m, 0), point(3m, 2m))])",
            (CurvePath[] curves, Units units, double? tolerance = null) => CurveJoin.Of(curves, CurveQueries.Tolerance(tolerance, units))),
        new("explode", "Take a curve apart at its corners.", "polygon(2m, 6)\n  |> explode()",
            (CurvePath curve) => Explode(curve)) { Shows = ["(curve: Curve) → Curve[]"] },
        // The older solids and meshes, until their own kits take them over.
        new("explode", "Take a solid, a mesh or a box apart into its faces.", "explode(box(4m, 2m, 3m))",
            (Box box) => FaceOps.Explode(box), (Brep brep) => FaceOps.Explode(brep), (Mesh mesh) => FaceOps.Explode(mesh))
            { Shows = ["(box: Box) → Rectangle[]", "(brep: Brep) → Brep[]", "(mesh: Mesh) → Mesh[]"] },
        new("fillet", "Round the corners of a curve with arcs of a radius.", "rec(3m, 2m)\n  |> fillet(100mm)",
            (CurvePath curve, double radius, Units units, double? tolerance = null) => Fillet(curve, radius, CurveQueries.Tolerance(tolerance, units))),
        new("tween", "A curve between two others. 0 gives the first and 1 the second.", "tween(circle(1m), rec(4m, 3m), 0.5)", Tween),
        new("rebuild", "Draw a curve again as a smooth one with this many control points.", "rec(4m, 3m)\n  |> rebuild(12)", Rebuild),
        new("simplify_curve", "Leave out the points of a polyline that it does not need to stay within a tolerance. Other curves become such a polyline.",
            "circle(2m)\n  |> simplify_curve(10mm)", Simplify),
        new("smooth_curve", "Cut the corners of a polyline again and again, which makes it look smooth.", "rec(3m, 2m)\n  |> smooth_curve(3)", Smooth),
    ];

    private static void Order(double from, double to)
    {
        if (!(from >= 0 && from < to && to <= 1)) throw new ArgumentException("from must be less than to, and both between 0 and 1.");
    }

    private static double Inside(double t) => t is > 0 and < 1 ? t : throw new ArgumentException("t must be more than 0 and less than 1.");

    private static Line Trim(Line line, double from, double to)
    {
        Order(from, to);
        var direction = line.To - line.From;
        return new(line.From + direction * from, to == 1 ? line.To : line.From + direction * to);
    }

    private static CurvePath Trim(CurvePath curve, double from, double to)
    {
        Order(from, to);
        return curve.Trim(from, to);
    }

    private static void Longer(double start, double end)
    {
        if (!(start >= 0 && end >= 0)) throw new ArgumentException("start and end must not be negative. Use trim to shorten a curve.");
    }

    private static Line Extend(Line line, double start, double end)
    {
        Longer(start, end);
        var direction = VectorMath.Unit(line.To - line.From);
        return new(line.From - direction * start, line.To + direction * end);
    }

    private static CurvePath Extend(CurvePath curve, double start, double end)
    {
        Longer(start, end);
        if (curve.IsClosed) throw new ArgumentException("A closed curve has no end to extend.");
        Point3d from = curve.At(0), to = curve.At(1), before = from - curve.Tangent(0) * start, after = to + curve.Tangent(1) * end;
        switch (curve)
        {
            case PolyPath path:
                var points = (Point3d[])path.Points.Clone();
                (points[0], points[^1]) = (before, after);
                return new PolyPath(points);
            case OvalPath arc:
                double turn = Math.Sign(arc.Sweep) / arc.RadiusX, sweep = arc.Sweep + (start + end) * turn;
                if (Math.Abs(sweep) > Math.Tau) throw new ArgumentException("The arc would overlap itself. Extend it less.");
                return CurvePath.Of(OvalPath.Arc(arc.Plane, arc.RadiusX, arc.Start - start * turn, arc.Start - start * turn + sweep))!;
        }
        var parts = new List<CurvePath> { curve };
        if (start > 0) parts.Insert(0, new PolyPath([before, from]));
        if (end > 0) parts.Add(new PolyPath([to, after]));
        return JoinedPath.Of([.. parts], false);
    }

    private static object[] Explode(CurvePath curve)
    {
        if (curve is not PolyPath path)
            return Array.ConvertAll(curve.Pieces(), p => p is PolyPath { SegmentCount: 1 } side ? new Line(side.Points[0], side.Points[1]) : p.Value);
        ExpansionBudget.Check(path.SegmentCount);
        var lines = new object[path.SegmentCount];
        for (int i = 0; i < lines.Length; i++) lines[i] = new Line(path.Points[i], path.Points[i + 1]);
        return lines;
    }

    private static CurvePath Fillet(CurvePath curve, double radius, double tolerance)
    {
        CurveKit.Positive(radius);
        if (curve is PolyPath path) return Round(path, radius);
        return CurvePath.Of(curve.WithCurve(source => Curve.CreateFilletCornersCurve(source, radius, tolerance, Math.PI / 180))
            ?? throw new ArgumentException("The corners could not be rounded. Try a smaller radius."))!;
    }

    private static CurvePath Round(PolyPath path, double radius)
    {
        var points = path.Points;
        int sides = path.SegmentCount;
        var directions = new Vector3d[sides];
        for (int i = 0; i < sides; i++) directions[i] = VectorMath.Unit(points[i + 1] - points[i]);
        // How much of each side a corner of radius 1 takes. Corner i lies between side i - 1 and side i.
        var turns = new double[sides + 1];
        var shares = new double[sides + 1];
        for (int i = path.IsClosed ? 0 : 1; i < sides; i++)
        {
            Vector3d before = directions[(i + sides - 1) % sides], after = directions[i];
            turns[i] = Math.Atan2(Vector3d.CrossProduct(before, after).Length, before * after);
            // Straight on, there is no corner to round.
            if (turns[i] < 1e-6) turns[i] = 0;
            shares[i] = Math.Tan(turns[i] / 2);
        }
        if (path.IsClosed) (turns[sides], shares[sides]) = (turns[0], shares[0]);
        double most = double.MaxValue;
        for (int i = 0; i < sides; i++)
            if (shares[i] + shares[i + 1] is > 0 and var share) most = Math.Min(most, (path.Lengths[i + 1] - path.Lengths[i]) / share);
        if (radius > most * (1 + 1e-9))
            throw new ArgumentException($"radius is too large for the shortest side. Use at most {CurveKit.Shown(Math.Floor(most * 1e4) / 1e4)}.");

        var parts = new List<CurvePath>();
        var straight = new List<Point3d>();
        for (int i = 0; i < sides; i++)
        {
            if (turns[i] > 0) Corner(i);
            else straight.Add(points[i]);
        }
        if (turns[sides] > 0)
        {
            // The outline starts after its first corner, so the last side leads up to that corner.
            straight.Add(points[sides] - directions[^1] * (shares[sides] * radius));
            Flush();
            parts.Add(parts[0]);
            parts.RemoveAt(0);
        }
        else
        {
            straight.Add(points[sides]);
            Flush();
        }
        return JoinedPath.Of([.. parts], path.IsClosed);

        void Corner(int i)
        {
            Vector3d before = directions[(i + sides - 1) % sides], after = directions[i];
            var start = points[i] - before * (shares[i] * radius);
            // The first corner of a closed outline is drawn last, so nothing leads up to it yet.
            if (i > 0)
            {
                straight.Add(start);
                Flush();
            }
            var inward = VectorMath.Unit(after - before * (after * before));
            var plane = VectorMath.Of(start + inward * radius, -inward, before, Vector3d.CrossProduct(before, inward));
            parts.Add(new OvalPath(OvalPath.Arc(plane, radius, 0, turns[i])));
            straight.Add(points[i] + after * (shares[i] * radius));
        }

        void Flush()
        {
            // Two arcs can meet without a straight part between them.
            if (straight.Count > 2 || straight[0].DistanceTo(straight[^1]) > 1e-9 * radius) parts.Add(PolyPath.Through(straight.ToArray(), false));
            straight.Clear();
        }
    }

    private static CurvePath Tween(CurvePath a, CurvePath b, double t)
    {
        bool closed = a.IsClosed && b.IsClosed;
        if (a is PolyPath one && b is PolyPath two && one.Points.Length == two.Points.Length)
            return PolyPath.Through(one.Points.Select((p, i) => p + (two.Points[i] - p) * t).ToArray(), closed);
        if (a is NurbsPath first && b is NurbsPath second && first.Blend(second, t) is { } blend) return blend;

        // Pair the places that lie equally far along both curves.
        double[] cornersA = Corners(a), cornersB = Corners(b);
        bool smooth = cornersA.Length == 0 && cornersB.Length == 0;
        var places = new SortedSet<double>([0, 1, .. cornersA, .. cornersB]);
        if (!smooth || a is not PolyPath || b is not PolyPath)
            for (int i = 1; i < 128; i++) places.Add(i / 128d);
        var fractions = new List<double>();
        foreach (double place in places)
            if (fractions.Count == 0 || place - fractions[^1] > 1e-9) fractions.Add(place);
        double[] onA = a.AtLengths([.. fractions.Select(f => f * a.Length)]), onB = b.AtLengths([.. fractions.Select(f => f * b.Length)]);
        var points = new Point3d[onA.Length];
        for (int i = 0; i < points.Length; i++)
        {
            var p = a.At(onA[i]);
            points[i] = p + (b.At(onB[i]) - p) * t;
        }
        if (!smooth || a is PolyPath && b is PolyPath) return PolyPath.Through(points, closed);
        bool round = closed && !Kinks(a) && !Kinks(b);
        return NurbsPath.Through(CurveKit.Distinct(points, round), round);

        static bool Kinks(CurvePath curve) => curve.Tangent(0) * curve.Tangent(1) < 1 - 1e-6;
    }

    // How far along the curve its corners are, from 0 to 1.
    private static double[] Corners(CurvePath curve)
    {
        if (curve is PolyPath path) return Array.ConvertAll(path.Lengths[1..^1], l => l / path.Length);
        var pieces = curve.Pieces();
        var corners = new double[pieces.Length - 1];
        double length = 0;
        for (int i = 0; i < corners.Length; i++) corners[i] = (length += pieces[i].Length) / curve.Length;
        return corners;
    }

    private static NurbsPath Rebuild(CurvePath curve, int count, int degree = 3)
    {
        int least = curve.IsClosed ? 3 : 2;
        if (count < least) throw new ArgumentException($"count must be at least {least}{(curve.IsClosed ? " for a closed curve" : "")}.");
        ExpansionBudget.Check(count);
        return NurbsPath.Fit(curve, count, CurveKit.Degree(degree, count));
    }

    // The method of Douglas and Peucker: keep the point farthest from the line between two kept points until
    // none is farther than the tolerance.
    private static PolyPath Simplify(CurvePath curve, double tolerance)
    {
        CurveKit.Positive(tolerance, "tolerance");
        if (curve is not PolyPath path) return curve.Flatten(tolerance);
        var points = path.Points;
        var keep = new bool[points.Length];
        keep[0] = keep[^1] = true;
        var open = new Stack<(int From, int To)>();
        open.Push((0, points.Length - 1));
        while (open.Count > 0)
        {
            var (from, to) = open.Pop();
            double most = tolerance * tolerance;
            int farthest = -1;
            for (int i = from + 1; i < to; i++)
            {
                double distance = SegmentTree.Distance(points[i], points[from], points[to], out _);
                if (distance > most) (most, farthest) = (distance, i);
            }
            if (farthest < 0) continue;
            keep[farthest] = true;
            open.Push((from, farthest));
            open.Push((farthest, to));
        }
        var kept = points.Where((_, i) => keep[i]).ToArray();
        // An outline smaller than the tolerance has nothing left to show.
        return kept.Length > 2 || !path.IsClosed ? new(kept) : throw new ArgumentException("tolerance is larger than the curve.");
    }

    // Chaikin's method: replace each corner by the points a quarter along both of its sides.
    private static PolyPath Smooth(CurvePath curve, int count = 1)
    {
        if (curve is not PolyPath path) throw new ArgumentException("smooth_curve needs a polyline. This curve is smooth already.");
        if (count is < 0 or > 20) throw new ArgumentException("count must be from 0 to 20.");
        var points = path.Points;
        bool closed = path.IsClosed;
        for (int round = 0; round < count && points.Length > 2; round++)
        {
            int sides = points.Length - 1;
            ExpansionBudget.Check(2L * sides);
            var next = new Point3d[closed ? 2 * sides + 1 : 2 * sides];
            for (int i = 0; i < sides; i++)
            {
                var side = points[i + 1] - points[i];
                next[2 * i] = points[i] + side * 0.25;
                next[2 * i + 1] = points[i] + side * 0.75;
            }
            if (closed) next[^1] = next[0];
            else (next[0], next[^1]) = (points[0], points[^1]);
            points = next;
        }
        return new(points);
    }
}
