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
