using Xunit;

namespace Slg;

public sealed class OutputRenameTests
{
    [Fact]
    public void SavedSourceStripsOnlyRenameClausesInBothDirections()
    {
        const string source = "// from source\r\nin { rise: Number from height }\r\n" +
            "twice = rise * 2\r\nout { total from area: twice, label from R: \"from R\", keep: rise }";
        var script = Script.Compile(source);
        Assert.Equal(["rise"], script.InputNames());
        Assert.Equal(["total", "label", "keep"], script.OutputNames);
        Assert.Equal(["area", "R"], script.OutputRenames.Select(p => p.From));
        Assert.Equal("// from source\r\nin { rise: Number }\r\ntwice = rise * 2\r\n" +
            "out { total: twice, label: \"from R\", keep: rise }", script.SavedSource);
        var saved = Script.Compile(script.SavedSource);
        Assert.Empty(saved.OutputRenames);
        Assert.Equal(8d, saved.RunOutputs(new Dictionary<string, object> { ["rise"] = 4d })["total"]);
    }

    [Fact]
    public void FormatWithPipePreservesDestinationLabelAndSource()
    {
        const string code = "out{from:1,length from R:[2,3]|>len()}";
        var formatted = Editing.Format(code);
        Assert.Equal(formatted, Editing.Format(formatted));
        var program = Script.Compile(formatted);
        Assert.Equal(["from", "length"], program.OutputNames);
        Assert.Equal("R", Assert.Single(program.OutputRenames).From);
        Assert.Equal(2d, program.RunOutputs()["length"]);
    }

    [Theory]
    [InlineData("out { a from a: 1 }")]
    [InlineData("out { a from b: 1, c from b: 2 }")]
    [InlineData("out { a from b: 1, b: 2 }")]
    [InlineData("out { b: 2, a from b: 1 }")]
    [InlineData("out { a from: 1 }")]
    [InlineData("out { a from // title\n b: 1 }")]
    public void RejectsAmbiguousOrMalformedOutputRenames(string code)
    {
        var error = Assert.Throws<FormatException>(() => Script.Compile(code));
        Assert.Contains("column", error.Message);
    }
}
