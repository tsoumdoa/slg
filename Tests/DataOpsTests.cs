using Xunit;

namespace Slg;

public class DataOpsTests
{
    private static object Run(string source) => Script.Compile(source).Run();
    private static object[] List(string source) => Assert.IsType<object[]>(Run(source));

    [Theory]
    [InlineData("range(4)", 0, 1, 2, 3)]
    [InlineData("range(6, 0, -2)", 6, 4, 2)]
    [InlineData("range(1, 6, 2)", 1, 3, 5)]
    [InlineData("series(1, 3, 4)", 1, 4, 7, 10)]
    [InlineData("series(7, 0, 2)", 7, 7)]
    [InlineData("max([1, 5, 3], [2, 4])", 2, 5, 4)]
    [InlineData("clamp([-1, 2, 7], 0, 5)", 0, 2, 5)]
    [InlineData("round([-1.5, 0.4, 2.5])", -2, 0, 3)]
    [InlineData("[2, 3, 2, 1] |> distinct() |> drop(1)", 3, 1)]
    [InlineData("indices([8, 9, 3, 7], n -> n > 6)", 0, 1, 3)]
    [InlineData("mask([1,2,3], [false,true])", 2, 3)]
    [InlineData("mask([9,5], [true,false,true])", 9, 5)]
    public void ListOperations(string code, params int[] expected) =>
        Assert.Equal(expected.Select(i => (object)(double)i), List(code));

    [Theory]
    [InlineData("range(0.3, 0.9, 0.3)", 2)]
    [InlineData("range(0.9, 0.3, -0.3)", 2)]
    [InlineData("range(3mm, 18mm, 3mm)", 5)]
    [InlineData("range(0.003m, 0.018m, 0.003m)", 5)]
    [InlineData("range(0.3, 0.900000000001, 0.3)", 3)]
    [InlineData("range(0, 1e-20, 1)", 1)]
    public void DecimalRangesExcludeOnlyTheEndpoint(string code, int expected) =>
        Assert.Equal(expected, List(code).Length);

    [Fact]
    public void PredicatesAndFlagsGiveIdenticalPartitions()
    {
        var actual = List("partition(range(5), n -> n % 2 == 0)");
        Assert.Equal(List("dispatch(range(5), [true,false,true,false,true])"), actual);
        Assert.Equal(new object[] { 0d, 2d, 4d }, (object[])actual[0]);
        Assert.Equal(new object[] { 1d, 3d }, (object[])actual[1]);
        Assert.True((bool)Run("all([])"));
        Assert.False((bool)Run("any([])"));
        Assert.Empty(List("mask([1,2], [])"));
    }

    [Fact]
    public void TreeSelectionRespectsExactPathsAndEmptyBranches()
    {
        var data = new Dictionary<string, object>
        {
            ["values"] = new Tree(new Dictionary<string, object[]> { ["2;4"] = [2d,3d,4d], ["2;5"] = [] }),
            ["flags"] = new Tree(new Dictionary<string, object[]> { ["2;4"] = [true,false], ["2;5"] = [true] })
        };
        var program = Script.Compile("mask(values, flags) |> max()");
        var result = Assert.IsType<Tree>(program.Run(data));
        Assert.Equal(new object[] { 2d }, result.Branches["2;4"]);
        Assert.Empty(result.Branches["2;5"]);
        data["flags"] = new Tree(new Dictionary<string, object[]> { ["2;3"] = [true] });
        Assert.Contains("path mismatch", Assert.Throws<InvalidOperationException>(() => program.Run(data)).Message);
    }

    [Fact]
    public void TextTransformsUseInvariantNumbers()
    {
        var data = new Dictionary<string, object> { ["sep"] = "-", ["source"] = "Hi-1.5" };
        var result = Script.Compile("""
            parts = split(source, sep)
            out { title: upper(first(parts)), value: number(last(parts)), rebuilt: join(parts, sep),
                  check: contains(source, sep), label: text(1.5) }
            """).RunOutputs(data);
        Assert.Equal("HI", result["title"]);
        Assert.Equal(1.5d, result["value"]);
        Assert.Equal("Hi-1.5", result["rebuilt"]);
        Assert.Equal(true, result["check"]);
        Assert.Equal("1.5", result["label"]);
    }

    [Theory]
    [InlineData("sin(90deg)", 1)]
    [InlineData("cos(radians(180))", -1)]
    [InlineData("atan2(1,1) |> degrees()", 45)]
    [InlineData("sqrt(pow(3,2)+pow(4,2))", 5)]
    [InlineData("min([2, -1, 5])", -1)]
    [InlineData("round(1.234, 2)", 1.23)]
    public void Numbers(string code, double expected) =>
        Assert.Equal(expected, (double)Run(code), 10);

    [Theory]
    [InlineData("range(1,3,0)")]
    [InlineData("series(0, 1, 1.5)")]
    [InlineData("range(100001)")]
    [InlineData("partition([1, 2], n -> n)")]
    [InlineData("dispatch([1,2],[true,0])")]
    [InlineData("all([false,1])")]
    [InlineData("sqrt(-1)")]
    [InlineData("clamp(3, 5, 2)")]
    public void InvalidDataHasCallSite(string code) =>
        Assert.Contains("Line 1", Assert.Throws<InvalidOperationException>(() => Run(code)).Message);
}
