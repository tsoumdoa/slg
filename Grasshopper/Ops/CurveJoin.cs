using Rhino.Geometry;

namespace Slg;

/// <summary>Chains curves whose ends meet.</summary>
internal static class CurveJoin
{
    internal static CurvePath[] Of(CurvePath[] curves, double tolerance)
    {
        // Ends 2i and 2i + 1 belong to curve i. The partner of an end is the one it connects to.
        var partners = Pair(curves, tolerance);
        var used = new bool[curves.Length];
        var result = new List<CurvePath>();
        for (int i = 0; i < curves.Length; i++)
        {
            if (used[i]) continue;
            // Walk back to where the chain starts. The first curve of the list gives the direction.
            int entry = 2 * i;
            while (partners[entry] is >= 0 and var before && before / 2 != i) entry = before ^ 1;
            bool closed = partners[entry] >= 0;
            // A loop has no start, so it begins at the first curve.
            if (closed) entry = 2 * i;
            var parts = new List<CurvePath>();
            for (int at = entry; at >= 0 && !used[at / 2]; at = partners[at ^ 1])
            {
                used[at / 2] = true;
                parts.Add(at % 2 == 0 ? curves[at / 2] : curves[at / 2].Reversed());
            }
            result.Add(parts.Count == 1 ? parts[0] : Chain(parts, closed));
        }
        return [.. result];
    }

    /// <summary>One curve from parts that follow each other. Moving the ends of polylines closes the gaps that a
    /// tolerance allowed, and polylines next to each other become one.</summary>
    internal static CurvePath Chain(List<CurvePath> parts, bool closed)
    {
        var chain = new List<CurvePath>();
        List<Point3d>? straight = null;
        foreach (var part in parts)
        {
            if (part is PolyPath path)
            {
                if (straight == null) straight = chain.Count > 0 ? [chain[^1].At(1), .. path.Points[1..]] : [.. path.Points];
                else straight.AddRange(path.Points[1..]);
                continue;
            }
            if (straight != null) straight[^1] = part.At(0);
            Flush();
            chain.Add(part);
        }
        if (straight != null && closed) straight[^1] = chain.Count > 0 ? chain[0].At(0) : straight[0];
        Flush();
        return JoinedPath.Of([.. chain], closed);

        void Flush()
        {
            if (straight != null) chain.Add(PolyPath.Through(straight.ToArray(), false));
            straight = null;
        }
    }

    private static int[] Pair(CurvePath[] curves, double tolerance)
    {
        var partners = new int[2 * curves.Length];
        Array.Fill(partners, -1);
        var ends = new Point3d[partners.Length];
        // Cells as large as the tolerance, so an end only looks at the cells around its own.
        var cells = new Dictionary<(long, long, long), List<int>>();
        var pairs = new List<(double Distance, int A, int B)>();
        for (int e = 0; e < ends.Length; e++)
        {
            var curve = curves[e / 2];
            if (curve.IsClosed) continue;
            var p = ends[e] = curve.At(e % 2);
            long x = (long)Math.Floor(p.X / tolerance), y = (long)Math.Floor(p.Y / tolerance), z = (long)Math.Floor(p.Z / tolerance);
            if (!cells.TryGetValue((x, y, z), out var cell)) cells.Add((x, y, z), cell = []);
            // Most ends meet exactly. Pairing those at once keeps a corner with many ends cheap.
            int same = cell.FindIndex(other => other / 2 != e / 2 && ends[other] == p);
            if (same >= 0)
            {
                (partners[e], partners[cell[same]]) = (cell[same], e);
                cell.RemoveAt(same);
                continue;
            }
            for (long i = x - 1; i <= x + 1; i++)
                for (long j = y - 1; j <= y + 1; j++)
                    for (long k = z - 1; k <= z + 1; k++)
                        if (cells.TryGetValue((i, j, k), out var others))
                            foreach (int other in others)
                                if (other / 2 != e / 2 && ends[other].DistanceTo(p) is var distance && distance <= tolerance)
                                    pairs.Add((distance, other, e));
            cell.Add(e);
        }
        pairs.Sort();
        foreach (var (_, a, b) in pairs)
            if (partners[a] < 0 && partners[b] < 0) (partners[a], partners[b]) = (b, a);
        return partners;
    }
}
