using Xunit;

namespace Slg;

public class OutputShorthandTests
{
    [Fact]
    public void BareFieldsReadLocalsAndExplicitFieldsNeverRebind()
    {
        const string code = "dga = 21\nout { smallest: 1, dga, // pass through\n largest: 42, }";
        foreach (var text in new[] { code, Editing.Format(code) })
        {
            var program = Script.Compile(text);
            Assert.Empty(program.InputNames());
            Assert.Equal(["smallest", "dga", "largest"], program.OutputNames);
            Assert.Equal(21d, program.RunOutputs()["dga"]);
        }
        var values = Script.Compile("dga = 21\nout { dga: 2, original: dga }").RunOutputs();
        Assert.Equal(2d, values["dga"]);
        Assert.Equal(21d, values["original"]);
    }

    [Fact]
    public void InputRenamePreservesOutputLabelAndNestedExpressions()
    {
        const string code = "out { width, pair: [1, width, 3] }";
        Assert.Equal(["width"], Script.Compile(code).InputNames());
        var changed = PortEditing.Change(code, true, "width", "span");
        Assert.Contains("out { width: span, pair: [1, span, 3] }", changed);
        Assert.Equal(["span"], Script.Compile(changed).InputNames());
    }

    [Fact]
    public void OutputRenameAndUnwrapPreserveValue()
    {
        const string code = "dga = 21\nout { dga, }";
        var renamed = PortEditing.Change(code, false, "dga", "result");
        Assert.Contains("result from dga: dga", renamed);
        Assert.Equal(21d, Script.Compile(renamed).RunOutputs()["result"]);
        Assert.Equal(21d, Script.Compile(PortEditing.Change(code, false, "dga", null)).Run());
    }

    [Theory]
    [InlineData("out { dga, dga: 2 }")]
    [InlineData("out { dga: }")]
    [InlineData("out { dga from other }")]
    [InlineData("out { dga + 2 }")]
    public void RejectsInvalidFields(string code) =>
        Assert.Throws<FormatException>(() => Script.Compile(code));
}
