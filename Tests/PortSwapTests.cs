using Xunit;

namespace Slg;

public sealed class PortSwapTests
{
    [Fact]
    public void SwapsAreOneTimeInstructionsForTheHost()
    {
        const string code = "in { width: Number from height, height: Number from width }\n" +
            "out { lower from upper: width, upper from lower: height }";
        var script = Script.Compile(Editing.Format(code));
        Assert.Equal(["width", "height"], script.InputNames());
        Assert.Equal(["height", "width"], script.DeclaredInputs.Select(p => p.From));
        Assert.Equal(["lower", "upper"], script.OutputNames);
        Assert.Equal(["upper", "lower"], script.OutputRenames.Select(p => p.From));
        Assert.Equal("in { width: Number, height: Number }\nout { lower: width, upper: height }", script.SavedSource);
        var saved = Script.Compile(script.SavedSource);
        Assert.Empty(saved.OutputRenames);
        Assert.All(saved.DeclaredInputs, port => Assert.Null(port.From));
    }

    [Theory]
    [InlineData("in { a from b, b from c, c from a }; out { x from y: a, y from z: b, z from x: c }")]
    [InlineData("in { b from a, c from b, d from c }; out { k from j: b, l from k: c, m from l: d }")]
    [InlineData("in { c from b, b from a }; out { y from x: b, x from w: c }")]
    public void PermutationsAndChainsAreOrderIndependent(string code)
    {
        var script = Script.Compile(code);
        var saved = Script.Compile(script.SavedSource);
        Assert.Equal(script.InputNames(), saved.InputNames());
        Assert.Equal(script.OutputNames, saved.OutputNames);
        Assert.DoesNotContain(" from ", script.SavedSource);
    }

    [Theory]
    [InlineData("in { a from b, b }; a + b")]
    [InlineData("in { a, b from a, c from b }; a + b + c")]
    [InlineData("in { a from b, b from a, c from b }; a + b + c")]
    [InlineData("out { x from y: 1, y from z: 2, z: 3 }")]
    [InlineData("out { x from y: 1, y from x: 2, z from x: 3 }")]
    public void UnmovedLabelsAndDuplicateSourcesCannotBeConsumedTwice(string code) =>
        Assert.Contains("column", Assert.Throws<FormatException>(() => Script.Compile(code)).Message);
}
