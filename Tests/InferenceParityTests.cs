using Xunit;

namespace Slg;

public class InferenceParityTests
{
    private const string Choose =
        """choose = overload((n: Number) -> 1, (l: List) -> "L", (t: Tree) -> true); """;

    [Theory]
    [InlineData("if(false, n -> n + 1, n -> \"ok\")(1)", "Text")]
    [InlineData("if(true, n -> n + 1, n -> \"ok\")(1)", "Number")]
    [InlineData("map([2], if(false, n -> n + 1, n -> \"ok\"))", "List<Text>")]
    [InlineData("\"ab\" + \"cd\"", "Text")]
    [InlineData("choose(average([]))", "Text")]
    [InlineData("choose(max([]))", "Text")]
    [InlineData("choose(min([]))", "Text")]
    [InlineData("choose(min([1]))", "Number")]
    [InlineData("choose(first([]))", "Text")]
    [InlineData("choose(last([]))", "Text")]
    [InlineData("choose(sum([]))", "Number")]
    [InlineData("map(series([0,1], 1, 2), choose)", "List<Text>")]
    [InlineData("map(series(0, [1,2], 2), choose)", "List<Text>")]
    [InlineData("map(series(0, 1, [2,3]), choose)", "List<Text>")]
    [InlineData("map(range([1,2]), choose)", "List<Text>")]
    [InlineData("map(range(0, [1,2]), choose)", "List<Text>")]
    [InlineData("map(range(0, 3, [1,2]), choose)", "List<Text>")]
    [InlineData("map(range(tree([1,2])), choose)", "Tree<Text>")]
    [InlineData("map(range(0, tree([1,2])), choose)", "Tree<Text>")]
    [InlineData("map(series(tree([0,1]), 1, 2), choose)", "Tree<Text>")]
    [InlineData("choose(series(tree([0,1]),1,2))", "Boolean")]
    [InlineData("choose(range(0,tree([1,2])))", "Boolean")]
    [InlineData("choose(join([\"a\",\"b\"],tree([\",\"])))", "Boolean")]
    [InlineData("choose(drop([1,2],tree([1])))", "Boolean")]
    [InlineData("choose(first(map([1], i -> tree([i]))))", "Boolean")]
    [InlineData("choose(at(map([1], i -> tree([i])), 0))", "Boolean")]
    [InlineData("choose(first(map([1], i -> [i])))", "Text")]
    [InlineData("choose(item_at(map(tree([1]), i -> tree([i])), 0, 0))", "Boolean")]
    [InlineData("choose(item_at(branches(tree([1]), items -> tree(items)), 0, 0))", "Boolean")]
    [InlineData("choose(first(scan([1], tree([1]), (s,i) -> s)))", "Boolean")]
    [InlineData("choose(first(range(0)))", "Text")]
    [InlineData("choose(first(range(3, 3, 2)))", "Text")]
    [InlineData("choose(last(series(0,1,0)))", "Text")]
    [InlineData("choose(first(reverse([])))", "Text")]
    [InlineData("choose(first(take([2],0)))", "Text")]
    [InlineData("choose(first(drop(2, [1])))", "Text")]
    [InlineData("choose(first(drop([1,2], 1)))", "Number")]
    [InlineData("choose(first(drop([1,2], 2)))", "Text")]
    [InlineData("choose(average(filter([2], n -> false)))", "Text")]
    [InlineData("choose(max(filter_index([2], (n,i) -> false)))", "Text")]
    [InlineData("choose(first(indices(range(0), n -> true)))", "Text")]
    [InlineData("choose(first(map_index(range(0), (n,i) -> n)))", "Text")]
    [InlineData("choose(first(contains(range(0), \"a\")))", "Text")]
    [InlineData("choose(first(flat_map([2], n -> [])))", "Text")]
    [InlineData("choose(first(pairwise([1], (a,b) -> a+b)))", "Text")]
    [InlineData("choose(first(branch(filter([1], n -> false), [0])))", "Text")]
    [InlineData("choose(first(concat([], [1])))", "Number")]
    [InlineData("choose(first(concat([[2]], [1])))", "Text")]
    [InlineData("choose(fold([], 0, (s,i) -> i))", "Number")]
    [InlineData("choose(fold(range([1,2]), 0, (s,i) -> i))", "Text")]
    [InlineData("choose(first(scan([[1]], 0, (s,i) -> i)))", "Number")]
    public void DraftMatchesRuntimeShapeAndOverload(string expression, string expected)
    {
        var script = Editing.AnalyzeDraft(Choose + $"v = {expression}; v", "", null, out var hints, out _);
        Assert.Contains(hints, h => h.Name == "v" && h.Type == expected);
        var value = script.RunOutputs()["R"];
        switch (expected)
        {
            case "Number": Assert.IsType<double>(value); break;
            case "Text": Assert.IsType<string>(value); break;
            case "Boolean": Assert.True(Assert.IsType<bool>(value)); break;
            case "List<Text>": Assert.All(Assert.IsType<object[]>(value), v => Assert.IsType<string>(v)); break;
            case "Tree<Text>": Assert.All(Assert.IsType<Tree>(value).Branches["0"], v => Assert.IsType<string>(v)); break;
            default: Assert.Fail(expected); break;
        }
    }

    [Theory]
    [InlineData("min_by([point(1, 2)], p -> p.x)", "Point")]
    [InlineData("max_by(tree([1, 2]), n -> n)", "Tree<Number>")]
    [InlineData("sum_by([1, 2], n -> n * n)", "Number")]
    [InlineData("tabulate(3, i -> point(i, 0))", "List<Point>")]
    [InlineData("grid(2, 3, (r, c) -> point(c, r))", "List<List<Point>>")]
    [InlineData("filter_map([1, 2], n -> n > 1, n -> point(n, 0))", "List<Point>")]
    [InlineData("map([1], i -> tree([i]))", "List<Tree<Number>>")]
    [InlineData("map(tree([1]), i -> tree([i]))", "Tree<Tree<Number>>")]
    [InlineData("map([1], i -> [i])", "List<List<Number>>")]
    [InlineData("map([1], i -> map([i], j -> tree([j])))", "List<List<Tree<Number>>>")]
    public void NestedHintsKeepTreeAndListKindsDistinct(string expression, string expected)
    {
        var hints = Editing.InferHints($"v = {expression}; v", null, out _);
        Assert.Contains(hints, hint => hint.Name == "v" && hint.Type == expected);
    }

    [Fact]
    public void ConditionsPreserveOnlyKnownClosureIdentity()
    {
        const string defs = "a = n -> point(n,0,0); b = n -> circle(n); ";
        Assert.Empty(Editing.InferOutputs(defs + "if(flag, a, b)(1)"));
        Assert.Equal("Point", Editing.InferOutputs(defs + "if(flag, a, a)(1)")["R"]);
        Assert.Contains("radius → Number", Editing.Complete(defs + "flag = false; if(flag, a, b)(1).ra"));
        Assert.Contains("radius → Number", Editing.Complete(defs + "map([1], if(false, a, b))."));
        Assert.DoesNotContain("radius → Number", Editing.Complete(defs + "if(true, a, b)(1)."));
    }

    [Fact]
    public void ModuleSignaturesUseEarlierDefaultsAndKeepKnownFirstArgumentOnExcessComma()
    {
        var module = new Editing.ModuleInfo("_factor = 2; helper = (n: Number, d = n * _factor) -> d; " + Choose);
        Assert.Equal("helper(n: Number, d = ...) → Number", Editing.Signature("helper(", module: module));
        Assert.Equal("choose(n: Number) → Number", Editing.Signature("choose(1,", module: module));
    }
}
