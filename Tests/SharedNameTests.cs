using Xunit;

namespace Slg;

// A wire, a binding or a lambda parameter can share its name with a function. That keeps
// saved definitions working when SLG gains a function with the name of one of their sockets.
public class SharedNameTests
{
    [Theory]
    [InlineData("sum = sum([1, 2]); sum([sum, 4])", 7)]
    [InlineData("abs + abs(-1)", 3)]
    [InlineData("map([1, 2], abs -> abs(-abs)) |> sum()", 3)]
    [InlineData("first = [-5, 2]; first |> map(abs) |> first()", 5)]
    [InlineData("map = 3; map([-1, map], abs) |> sum()", 4)]
    public void DataNeverHidesAFunction(string source, double expected)
    {
        var inputs = new Dictionary<string, object> { ["abs"] = 2d };
        Assert.Equal(expected, Script.Compile(source).Run(inputs));
    }

    [Theory]
    [InlineData("floor + 1", "floor")]
    [InlineData("floor(floor)", "floor")]
    [InlineData("floor |> abs()", "floor")]
    [InlineData("out { floor }", "floor")]
    [InlineData("map(round, round)", "round")]
    [InlineData("min(max, 3)", "max")]
    public void AFunctionNameInADataPositionIsASocket(string source, string socket) =>
        Assert.Equal([socket], Script.Compile(source).InputNames());

    [Theory]
    [InlineData("map([1], floor)")]
    [InlineData("f = floor; f(1.5)")]
    [InlineData("f = if(true, floor, ceil); f(1.5)")]
    [InlineData("apply = (f, n) -> f(n); apply(floor, 1.5)")]
    [InlineData("pi + 1")]
    public void ElsewhereItIsTheFunction(string source) => Assert.Empty(Script.Compile(source).InputNames());

    [Fact]
    public void AFunctionOfYourOwnReplacesTheBuiltIn()
    {
        Assert.Equal(7d, Script.Compile("map = (a, b) -> a + b; abs = 4; map(3, abs)").Run());
        Assert.Equal(new object[] { 1d }, Script.Compile("map = 3; abs = 4; map([-1], abs)").Run());
        Assert.Empty(Script.Compile("sum = n -> n; sum(abs)").InputNames());
        Assert.Equal(["abs"], Script.Compile("sum = 2; sum(abs)").InputNames());
    }

    [Theory]
    [InlineData("abs + sum(map([-1], abs))", "abs", "width", "in { width from abs }\nwidth + sum(map([-1], abs))")]
    [InlineData("width + sum(map([-1], abs))", "width", "abs", "in { abs from width }\nabs + sum(map([-1], abs))")]
    [InlineData("map = 3; abs + sum(map([-1], abs))", "abs", "width", "in { width from abs }\nmap = 3; width + sum(map([-1], abs))")]
    public void RenamingASocketLeavesTheFunctionAlone(string source, string from, string to, string expected)
    {
        Assert.Equal([from], Script.Compile(source).InputNames(null, [from]));
        string renamed = PortEditing.Change(source, true, from, to);
        Assert.Equal(expected, renamed);
        // The block still has its old socket when it reads the new source.
        Assert.Equal([to], Script.Compile(renamed).InputNames(null, [from]));
        Assert.Equal([to], Script.Compile(Script.Compile(renamed).SavedSource).InputNames(null, [to]));
        Assert.Equal(3d, Script.Compile(renamed).Run(new Dictionary<string, object> { [to] = 2d }));
    }

    [Fact]
    public void TheEditorAgreesThatDataHidesNoFunction()
    {
        Assert.Equal("Number", Editing.InferOutputs("map = 3; abs = 4; map([-1], abs)")["R"]);
        Editing.CompleteWithReceiver("map = 3; map([-1], ", null, null, out _, null, out _, out bool callback);
        Assert.True(callback);
    }

    [Fact]
    public void ASocketCanTakeTheNameOfACalledFunction()
    {
        string renamed = PortEditing.Change("width + abs(-1)", true, "width", "abs");
        Assert.Equal("in { abs from width }\nabs + abs(-1)", renamed);
        Assert.Equal(3d, Script.Compile(renamed).Run(new Dictionary<string, object> { ["abs"] = 2d }));
    }
}
