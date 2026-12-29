using Xunit;

namespace Slg;

public class CompletionPriorityTests
{
    [Theory]
    [InlineData("radius = 5\nrad", "radius")]
    [InlineData("count = 5\nco", "count")]
    [InlineData("in { radius: Number }\nrad", "radius")]
    [InlineData("f = (radius: Number) -> {\n  rad", "radius")]
    [InlineData("f = (width, radius) -> rad", "radius")]
    [InlineData("out { result: 2 * rad", "radius")]
    public void ValueNamesPrecedeMatchingBuiltins(string prefix, string expected) =>
        Assert.Equal(expected, Editing.Complete(prefix, prefix.StartsWith("out") ? ["radius"] : null)[0]);

    [Fact]
    public void WireTypesAndCallbackSlotsRankByContext()
    {
        var wires = new Dictionary<string,string> { ["radius"] = "Number" };
        Assert.Equal("radius → Number", Editing.Complete("2 * rad", types: wires)[0]);
        Assert.StartsWith("radians(", Editing.Complete("2 |> rad", ["radius"])[0]);
        Assert.StartsWith("radians(", Editing.Complete("map([1,2], rad", ["radius"])[0]);
        Assert.StartsWith("radians(", Editing.Complete("[1,2] |> map(rad", ["radius"])[0]);
    }

    [Theory]
    [InlineData("in { rad")]
    [InlineData("in { count: Number,\n  rad")]
    [InlineData("out { rad")]
    [InlineData("out { width: 1, rad")]
    [InlineData("out { pts: map([1,2], p -> { point(p,3) }), // (Ignore,)\nrad")]
    [InlineData("out { label: \"{,}\", rad")]
    public void NoCallsWhileNamingSockets(string prefix) => Assert.Empty(Editing.Complete(prefix));

    [Fact]
    public void InputTypesAndOutputExpressionsStillComplete()
    {
        Assert.Contains("Number", Editing.Complete("in { radius: Nu"));
        Assert.Contains(Editing.Complete("out { result: rad"), item => item.StartsWith("radians("));
        Assert.Contains(Editing.Complete("out { result: point(1, rad"), item => item.StartsWith("radians("));
    }
}
