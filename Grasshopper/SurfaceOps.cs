using Rhino.Geometry;

namespace Slg;

internal static class SurfaceOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        double meter = (double)lib["meter"];
        lib["loft"] = (Raw)(a => a.Length is 1 or 2
            ? Match(a, 0, row =>
            {
                if (row.Length == 2 && row[1] is not bool)
                    throw new ArgumentException("Expected loft(profiles[, closed: Boolean]).");
                bool closed = row.Length == 2 && (bool)row[1];
                var profiles = ((Group)row[0]).Items;
                if (profiles.Length < (closed ? 3 : 2))
                    throw new ArgumentException(closed ? "Closed loft requires at least three sections."
                        : "Loft requires at least two sections.");
                return Build(profiles, curves => Brep.CreateFromLoft(curves, Point3d.Unset, Point3d.Unset,
                    LoftType.Normal, closed), "Loft failed. Check section order, direction and seams.");
            }) : throw new ArgumentException("Expected loft(profiles[, closed])."));

        lib["planar"] = (Raw)(a => a.Length is 1 or 2
            ? Match(a, 0, row =>
            {
                double tolerance = Geometry.Tolerance(row.ElementAtOrDefault(1), meter);
                var loops = ((Group)row[0]).Items;
                if (loops.Any(loop => loop is Line or Arc { IsCircle: false }))
                    throw new ArgumentException("Planar boundaries must be closed. Join open segments first.");
                return Build(loops, curves =>
                {
                    if (curves.Any(c => !c.IsClosed || !c.IsPlanar(tolerance)))
                        throw new ArgumentException("Expected closed planar boundaries.");
                    return Brep.CreatePlanarBreps(curves, tolerance);
                }, "Planar region failed. Check coplanarity, loop crossings and tolerance.");
            }) : throw new ArgumentException("Expected planar(boundaries[, tolerance])."));

        lib["sweep"] = (Raw)(a => a.Length is 2 or 3
            ? Match(a, 1, row =>
            {
                double tolerance = Geometry.Tolerance(row.ElementAtOrDefault(2), meter);
                using var rail = Geometry.CopyCurve(row[0]);
                return Build(((Group)row[1]).Items,
                    curves => Brep.CreateFromSweep(rail, curves, false, tolerance),
                    "Sweep failed. Check section placement and order along the rail.");
            }) : throw new ArgumentException("Expected sweep(rail, sections[, tolerance])."));

        lib["subdivide_uv"] = (Native)(a => a is [var shape, double u, double v]
            ? Subdivide(shape, u, v)
            : throw new ArgumentException("Expected subdivide_uv(surface, uCount, vCount)."));
    }

    // Group the innermost list of profiles before lifting. This keeps section
    // order while still matching rails and options across multiple groups.
    private sealed record Group(object[] Items);

    private static object Pack(object item) => item switch
    {
        object[] { Length: 0 } => Array.Empty<object>(),
        object[] values when values.All(v => v is object[]) => Array.ConvertAll(values, Pack),
        object[] values when values.Any(v => v is object[]) =>
            throw new ArgumentException("Expected a flat list of profiles or nested lists of profiles."),
        object[] values => new Group(values),
        _ => new Group([item])
    };

    private static object Match(object[] args, int profiles, Func<object[], object> operation)
    {
        var trees = args.OfType<Tree>().ToArray();
        if (trees.Length > 0)
        {
            var paths = trees[0].Branches.Keys;
            if (trees.Skip(1).Any(t => !paths.SequenceEqual(t.Branches.Keys)))
                throw new ArgumentException("Tree path mismatch. Match the full paths of all surface inputs.");
            return new Tree(paths.Select(path =>
            {
                var branch = Array.ConvertAll(args, item => item is Tree t ? t.Branches[path] : item);
                for (int i = 0; i < branch.Length; i++)
                    if (i != profiles && args[i] is Tree && branch[i] is object[] { Length: 1 } single)
                        branch[i] = single[0];
                return KeyValuePair.Create(path, (object[])Match(branch, profiles, operation));
            }));
        }
        var packed = (object[])args.Clone();
        packed[profiles] = Pack(args[profiles]);
        return Shapes.Lift(operation, packed);
    }

    private static object[] Build(object[] profiles, Func<Curve[], Brep[]> create, string error)
    {
        var curves = new Curve[profiles.Length];
        try
        {
            for (int i = 0; i < profiles.Length; i++) curves[i] = Geometry.CopyCurve(profiles[i]);
            var result = create(curves);
            if (result is { Length: > 0 } && result.All(b => b is { IsValid: true }))
                return result.Cast<object>().ToArray();
            if (result != null)
                foreach (var piece in result) piece?.Dispose();
            throw new ArgumentException(error);
        }
        finally
        {
            foreach (var curve in curves) curve?.Dispose();
        }
    }

    private static object[] Subdivide(object shape, double u, double v)
    {
        if (!(u >= 1 && v >= 1 && u * v <= 10000 && Math.Truncate(u) == u && Math.Truncate(v) == v))
            throw new ArgumentException("Expected positive integer UV counts with at most 10000 panels.");
        var surface = shape switch
        {
            Surface s => s,
            Brep b when b.Faces.Count == 1 => b.Faces[0],
            _ => throw new ArgumentException("Expected a surface or single-face Brep.")
        };
        // Trimming the underlying rectangular domain would restore holes and
        // material outside non-rectangular face boundaries.
        if (surface is BrepFace { IsSurface: false })
            throw new ArgumentException("UV subdivision requires an untrimmed face.");
        var du = surface.Domain(0);
        var dv = surface.Domain(1);
        var rows = new object[(int)u];
        try
        {
            for (int i = 0; i < rows.Length; i++)
            {
                var row = new object[(int)v];
                rows[i] = row;
                var span = new Interval(du.ParameterAt(i / u), du.ParameterAt((i + 1) / u));
                for (int j = 0; j < row.Length; j++)
                {
                    row[j] = surface.Trim(span, new Interval(dv.ParameterAt(j / v), dv.ParameterAt((j + 1) / v)))
                        ?? throw new ArgumentException($"Could not trim UV panel ({i}, {j}).");
                }
            }
            return rows;
        }
        catch
        {
            foreach (var row in rows.OfType<object[]>())
                foreach (var panel in row.OfType<Surface>()) panel.Dispose();
            throw;
        }
    }
}
