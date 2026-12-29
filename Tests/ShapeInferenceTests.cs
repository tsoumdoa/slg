using Xunit;

namespace Slg;

public class ShapeInferenceTests
{
    private const string F = "f = overload((x: List) -> true, (x: Number) -> 42); ";

    [Theory]
    [InlineData("f(first([[1]]))")]
    [InlineData("f(at(chunk([1],1),0))")]
    [InlineData("f(last(partition([1], n -> n < 0)))")]
    [InlineData("f(first(map([1], n -> [n])))")]
    [InlineData("f(at([[1]] + 2, 0))")]
    [InlineData("f(first(paths(tree([1]))))")]
    public void NestedListsSurviveSingleLayerSelection(string expr)
    {
        Assert.Equal(true, Script.Compile(F + expr).Run());
        Assert.Equal("Boolean", Editing.InferOutputs(F + expr)["R"]);
    }

    [Theory]
    [InlineData("longest")]
    [InlineData("shortest")]
    [InlineData("cycle")]
    [InlineData("strict")]
    public void MatchingInvokesEachLeafAndRestoresTheShape(string mode)
    {
        const string callback = "g = overload((x: List,y) -> true, (x: Number,y) -> 42); ";
        var src = F + callback + $"a = {mode}([[1]], [2], g); out {{ n: a, b: f(first(a)), mapped: map(a,f) }}";
        var hints = Editing.InferOutputs(src);
        Assert.Equal("Number", hints["n"]);
        Assert.Equal("Boolean", hints["b"]);
        Assert.Equal("Boolean", hints["mapped"]);
        Assert.Equal(true, Script.Compile(src).RunOutputs()["b"]);
    }

    [Fact]
    public void DataSocketCanShareANameWithAConstructor()
    {
        var types = new Dictionary<string,string> { ["offset"] = "Number" };
        Assert.Equal("Curve", Editing.InferOutputs("offset(rec(2,3), offset)", types)["R"]);
        Assert.Equal("Curve", Editing.InferOutputs("longest([rec(1,2)], [offset], offset)", types)["R"]);
        Assert.Equal("Number", Editing.InferOutputs("offset = x -> 42; offset(1)")["R"]);
    }
}
