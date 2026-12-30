using Xunit;

namespace Slg;

public class NumericCallbackTests
{
    [Theory]
    [InlineData("tabulate(3, capture)")]
    [InlineData("filter_map([0, 1, 2], x -> true, capture)")]
    [InlineData("first(grid(1, 3, capture))")]
    public void FusedLoopsDoNotAliasArgumentsRetainedByHost(string source)
    {
        var host = new Dictionary<string, object> { ["capture"] = (Raw)(args => args) };
        var rows = Assert.IsType<object[]>(Script.Compile(source).Run(library: host));
        for (int i = 0; i < rows.Length; i++) Assert.Equal((double)i, Assert.IsType<object[]>(rows[i])[^1]);
    }

    [Theory]
    [InlineData("v * v + 1")]
    [InlineData("3 - v * (v - 1)")]
    [InlineData("v * v >= 4")]
    [InlineData("v < v")]
    [InlineData("v != 1")]
    [InlineData("v == 0")]
    [InlineData("0 - v")]
    [InlineData("(v - 1) * (2 + v) <= 0")]
    public void ShortCallbacksAgreeWithInterpreter(string expression)
    {
        object[] data = [-0d, 0d, 1d, -2d, double.MaxValue, double.NaN, double.PositiveInfinity];
        var inputs = new Dictionary<string, object> { ["data"] = data };
        var mapped = Assert.IsType<object[]>(Script.Compile($"map(data, v -> {expression})").Run(inputs));
        var scalar = Script.Compile(expression);
        for (int i = 0; i < data.Length; i++)
        {
            var expected = scalar.Run(new Dictionary<string, object> { ["v"] = data[i] });
            if (expected is double d)
                Assert.Equal(BitConverter.DoubleToInt64Bits(d), BitConverter.DoubleToInt64Bits((double)mapped[i]));
            else Assert.Equal(expected, mapped[i]);
        }
    }

    [Fact]
    public void GuardFallbackAndNestedMatchingStillRun()
    {
        var mixed = Script.Compile("map([2, [3, 4]], v -> v * v)").Run();
        Assert.Equal(new object[] { 4d, new object[] { 9d, 16d } }, Assert.IsType<object[]>(mixed));
        var guarded = Script.Compile("map([2], (v: Text) -> v + v)");
        Assert.Contains("expects Text", Assert.Throws<InvalidOperationException>(() => guarded.Run()).Message);
        var error = Assert.Throws<InvalidOperationException>(() => Script.Compile("map([1, 2], v -> 1 / (v - 2))").Run());
        Assert.Contains("Division by zero", error.Message);
        Assert.Contains("Line 1", error.Message);
    }
}
