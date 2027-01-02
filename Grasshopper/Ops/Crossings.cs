using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace Slg;

/// <summary>Where two curves meet. Lines, polylines, circles and arcs need no kernel.</summary>
internal static class Crossings
{
    /// <summary>A meeting point or a shared stretch, as distances along the first curve.</summary>
    private readonly record struct Hit(double From, double To, bool Shared);

    /// <summary>Points on the first curve in its direction. A shared stretch gives both of its ends.</summary>
    internal static Point3d[] Of(CurvePath a, CurvePath b, double tolerance)
    {
        var hits = new List<Hit>();
        if (!Meet(a, 0, b, tolerance, hits)) return Kernel(a, b, tolerance);
        var points = new List<Point3d>();
        foreach (var hit in Merge(hits, a, tolerance))
        {
            var start = a.At(a.AtLength(hit.From));
            points.Add(start);
            if (hit.Shared && a.At(a.AtLength(hit.To)) is var end && end != start) points.Add(end);
        }
        return [.. points];
    }

    internal static Point3d[] Of(Line a, Line b, double tolerance)
    {
        double length = a.From.DistanceTo(a.To);
        if (!(length > 0 && b.From != b.To)) throw new ArgumentException("intersections needs lines with a length.");
        if (Segments(a.From, a.To, b.From, b.To, tolerance) is not { } hit) return [];
        var start = CurveQueries.At(a, hit.From / length);
        return hit.Shared && CurveQueries.At(a, hit.To / length) is var end && end != start ? [start, end] : [start];
    }

    private static Point3d[] Kernel(CurvePath a, CurvePath b, double tolerance) => a.WithCurve(left => b.WithCurve(right =>
    {
        using var events = Intersection.CurveCurve(left, right, tolerance, tolerance)
            ?? throw new ArgumentException("These curves could not be intersected.");
        var points = new List<Point3d>(events.Count);
        foreach (var hit in events)
        {
            points.Add(hit.PointA);
            if (hit.IsOverlap) points.Add(hit.PointA2);
        }
        return points.ToArray();
    }));

    // Neighboring segments find the same corner twice, and a shared stretch in pieces.
    private static List<Hit> Merge(List<Hit> hits, CurvePath a, double tolerance)
    {
        hits.Sort((l, r) => l.From.CompareTo(r.From));
        var merged = new List<Hit>();
        foreach (var hit in hits)
        {
            if (merged.Count > 0 && hit.From <= merged[^1].To + tolerance)
                merged[^1] = new(merged[^1].From, Math.Max(merged[^1].To, hit.To), merged[^1].Shared || hit.Shared);
            else merged.Add(hit);
        }
        // The end of a closed curve is its start.
        if (a.IsClosed && merged.Count > 1 && merged[0].From <= tolerance && merged[^1].To >= a.Length - tolerance)
        {
            var (first, last) = (merged[0], merged[^1]);
            merged.RemoveAt(merged.Count - 1);
            if (last.Shared)
            {
                merged.RemoveAt(0);
                merged.Add(new(last.From, first.Shared ? first.To : last.To, true));
            }
        }
        return merged;
    }

    // False when only the kernel can answer.
    private static bool Meet(CurvePath a, double start, CurvePath b, double tolerance, List<Hit> hits)
    {
        if (a is JoinedPath chain)
        {
            foreach (var (part, offset) in chain.Parts())
                if (!Meet(part, start + offset, b, tolerance, hits)) return false;
            return true;
        }
        if (b is JoinedPath others)
        {
            foreach (var (part, _) in others.Parts())
                if (!Meet(a, start, part, tolerance, hits)) return false;
            return true;
        }
        switch (a, b)
        {
            case (PolyPath left, PolyPath right):
                left.Tree.Meet(right.Tree, tolerance, (i, j) =>
                {
                    double at = start + left.Lengths[i];
                    if (Segments(left.Points[i], left.Points[i + 1], right.Points[j], right.Points[j + 1], tolerance) is { } hit)
                        hits.Add(new(at + hit.From, at + hit.To, hit.Shared));
                });
                return true;
            case (PolyPath path, OvalPath { IsRound: true } arc):
                foreach (double distance in Round(path, arc, tolerance)) hits.Add(new(start + distance, start + distance, false));
                return true;
            case (OvalPath { IsRound: true } arc, PolyPath path):
                foreach (double distance in Round(path, arc, tolerance)) AddOn(arc, path.At(path.AtLength(distance)));
                return true;
            case (OvalPath { IsRound: true } left, OvalPath { IsRound: true } right):
                return Rounds(left, right, tolerance, p => AddOn(left, p));
            default: return false;
        }

        void AddOn(CurvePath curve, Point3d point)
        {
            double distance = start + curve.Closest(point) * curve.Length;
            hits.Add(new(distance, distance, false));
        }
    }

