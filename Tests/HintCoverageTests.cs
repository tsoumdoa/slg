using Xunit;

namespace Slg;

public class HintCoverageTests
{
    [Theory]
    [InlineData("world_xy.x.", "length → Number")]
    [InlineData("plane(origin, :Z).", "x → Vector")]
    [InlineData("world_xy |> move(:Y, 60).", "origin → Point")]
    [InlineData("sphere(1).plane.", "z → Vector")]
    [InlineData("box(1,2,3).", "volume → Number")]
    [InlineData("cylinder(4,2).", "axis → Vector")]
    [InlineData("ellipse(2,3).", "radius_x → Number")]
    [InlineData("arc(2,90deg).", "angle → Number")]
    [InlineData("interval(0,1).", "end → Number")]
    [InlineData("rgb(1,2,3).", "blue → Number")]
    [InlineData("line(origin, point(1,0)).", "closed → Boolean")]
    [InlineData("if(true, origin, point(2,0)).", "x → Number")]
    [InlineData("partition([world_xy], p -> p.", "origin → Point")]
    public void MemberTypeFollowsItsReceiver(string prefix, string expected) =>
        Assert.Contains(expected, Editing.Complete(prefix));

    [Fact]
    public void SignaturesRespectOverloadArityAndPipedTypes()
    {
        Assert.Equal(["x → Vector", "y → Vector", "z → Vector"], Editing.Complete("p = world_xy; p |> p."));
        Assert.DoesNotContain("dx", Editing.Signature("move(world_xy, :X, "));
        Assert.Contains("move(distance)", Editing.Signature("world_xy |> move("));
        Assert.DoesNotContain("move(distance)", Editing.Signature("origin |> move("));
        Assert.Contains("move(axis: Vector, distance)", Editing.Signature("world_xy |> move(:Z, "));
        Assert.DoesNotContain("dx", Editing.Signature("world_xy |> move(:Z, "));
        Assert.Contains("circle(radius)", Editing.Signature("world_xy |> circle("));
        Assert.StartsWith("cylinder(height)", Editing.Signature("circle(4) |> cylinder("));
        Assert.DoesNotContain(Editing.Complete("world_xy |> "), x => x.StartsWith("trim("));
        Assert.Contains(Editing.Complete("world_xy |> "), x => x.StartsWith("local_point("));
        Assert.Contains("X → Vector", Editing.Complete("move(origin, :"));
        Assert.Contains("origin", Editing.Complete("out { pt: "));
    }

    [Fact]
    public void CommentsAndStringsDoNotLeakIntoCompletions()
    {
        Assert.Empty(Editing.Complete("text(\"world_xy."));
        Assert.Empty(Editing.Complete("text(\"url\") // world_xy."));
        Assert.Contains("x → Vector", Editing.Complete("s = \"https://host/(\"; world_xy."));
        Assert.StartsWith("contains(", Editing.Signature("contains(\"a//(b\", "));
    }

    [Theory]
    [InlineData("p = world_yz; p |> p.x |> 60", "Plane")]
    [InlineData("p = world_yz; p |> :Z |> 60", "Plane")]
    [InlineData("is_type(origin, \"Point\") and not false", "Boolean")]
    [InlineData("range(5) |> map(n -> if(n > 2, origin, point(n, 0)))", "Point")]
    [InlineData("compose(translation(:X), scaling(origin, 2))", "Transform")]
    [InlineData("type_of(world_xy)", "Text")]
    [InlineData("world_xy |> rec(2, 3) |> bounds()", "Box")]
    [InlineData("interval(1,2).start", "Number")]
    public void NewOutputsHaveUsableWireTypes(string source, string expected) =>
        Assert.Equal(expected, Editing.InferOutputs(source)["R"]);
}
