using Xunit;

namespace Slg;

public class LanguageTests
{
    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("a = 1\n(a + 2) * 3", 9)]
    [InlineData("-(4 - 10) / 2", 3)]
    [InlineData("factor = 3\nscale = value -> value * factor\nscale(4)", 12)]
    [InlineData("adder = n -> v -> v + n\nadd3 = adder(3)\nadd3(4)", 7)]
    [InlineData("[] |> len()", 0)]
    [InlineData("[1, [2, [3]], []] |> flatten() |> sum()", 6)]
    public void ScalarExpressions(string source, double expected)
    {
        Assert.Equal(expected, Script.Compile(source).Run());
    }

    [Fact]
    public void MultilinePipePassesPreviousValueAsFirstArgument()
    {
        var script = Script.Compile("""
            square = n -> n * n
            [1,2,3,4]
              |> map(square)
              |> filter(v -> v > 3)
              |> reverse()
              |> take(2)
            """);
        Assert.Equal(new object[] { 16d, 9d }, Assert.IsType<object[]>(script.Run()));
    }

    [Fact]
    public void ReuseHasNoStateBetweenInvocations()
    {
        var script = Script.Compile("shift = n -> n + offset\nshift(2)");
        Assert.Equal(5d, script.Run(new Dictionary<string, object> { ["offset"] = 3d }));
        Assert.Throws<InvalidOperationException>(() => script.Run());
        Assert.Equal(9d, script.Run(new Dictionary<string, object> { ["offset"] = 7d }));
    }

    [Theory]
    [InlineData("a = 1\na = 2\na")]
    [InlineData("sum([1,2]")]
    public void InvalidProgramsFailAtCompileTime(string source)
    {
        Assert.Throws<FormatException>(() => Script.Compile(source));
    }

    [Theory]
    [InlineData("missing(1)")]
    [InlineData("strict([1,2], [3], (x,y) -> x+y)")]
    [InlineData("1 / 0")]
    [InlineData("[1,2] |> filter(x -> x)")]
    public void InvalidCallsFailAtRuntime(string source)
    {
        var script = Script.Compile(source);
        Assert.Throws<InvalidOperationException>(() => script.Run());
    }

    [Theory]
    [InlineData("[1,2,3,4] + [10,20]", 11, 22, 23, 24)]
    [InlineData("shortest([1,2,3,4], [10,20], (x,y) -> x+y)", 11, 22)]
    [InlineData("cycle([1,2,3,4], [10,20], (x,y) -> x+y)", 11, 22, 13, 24)]
    [InlineData("strict([1,2], [10,20], (x,y) -> x+y)", 11, 22)]
    [InlineData("[] + [1]")]
    public void ListMatching(string source, params int[] expected)
    {
        var result = Assert.IsType<object[]>(Script.Compile(source).Run());
        Assert.Equal(expected.Select(x => (double)x), result.Cast<double>());
    }
}
