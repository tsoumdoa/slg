using Xunit;

namespace Slg;

/// <summary>Everything the editor knows about a declared operation comes from its signature.</summary>
public class OpEditorTests
{
    [Theory]
    [InlineData("remap(3, 0, 10)", "Number")]
    [InlineData("window([origin], 2)", "Point")]
    [InlineData("window([\"a\"], 2) |> map(first)", "Text")]
    [InlineData("iterate(origin, 3, p -> p)", "Point")]
    [InlineData("iterate(origin, 3, p -> p).x", "Number")]
    [InlineData("replace([\"a\"], \"a\", \"b\")", "Text")]
    [InlineData("polygon(origin, 2, 6)", "Curve")]
    [InlineData("vector(:X)", "Vector")]
    [InlineData("point(:X)", "Point")]
    [InlineData("iterate([origin], 3, s -> reverse(s)) |> map(first)", "Point")]
    public void ResultTypesFollowTheSignature(string source, string type) =>
        Assert.Equal(type, Editing.InferOutputs(source)["R"]);

    [Theory]
    [InlineData("r = remap([1, 2], 0, 10)\nr", "List<Number>")]
    [InlineData("r = window([1, 2], 2)\nr", "List<List<Number>>")]
    [InlineData("r = window(tree([[1, 2], [3]]), 2)\nr", "Tree<List<Number>>")]
    [InlineData("r = remap(tree([[1, 2], [3]]), 0, 10)\nr", "Tree<Number>")]
    [InlineData("r = iterate(1, 3, n -> [n])\nr", "List<Number>")]
    [InlineData("r = ramp([0, 0.5], [3, 5, 4])\nr", "List<Number>")]
    [InlineData("r = ramp(0.5, [rgb(0, 0, 0), rgb(255, 255, 255)])\nr", "Color")]
    [InlineData("r = map([0, 1], t -> lerp(origin, origin, t))\nr", "List<Point>")]
    [InlineData("r = iterate([1, 2], 3, s -> reverse(s))\nr", "List<List<Number>>")]
    [InlineData("r = iterate([1, 2], [3, 4], s -> reverse(s))\nr", "List<List<List<Number>>>")]
    [InlineData("r = min([tree([[2], [3]])], 4)\nr", "List<Tree<Number>>")]
    public void HintsShowTheMatchedShape(string source, string type) =>
        Assert.Equal(type, Editing.InferHints(source, null, out _).First(h => h.Name == "r").Type);

    [Theory]
    [InlineData("window(items: Item[], size) → Item[][]", "window([1, 2, 3, 4], 2)")]
    [InlineData("window(size) → Number[][]", "window(2)")]
    [InlineData("iterate(count, step: Value -> Value) → Value[]", "iterate(5, n -> n * 2)")]
    [InlineData("asin(n) → Number", "asin(0.5)")]
    [InlineData("remap(n, low, high, [to_low = 0], [to_high = 1]) → Number", "remap(range(5), 0, 4)")]
    [InlineData("lerp(b: Point, t) → Point", "lerp(point(4m, 2m), 0.25)")]
    [InlineData("lerp(b: Vector, t) → Vector", "lerp(:Z, 0.25)")]
    [InlineData("len(items) → Number", null)]
    public void InsertedCallsReuseTheExample(string signature, string? expected) =>
        Assert.Equal(expected, Editing.Snippet(signature));

    [Fact]
    public void CompletionAndHelpUseTheSignature()
    {
        Assert.Contains("window(size) → Number[][]", Editing.Complete("[1, 2] |> win"));
        Assert.Contains("window(items: Item[], size) → Item[][]", Editing.Complete("win"));
        Assert.DoesNotContain("window(size) → Item[][]", Editing.Complete("3 |> win"));
        Assert.Equal("remap(low, high, [to_low = 0], [to_high = 1]) → Number", Editing.Signature("3 |> remap("));
        Assert.Contains("x → Number", Editing.Complete("iterate(origin, 3, p -> p."));
        // A point also works as a plane, even in a tool that runs without the plug-in.
        Assert.Contains("polygon(radius, sides) → Curve", Editing.Complete("origin |> pol"));
        Editing.CompleteWithReceiver("iterate(1, 3, ", null, null, out _, null, out _, out bool callback);
        Assert.True(callback);
    }
}
