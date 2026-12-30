using Xunit;

namespace Slg;

public class LanguageBoundaryTests
{
    [Theory]
    [InlineData("neg = 4; -2", null)]
    [InlineData("neg = n -> n + 10; -2", null)]
    [InlineData("f = neg -> -neg; f(2)", null)]
    [InlineData("-2", "neg = n -> 99")]
    [InlineData("neg(2)", null)]
    public void MinusCannotCaptureTheNameNeg(string source, string? library)
    {
        var script = Script.Compile(source, library);
        script.CheckNames();
        Assert.Empty(script.InputNames());
        Assert.Equal(-2d, script.Run());
    }

    [Fact]
    public void UnaryMinusPreservesHintsAndDiagnostics()
    {
        Assert.Equal("Number", Editing.InferOutputs("neg = n -> false; -2")["R"]);
        var error = Assert.Throws<InvalidOperationException>(() => Script.Compile("-true").Run());
        Assert.Contains("Line 1, column 1: '-'", error.Message);
        Assert.DoesNotContain("-u", error.Message);
    }

    [Theory]
    [InlineData("f = not\nf(true)")]
    [InlineData("f = not // predicate\r\nv = true\r\nf(v)")]
    [InlineData("f = not; f(true)")]
    [InlineData("f = not\nmap([true], f) |> first()")]
    [InlineData("f = not\n[true] |> map(f) |> first()")]
    [InlineData("v = not\ntrue\nv")]
    [InlineData("v = not\n(1 == 1)\nv")]
    public void NewlineDistinguishesAliasAndPrefixNot(string source)
    {
        Assert.Equal(false, Script.Compile(source).Run());
        Assert.Equal(false, Script.Compile(Editing.Format(source)).Run());
    }

    [Theory]
    [InlineData("f = if; f(true, 1, 2)")]
    [InlineData("map([true], if)")]
    [InlineData("f = and; f(true, true)")]
    [InlineData("f = or; f(true, true)")]
    public void BareConditionalsRequireALambda(string source)
    {
        var script = Script.Compile(source);
        var message = Assert.Throws<FormatException>(() => script.InputNames()).Message;
        Assert.Contains("Use a lambda", message);
        Assert.Equal(message, Assert.Throws<FormatException>(() => script.CheckNames()).Message);
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => script.Run()).Message);
    }

    [Fact]
    public void SpecialFormsKeepNormalCallsAndLexicalShadowing()
    {
        var script = Script.Compile("if = n -> n + 1; f = if; f(3)");
        script.CheckNames();
        Assert.Empty(script.InputNames());
        Assert.Equal(4d, script.Run());
        Assert.Contains("lib: Line 1, column 5", Assert.Throws<FormatException>(
            () => Script.Compile("1", "f = if").CheckNames()).Message);
    }

    [Theory]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    [InlineData("\f")]
    public void FormattingDoesNotExecuteComments(string separator)
    {
        string source = $"1  // estimate{separator}+ 10";
        Assert.Equal(source, Editing.Format(source));
        Assert.Equal(1d, Script.Compile(Editing.Format(source)).Run());
    }

    [Theory]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    public void FormattingPreservesUnicodeInsideStrings(string separator)
    {
        string source = $"\"a{separator}b\"";
        Assert.Equal(source, Editing.Format(source));
        Assert.Equal($"a{separator}b", Script.Compile(Editing.Format(source)).Run());
    }
}
