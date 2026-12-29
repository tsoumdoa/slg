using Xunit;

namespace Slg;

public class WorkflowRegressionTests
{
    [Theory]
    [InlineData("circel(2)", "circle")]
    [InlineData("rec(2)", "rec(width, height)")]
    [InlineData("frame.centre", ".center")]
    [InlineData("double = n -> n*2; [1,2] |> map(doubel)", "double")]
    public void DraftChecksCatchMistakesWithoutRunning(string code, string expected)
    {
        var error = Assert.Throws<FormatException>(() => Script.Compile(code).CheckNames());
        Assert.Contains("Line 1, column", error.Message);
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void ModulesAreClosedAndUserFunctionsCanShadowBuiltins()
    {
        var error = Assert.Throws<FormatException>(() => Script.Compile("scale(x)", "scale = n -> n * widht").CheckNames());
        Assert.Contains("lib: Line 1", error.Message);
        Script.Compile("rec = n -> n; map = (a,b) -> a+b; rec(map(width, height))").CheckNames();
        Script.Compile("apply = (fn, xs) -> map(xs, fn); apply(scale, values)", "scale = x -> x * 2").CheckNames();
    }

    [Fact]
    public void DistinctComparesRowsByValueInFirstSeenOrder()
    {
        var rows = Assert.IsType<object[]>(Script.Compile("distinct([[2,[1]],[1],[2,[1]],[],[]])").Run());
        Assert.Equal(3, rows.Length);
        Assert.Equal(2d, ((object[])rows[0])[0]);
        Assert.Equal(1d, ((object[])rows[1])[0]);
        Assert.Empty((object[])rows[2]);
    }

    [Fact]
    public void TextKeysAreOrdinalAndStable()
    {
        var sorted = Script.Compile("""["a", "A", "b"] |> sort_by(x -> upper(x))""").Run();
        Assert.Equal(new object[] { "a", "A", "b" }, (object[])sorted);
        Assert.Contains("all Number or all Text", Assert.Throws<InvalidOperationException>(
            () => Script.Compile("""[1, "2"] |> sort_by(n -> n)""").Run()).Message);
    }

    [Fact]
    public void SingletonIndexAndEmptyAverageKeepBranchShape()
    {
        Assert.Equal(4d, Script.Compile("at(4,0)").Run());
        var tree = (Tree)Script.Compile("with_paths([[0],[1]], [[],[3,5]]) |> average()").Run();
        Assert.Empty(tree.Branches["0"]);
        Assert.Equal(4d, tree.Branches["1"].Single());
    }

    [Theory]
    [InlineData("chunk([1],0)", "positive chunk size")]
    [InlineData("\"n = \" + 3", "text(3)")]
    [InlineData("sum = sum([3]); sum([1])", "hides the built-in")]
    public void ActionableErrors(string source, string expected) =>
        Assert.Contains(expected, Assert.Throws<InvalidOperationException>(() => Script.Compile(source).Run()).Message);
}
