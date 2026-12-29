using Xunit;

namespace Slg;

public class TreeHintTests
{
    private static readonly Dictionary<string, string> Wires = new()
    {
        ["pts"] = "Tree<Point>", ["frames"] = "Tree<Plane>", ["heights"] = "Tree<Number>"
    };

    [Theory]
    [InlineData("pts |> map_index((p, i) -> p.z + i)", "Tree<Number>")]
    [InlineData("[origin] |> map_index((p, i) -> [p, p])", "List<List<Point>>")]
    [InlineData("pts |> filter_index((p, i) -> i > 0)", "Tree<Point>")]
    [InlineData("pts |> map_branches((items, path) -> last(path))", "Tree<Number>")]
    [InlineData("pts |> map_branches((items, path) -> first(items).z)", "Tree<Number>")]
    [InlineData("pts |> filter_branches((items, path) -> len(items) > 0)", "Tree<Point>")]
    [InlineData("pts |> item_at([0, 2, 3], 1)", "Point")]
    [InlineData("with_paths([[0, 2], [4, 5]], [[], [origin]])", "Tree<Point>")]
    [InlineData("with_paths([[0, 2]], [[[origin]]]) |> item_at([0, 2], 0)", "List<Point>")]
    [InlineData("pts |> repath(path -> reverse(path)) |> simplify()", "Tree<Point>")]
    [InlineData("pts |> align_parent(frames)", "Tree<Plane>")]
    [InlineData("frames |> parent_branch([0, 2, 3])", "List<Plane>")]
    [InlineData("pts |> match_parent(frames, (p, f) -> p - f.origin)", "Tree<Vector>")]
    [InlineData("pts |> match_parent(heights, (p, h) -> p.z * h, \"cycle\")", "Tree<Number>")]
    public void PreservesResultShape(string expr, string type)
    {
        var hints = Editing.InferHints("result = " + expr + "\nresult", Wires, out _);
        Assert.Equal(type, hints.Single(h => h.Start == 0).Type);
    }

    [Theory]
    [InlineData("pts |> match_parent(frames, (p, f) -> f.", "origin → Point")]
    [InlineData("pts |> match_parent(frames, (p, f) -> p.", "z → Number")]
    [InlineData("pts |> filter_index((p, i) -> p.", "z → Number")]
    [InlineData("frames |> filter_branches((items, path) -> first(items).", "origin → Point")]
    [InlineData("frames |> parent_branch([0, 2]) |> first().", "origin → Point")]
    [InlineData("frames |> map_branches((items, path) -> first(items).origin.", "x → Number")]
    public void ShowsMemberSuggestionsInsideCallbacks(string prefix, string member) =>
        Assert.Contains(member, Editing.Complete(prefix, types: Wires));

    [Fact]
    public void IndexedAndBranchCallbacksExposeNumericContext()
    {
        var hints = Editing.InferHints("pts |> map_index((p,i) -> p.z + i) |> repath(path -> reverse(path))", Wires, out _);
        Assert.Contains(hints, h => h.Name == "i" && h.Type == "Number");
        Assert.Contains(hints, h => h.Name == "path" && h.Type == "List<Number>");
        Assert.Equal("match_parent(lookup: Tree, function, [mode: Text]) → Tree",
            Editing.Signature("pts |> match_parent(", Wires));
    }
}
