using Rhino.Geometry;

namespace Slg;

internal static class CurveOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        Extend(lib, ".closed", item => item is Mesh mesh ? GeometrySolveCache.IsClosed(mesh, static m => m.IsClosed) : null);
        Extend(lib, ".solid", item => item switch
        {
            Mesh mesh => GeometrySolveCache.IsSolid(mesh, static m => m.IsSolid), _ => null
        });
        Extend(lib, ".area", item => item switch
        {
            Mesh m => GeometrySolveCache.Area(m, static mesh => Area(AreaMassProperties.Compute(mesh))), _ => null
        });
        Extend(lib, ".vertices", item => item switch
        {
            Mesh m => GeometrySolveCache.Vertices(m, MeshVertices), _ => null
        });
        Extend(lib, ".faces", item => item is Mesh mesh ? MeshFaces(mesh) : null);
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

    private static double Area(AreaMassProperties? properties)
    {
        using (properties)
            return properties?.Area ?? throw new ArgumentException("Could not compute surface area.");
    }
}
