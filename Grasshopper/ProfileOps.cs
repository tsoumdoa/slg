using Rhino.Geometry;

namespace Slg;

internal static class ProfileOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        double meter = (double)lib["meter"];
        var trim = (Native)lib["trim"];
        lib["split_curve"] = (Native)(args =>
        {
            if (args is not [var profile, double t] || !(t > 0 && t < 1))
                throw new ArgumentException("Expected split_curve(profile, t) with 0 < t < 1.");
            // Reuse trim's normalized domains, including ellipse angle and rectangle
            // corners. Closed profiles always split at the seam and the requested t.
            object first = trim([profile, 0d, t]);
            try { return new object[] { first, trim([profile, t, 1d]) }; }
            catch { (first as IDisposable)?.Dispose(); throw; }
        });

        lib["fillet"] = (Native)(args =>
        {
            if (args.Length is < 2 or > 3 || args[1] is not double radius || !(radius > 0 && double.IsFinite(radius)))
                throw new ArgumentException("Expected fillet(profile, positive radius [, tolerance]).");
            double tolerance = Geometry.Tolerance(args.ElementAtOrDefault(2), meter);
            if (args[0] is Rectangle3d r && 2 * radius >= Math.Min(r.Width, r.Height))
                throw new ArgumentException("Use a fillet radius below half the shorter rectangle side.");
            return Geometry.WithCurve(args[0], curve =>
            {
                var rounded = Curve.CreateFilletCornersCurve(curve, radius, tolerance, Math.PI / 180);
                if (rounded is { IsValid: true }) return rounded;
                rounded?.Dispose();
                throw new ArgumentException("Could not fillet corners. Check for kinks or try a smaller radius.");
            });
        });

        lib["join_curves"] = (Raw)(args => args.Length is 1 or 2
            ? Join(args[0], Geometry.Tolerance(args.ElementAtOrDefault(1), meter))
            : throw new ArgumentException("Expected join_curves(profiles [, tolerance])."));
    }

    private static object Join(object profiles, double tolerance)
    {
        if (profiles is Tree tree)
            return new Tree(tree.Branches.Select(b => KeyValuePair.Create(b.Key, (object[])Join(b.Value, tolerance))));
        var items = profiles as object[] ?? [profiles];
        if (items.Length == 0) return Array.Empty<object>();
        if (items.All(x => x is object[])) return items.Select(x => (object)Join(x, tolerance)).ToArray();
        if (items.Any(x => x is object[] or Tree))
            throw new ArgumentException("Expected uniform lists of profiles for join_curves.");
        return Geometry.WithCurves(items, curves =>
            Checked(Curve.JoinCurves(curves, tolerance), "Could not join the supplied profiles."));
    }

    private static object[] Checked(Curve[]? curves, string message)
    {
        if (curves is { Length: > 0 } && curves.All(c => c is { IsValid: true }))
        {
            var result = new object[curves.Length];
            for (int i = 0; i < curves.Length; i++) result[i] = curves[i];
            return result;
        }
        if (curves != null) foreach (var curve in curves) curve?.Dispose();
        throw new ArgumentException(message);
    }
}
