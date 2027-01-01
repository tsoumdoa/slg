using Rhino.Geometry;

namespace Slg;

internal static class CurveOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        Extend(lib, ".closed", item => item is Mesh mesh ? GeometrySolveCache.IsClosed(mesh, static m => m.IsClosed) : null);
        Extend(lib, ".solid", item => item switch
        {
            Brep brep => GeometrySolveCache.IsSolid(brep, static b => b.IsSolid),
            Mesh mesh => GeometrySolveCache.IsSolid(mesh, static m => m.IsSolid), _ => null
        });
        Extend(lib, ".area", item => item switch
        {
            Brep b => GeometrySolveCache.Area(b, static brep => Area(AreaMassProperties.Compute(brep))),
            BrepFace face => GeometrySolveCache.Area(face, FaceArea),
            Surface s => GeometrySolveCache.Area(s, SurfaceArea),
            Mesh m => GeometrySolveCache.Area(m, static mesh => Area(AreaMassProperties.Compute(mesh))), _ => null
        });
        Extend(lib, ".vertices", item => item switch
        {
            Mesh m => GeometrySolveCache.Vertices(m, MeshVertices),
            Brep b => GeometrySolveCache.Vertices(b, BrepVertices), _ => null
        });
        Extend(lib, ".faces", item => item is Mesh mesh ? MeshFaces(mesh) : null);

        lib["surface_at"] = (Native)(args => Evaluate(args, false));
        lib["normal_at"] = (Native)(args => Evaluate(args, true));
    }

    private static void Extend(Dictionary<string, object> lib, string name, Func<object, object?> read)
    {
        var prior = lib.GetValueOrDefault(name) as Native;
        lib[name] = (Native)(args => (args is [var item] ? read(item) : null) ?? prior?.Invoke(args)
            ?? throw new ArgumentException($"Unsupported geometry for {name}."));
    }

    private static object[] MeshVertices(Mesh mesh)
    {
        var points = mesh.Vertices.ToPoint3dArray();
        var result = new object[points.Length];
        for (int i = 0; i < points.Length; i++) result[i] = points[i];
        return result;
    }

    private static object[] BrepVertices(Brep brep)
    {
        var vertices = brep.Vertices;
        var result = new object[vertices.Count];
        for (int i = 0; i < result.Length; i++) result[i] = vertices[i].Location;
        return result;
    }

    private static object[] MeshFaces(Mesh mesh)
    {
        var faces = mesh.Faces;
        var result = new object[faces.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var f = faces[i];
            result[i] = f.IsTriangle
                ? new object[] { (double)f.A, (double)f.B, (double)f.C }
                : new object[] { (double)f.A, (double)f.B, (double)f.C, (double)f.D };
        }
        return result;
    }

    private static double FaceArea(BrepFace face)
    {
        // Untrimmed faces match their underlying surface domain directly.
        if (face.IsSurface) return SurfaceArea(face);
        // Reuse a solve-cached trimmed patch if closest_point already built one.
        if (GeometrySolveCache.TryGetTrimmedFacePatch(face) is { } cachedPatch)
            return Area(AreaMassProperties.Compute(cachedPatch));
        // The underlying surface includes material removed by trimming.
        using var part = face.DuplicateFace(false) ?? throw new ArgumentException("Invalid face.");
        return Area(AreaMassProperties.Compute(part));
    }

    private static double SurfaceArea(Surface surface)
    {
        // Rhino can return null for valid multi-span extrusions, including
        // rectangular walls. The Brep overload integrates those spans.
        if (AreaMassProperties.Compute(surface) is { } properties) return Area(properties);
        using var brep = Brep.CreateFromSurface(surface);
        return Area(brep == null ? null : AreaMassProperties.Compute(brep));
    }

    private static double Area(AreaMassProperties? properties)
    {
        using (properties)
            return properties?.Area ?? throw new ArgumentException("Could not compute surface area.");
    }

    private static object Evaluate(object[] args, bool normal)
    {
        if (args is not [var shape, double u, double v] || !(u >= 0 && u <= 1 && v >= 0 && v <= 1))
            throw new ArgumentException("Expected (surface, u, v) with u and v between 0 and 1.");
        var surface = shape switch
        {
            Surface s => s,
            Brep b when b.Faces.Count == 1 => b.Faces[0],
            _ => throw new ArgumentException("Expected a surface or a single-face Brep.")
        };
        u = surface.Domain(0).ParameterAt(u);
        v = surface.Domain(1).ParameterAt(v);
        if (surface is BrepFace face && face.IsPointOnFace(u, v) == PointFaceRelation.Exterior)
            throw new ArgumentException("UV location falls outside the trimmed face.");
        if (!normal)
        {
            var p = surface.PointAt(u, v);
            return p.IsValid ? p : throw new ArgumentException("Invalid surface point.");
        }
        return FaceOps.OrientedNormal(surface, u, v);
    }
}
