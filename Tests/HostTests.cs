using Xunit;

namespace Slg;

public class HostTests
{
    [Fact]
    public void HostDefinesLengthScaleForEachInvocation()
    {
        var script = Script.Compile("1m + 10cm + 20mm");
        Assert.Equal(1120d, script.Run(null, new Dictionary<string, object> { ["meter"] = 1000d }));
        Assert.Equal(1.12, Assert.IsType<double>(script.Run(null, new Dictionary<string, object> { ["meter"] = 1d })), 10);
    }

    [Fact]
    public void NativeFunctionLiftsOverItemsWhileRawReceivesWholeList()
    {
        var library = new Dictionary<string, object>
        {
            ["triple"] = (Native)(args => (double)args[0] * 3),
            ["first"] = (Raw)(args => ((object[])args[0])[0])
        };
        var script = Script.Compile("[4, 5] |> triple() |> first()");
        Assert.Equal(12d, script.Run(null, library));
    }

    [Fact]
    public void ParserReportsLineForInvalidUnit()
    {
        var error = Assert.Throws<FormatException>(() => Script.Compile("a = 1\r\n// comment\r\na + 20bogus"));
        Assert.Contains("Line 3", error.Message);
    }

    [Fact]
    public void ParserRejectsUnreasonablyDeepPipelines()
    {
        var source = "[1]" + string.Concat(Enumerable.Repeat(" |> reverse()", 1000));
        Assert.Throws<FormatException>(() => Script.Compile(source));
    }
}
