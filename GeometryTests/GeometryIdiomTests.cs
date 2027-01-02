using Rhino.Geometry;
using Xunit;

namespace Slg;

/// <summary>Scripts and examples evaluated in a millimeter model.</summary>
public class GeometryIdiomTests
{
    internal static readonly IReadOnlyDictionary<string, object> Library = Geometry.Library(1000);

    public static TheoryData<Idiom> Idioms() => Idiom.Load();

    [Theory]
    [MemberData(nameof(Idioms), DisableDiscoveryEnumeration = true)]
    public void Runs(Idiom idiom) => idiom.Check(Library, Show);

    public static TheoryData<string> Names()
    {
        // The plug-in declares its operations when it loads. Before that the catalogue only holds the core.
        Assert.NotEmpty(Library);
        return new(Catalog.Current.Declared.Select((op, i) => $"{i} {op.Name}"));
    }

    [Theory]
    [MemberData(nameof(Names), DisableDiscoveryEnumeration = true)]
    public void EveryExampleRuns(string name)
    {
        var op = Catalog.Current.Declared[int.Parse(name.Split(' ')[0])];
        Assert.EndsWith(".", op.Help);
        var script = Script.Compile(op.Example);
        script.CheckNames();
        Assert.Empty(script.InputNames(Library.Keys));
        if (!op.NeedsRhino) script.Run(library: Library);
        Assert.Equal(Editing.Format(op.Example), op.Example);
    }

    internal static string? Show(object value)
    {
        return value switch
        {
            Point3d p => Coordinates(p.X, p.Y, p.Z),
            Vector3d v => Coordinates(v.X, v.Y, v.Z),
            Plane p => $"Plane {Show(p.Origin)} {Show(p.XAxis)} {Show(p.YAxis)}",
            Color c => c.A == 255 ? $"#{c.R:x2}{c.G:x2}{c.B:x2}" : $"#{c.R:x2}{c.G:x2}{c.B:x2}{c.A:x2}",
            PolyPath path => "Curve " + Idiom.Show(path.Points.Select(p => (object)p).ToArray(), Show),
            PolyMesh mesh => $"Mesh {mesh.Vertices.Length} vertices {mesh.FaceCount} faces",
            _ => Geometry.TypeName(value.GetType())
        };
        static string Coordinates(params double[] values) => "(" + string.Join(", ", values.Select(v => Idiom.Show(v))) + ")";
    }
}
