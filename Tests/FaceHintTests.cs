using Xunit;

namespace Slg;

public class FaceHintTests
{
    private static readonly Dictionary<string, string> Types = new()
    {
        ["body"] = "Brep", ["skin"] = "Surface", ["net"] = "Mesh", ["bodies"] = "List<Brep>"
    };

    [Fact]
    public void FaceAndMeshResultsAreDistinct()
    {
        Assert.Contains("faces → Brep[]", Editing.Complete("body.", types: Types));
        Assert.Contains("faces → Number[][]", Editing.Complete("net.", types: Types));
        Assert.Contains("faces → Brep[] or Number[][]", Editing.Complete("unknown."));
        Assert.Empty(Editing.InferOutputs("unknown.faces"));
        Assert.Contains("normal → Vector", Editing.Complete("skin.", types: Types));
        Assert.Contains("normal → Vector", Editing.Complete("net.", types: Types));
        Assert.Contains("explode() → Brep[]", Editing.Complete("body |> ex", types: Types));
        Assert.Equal("explode() → Brep[]", Editing.Signature("body |> explode(", Types));
        Assert.Contains("explode() → Mesh[]", Editing.Complete("net |> explode", types: Types));
    }

    [Theory]
    [InlineData("body.faces |> sort_by(f -> f.", "Brep", "area → Number")]
    [InlineData("body |> explode() |> sort_by(f -> f.area) |> filter(s -> s.no", "Brep", "normal → Vector")]
    [InlineData("out { low: first(sort_by(body.faces, f -> f.area)).normal.", "Vector", "z → Number")]
    [InlineData("body |> explode() |> filter(f -> dot(f.normal.", "Vector", "length → Number")]
    [InlineData("body.faces |> sort_by(f -> f.area) |> last() |> ex", "Brep", "explode() → Brep[]")]
    [InlineData("rec(4,3) |> fillet(0.1) |> extrude(:Z).", "Surface", "normal → Vector")]
    public void UnfinishedFaceSelectionsKeepContext(string prefix, string receiver, string candidate)
    {
        Assert.Equal(receiver, Editing.ReceiverType(prefix, Types));
        Assert.Contains(candidate, Editing.Complete(prefix, types: Types));
    }

    [Theory]
    [InlineData("")]
    [InlineData("body")]
    [InlineData("// body.")]
    [InlineData("body |> explode() |> filter(")]
    [InlineData("body |> explode() |> filter(f -> \"f.")]
    public void NonReceiverPrefixesHaveNoContext(string prefix) =>
        Assert.Empty(Editing.ReceiverType(prefix, Types));

    [Theory]
    [InlineData("net |> explode() |> sort_by(f -> f.area) |> filter(f -> f.normal.z > 0)", "List<Mesh>")]
    [InlineData("explode(box(4, 2, 3))", "List<Rectangle>")]
    [InlineData("net |> explode() |> bounds()", "List<Box>")]
    [InlineData("net |> explode() |> bounds_all()", "Box")]
    [InlineData("body.faces |> bounds_all(world_yz)", "Box")]
    [InlineData("body.faces", "List<Brep>")]
    [InlineData("net.faces", "List<List<Number>>")]
    [InlineData("explode(bodies)", "List<List<Brep>>")]
    [InlineData("bodies.faces", "List<List<Brep>>")]
    [InlineData("body |> explode() |> filter(f -> f.normal.z > 0) |> sort_by(f -> f.area)", "List<Brep>")]
    [InlineData("first(body.faces).normal", "Vector")]
    public void DisplayedCollectionTypesTrackActualShape(string source, string expected)
    {
        var hints = Editing.InferHints("result = " + source + "\nresult", Types, out _);
        Assert.Equal(expected, hints.Single(h => h.Start == 0).Type);
    }
}