    // Work in distances along each segment. A hit lies on the first one, even if the second misses it by
    // less than the tolerance.
    private static Hit? Segments(Point3d a, Point3d a2, Point3d b, Point3d b2, double tolerance)
    {
        Vector3d along = a2 - a, other = b2 - b, delta = b - a;
        double length = along.Length, otherLength = other.Length;
        Vector3d u = along / length, v = other / otherLength, normal = Vector3d.CrossProduct(u, v);
        double square = normal * normal, limit = tolerance * tolerance;
        // A tiny angle can still separate the ends of two long segments by much more than the tolerance, so
        // test both ends of the stretch they could share.
        if (square == 0 || square <= 1e-28 && Math.Sqrt(square) * Math.Min(length, otherLength) <= tolerance)
        {
            double from = delta * u, to = (b2 - a) * u;
            double low = Math.Clamp(Math.Min(from, to), 0, length), high = Math.Clamp(Math.Max(from, to), 0, length);
            bool nearLow = Near(low), nearHigh = Near(high);
            if (nearLow && nearHigh) return new(low, high, high > low);
            if (square == 0) return nearLow ? new(low, low, false) : nearHigh ? new(high, high, false) : null;
        }
        double x = Math.Clamp(Vector3d.CrossProduct(delta, v) * normal / square, 0, length);
        // Where the infinite lines meet beyond an end, the closest place on both segments counts.
        SegmentTree.Distance(a + u * x, b, b2, out double t);
        x = Math.Clamp((b + other * t - a) * u, 0, length);
        return Near(x) ? new(x, x, false) : null;

        bool Near(double at) => SegmentTree.Distance(a + u * at, b, b2, out _) <= limit;
    }

    // Distances along a polyline where it meets a circle or an arc.
    private static List<double> Round(PolyPath path, OvalPath arc, double tolerance)
    {
        var found = new List<double>();
        double radius = arc.RadiusX;
        foreach (int i in path.Tree.Near(arc.Plane.Origin, radius + tolerance))
        {
            Point3d a = Local(path.Points[i], arc.Plane), b = Local(path.Points[i + 1], arc.Plane);
            double length = a.DistanceTo(b);
            if (Math.Abs(a.Z) <= tolerance && Math.Abs(b.Z) <= tolerance)
            {
                double dx = (b.X - a.X) / length, dy = (b.Y - a.Y) / length;
                double middle = -(a.X * dx + a.Y * dy), miss = Math.Abs(a.X * dy - a.Y * dx);
                if (miss > radius + tolerance) continue;
                double half = miss < radius ? Math.Sqrt((radius - miss) * (radius + miss)) : 0;
                Try(middle - half);
                if (half > 0) Try(middle + half);
            }
            else if (Math.Min(a.Z, b.Z) <= tolerance && Math.Max(a.Z, b.Z) >= -tolerance)
                Try(length * (a.Z == b.Z ? 0 : Math.Clamp(a.Z / (a.Z - b.Z), 0, 1)));

            void Try(double at)
            {
                if (at < -tolerance || at > length + tolerance) return;
                at = Math.Clamp(at, 0, length);
                double f = at / length, x = a.X + f * (b.X - a.X), y = a.Y + f * (b.Y - a.Y);
                if (Math.Abs(double.Hypot(x, y) - radius) <= tolerance && Covers(arc, x, y, tolerance)) found.Add(path.Lengths[i] + at);
            }
        }
        return found;
    }

    // Two circles or arcs. False when they lie on the same circle.
    private static bool Rounds(OvalPath a, OvalPath b, double tolerance, Action<Point3d> add)
    {
        double r = a.RadiusX, s = b.RadiusX;
        var center = Local(b.Plane.Origin, a.Plane);
        if (Vector3d.CrossProduct(a.Plane.ZAxis, b.Plane.ZAxis).Length * s <= tolerance)
        {
            if (Math.Abs(center.Z) > tolerance) return true;
            double apart = double.Hypot(center.X, center.Y);
            if (apart <= tolerance && Math.Abs(r - s) <= tolerance) return false;
            if (apart > r + s + tolerance || apart < Math.Abs(r - s) - tolerance || apart == 0) return true;
            double x = Math.Clamp((apart * apart + (r - s) * (r + s)) / (2 * apart), -r, r), y = Math.Sqrt((r - x) * (r + x));
            double dx = center.X / apart, dy = center.Y / apart;
            Try(dx * x - dy * y, dy * x + dx * y);
            if (y > 0) Try(dx * x + dy * y, dy * x - dx * y);
            return true;
        }
        // The second circle passes through the plane of the first at up to two angles.
        double cos = s * (b.Plane.XAxis * a.Plane.ZAxis), sin = s * (b.Plane.YAxis * a.Plane.ZAxis), reach = double.Hypot(cos, sin);
        if (Math.Abs(center.Z) > reach + tolerance) return true;
        double turn = Math.Atan2(sin, cos), spread = Math.Acos(Math.Clamp(-center.Z / reach, -1, 1));
        for (int side = -1; side <= 1; side += 2)
        {
            var (y, x) = Math.SinCos(turn + side * spread);
            var p = Local(b.Plane.Origin + b.Plane.XAxis * (s * x) + b.Plane.YAxis * (s * y), a.Plane);
            if (Math.Abs(double.Hypot(p.X, p.Y) - r) <= tolerance) Try(p.X, p.Y);
            if (spread == 0) break;
        }
        return true;

        void Try(double x, double y)
        {
            if (!Covers(a, x, y, tolerance)) return;
            var point = a.Plane.Origin + a.Plane.XAxis * x + a.Plane.YAxis * y;
            var other = Local(point, b.Plane);
            if (Covers(b, other.X, other.Y, tolerance)) add(point);
        }
    }

    private static Point3d Local(Point3d point, Plane plane)
    {
        var offset = point - plane.Origin;
        return new(offset * plane.XAxis, offset * plane.YAxis, offset * plane.ZAxis);
    }

    private static bool Covers(OvalPath arc, double x, double y, double tolerance)
    {
        double turn = arc.Turn(Math.Atan2(y, x) - arc.Start), slack = tolerance / arc.RadiusX;
        return turn <= Math.Abs(arc.Sweep) + slack || turn >= Math.Tau - slack;
    }
}
