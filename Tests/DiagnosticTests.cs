using Xunit;

namespace Slg;

public class DiagnosticTests
{
    [Theory]
    [InlineData("input\n  |> ", "Line 2, column 6", "function after '|>'")]
    [InlineData("p.", "Line 1, column 3", "member name")]
    [InlineData("out { count: }", "Line 1, column 14", "output 'count'")]
    [InlineData("sum([1 2])", "Line 1, column 8", "',' between values")]
    [InlineData("v = 2\nv +", "Line 2, column 4", "value after '+'")]
    public void InvalidSyntaxIdentifiesTheNextStep(string source, string location, string reason)
    {
        string message = Assert.Throws<FormatException>(() => Script.Compile(source)).Message;
        Assert.Contains(location, message);
        Assert.Contains(reason, message);
    }

    [Theory]
    [InlineData("mapp([1], n -> n)", "map")]
    [InlineData("flattne([1])", "flatten")]
    [InlineData("scale = x -> x; scael(2)", "scale")]
    [InlineData("SUM([1])", "sum")]
    public void SuggestsVisibleFunctions(string source, string expected)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Script.Compile(source).Run());
        Assert.Contains($"Did you mean '{expected}'?", e.Message);
    }

    [Fact]
    public void SuggestsMembersOnly()
    {
        var host = new Dictionary<string, object> { [".center"] = 0d, ["centerr"] = 1d };
        var e = Assert.Throws<InvalidOperationException>(() => Script.Compile("p = 1\np.centerr").Run(null, host));
        Assert.Contains("Line 2, column 3", e.Message);
        Assert.Contains("Did you mean '.center'?", e.Message);
    }

    [Fact]
    public void ModuleSyntaxNeverPointsAtAnArtificialLine()
    {
        var e = Assert.Throws<FormatException>(() => Script.Compile("1", "factor ="));
        Assert.Contains("lib: Line 1, column 9", e.Message);
        Assert.Contains("factor", e.Message);
    }

    [Fact]
    public void ClosureErrorsPointIntoTheModule()
    {
        var e = Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("[2] |> map(scale)", "factor = 2\nscale = n -> n * width").Run());
        Assert.Contains("lib: Line 2, column 18", e.Message);
        Assert.Contains("Pass canvas values", e.Message);
        Assert.DoesNotContain("Line 1,", e.Message);
    }

    [Fact]
    public void ArithmeticErrorsKeepTheInnermostLocation()
    {
        var e = Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("out { result: [0]\n  |> map(n -> 1 / n) }").Run());
        Assert.Contains("Output 'result': Division by zero", e.Message);
        Assert.Contains("Line 2, column 17", e.Message);
    }

    [Theory]
    [InlineData("1(2)", "Line 1, column 2: call")]
    [InlineData("1 |> 2", "Line 1, column 6: pipe target")]
    public void InvalidCallTargetsPointToTheInvocation(string source, string location)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Script.Compile(source).Run());
        Assert.Contains(location, e.Message);
        Assert.Contains("Expected a function", e.Message);
    }

    [Fact]
    public void PipeArityErrorExplainsImplicitArgument()
    {
        var e = Assert.Throws<InvalidOperationException>(() => Script.Compile("[1]\n  |> take()").Run());
        Assert.Contains("Line 2, column 6: take", e.Message);
        Assert.Contains("pipe supplies the first argument", e.Message);
    }
}
