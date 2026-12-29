using Xunit;

namespace Slg;

public class ModelHintsTests
{
    [Theory]
    [InlineData("rec(2, 3) |> offset(1) |> fillet(0.2)", "Curve")]
    [InlineData("line(origin,point(1,2)) |> split_curve(0.4)", "Line")]
    [InlineData("profiles |> join_curves() |> divide_length(2)", "Point")]
    [InlineData("intersections(a, b)", "Point")]
    [InlineData("loft([a, b]) |> subdivide_uv(2, 3)", "Surface")]
    [InlineData("sweep(rail, profiles) |> cap()", "Brep")]
    [InlineData("planar(boundaries) |> closest_point(origin)", "Point")]
    [InlineData("circle(1) |> solid_extrude(:Z) |> difference(b).volume", "Number")]
    [InlineData("box(1,2,3) |> union(other) |> intersection(sphere(1))", "Brep")]
    [InlineData("mesh(pts, faces) |> triangulate() |> flip_mesh().normals", "Vector")]
    [InlineData("mesh(pts, faces) |> set_vertex(0, origin).face_normals", "Vector")]
    public void GeometryResultsHaveWireTypes(string source, string expected) =>
        Assert.Equal(expected, Editing.InferOutputs(source)["R"]);

    [Fact]
    public void PipeSignaturesNarrowToApplicableModelOperations()
    {
        Assert.Contains("split_curve(t) → Line[]", Editing.Signature("line(origin,pt) |> split_curve("));
        Assert.Contains("normals → Vector[]", Editing.Complete("mesh(pts, faces)."));
        Assert.DoesNotContain(Editing.Complete("mesh(pts, faces) |> "), s => s.StartsWith("loft("));
        Assert.Contains(Editing.Complete("planar(boundaries) |> "), s => s.StartsWith("normal_at("));
        Assert.Contains("volume → Number", Editing.Complete("solid_extrude(rec(1,1), :Z)."));
    }

    private const string Custom =
        "locate = overload((p: Plane, d = 60mm) -> move(p, d), (p: Point) -> p.x, (ps: List) -> first(ps)); ";

    [Theory]
    [InlineData("world_xy |> locate()", "Plane")]
    [InlineData("origin |> locate()", "Number")]
    [InlineData("locate([origin])", "Point")]
    [InlineData("map([origin], locate)", "Number")]
    [InlineData("locate(range(4))", "Number")]
    [InlineData("locate(loft(profiles))", "Brep")]
    [InlineData("locate(first([origin]))", "Number")]
    public void CustomCallsUseTypesDefaultsAndCollections(string call, string expected) =>
        Assert.Equal(expected, Editing.InferOutputs(Custom + call)["R"]);

    [Fact]
    public void TypedLocalHintsAreAvailableDuringEditing()
    {
        Assert.Contains("Plane", Editing.Complete("f = (a: Pl"));
        Assert.DoesNotContain("Plane", Editing.Complete("out { first: origin, second: Pl"));
        Assert.Contains("x → Vector", Editing.Complete("f = (a: Plane) -> a."));
        Assert.Contains("locate(d = ...)", Editing.Complete(Custom + "world_xy |> loc"));
        Assert.Equal("locate()", Editing.Signature(Custom + "origin |> locate("));
        Assert.Equal("locate(ps: List)", Editing.Signature(Custom + "locate([world_xy]"));
        Assert.Empty(Editing.InferOutputs(Custom + "locate(unknown)"));
        Assert.Empty(Editing.InferOutputs("f = overload((p: Point) -> p, (v: Point) -> v.x); f(origin)"));
    }
}
