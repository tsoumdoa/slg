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
    public void ASocketCanTakeTheNameOfACalledFunction()
    {
        string renamed = PortEditing.Change("width + abs(-1)", true, "width", "abs");
        Assert.Equal("in { abs from width }\nabs + abs(-1)", renamed);
        Assert.Equal(3d, Script.Compile(renamed).Run(new Dictionary<string, object> { ["abs"] = 2d }));
    }
}
