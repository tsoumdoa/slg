using Xunit;

namespace Slg;

public class InputTests
{
    [Fact]
    public void DeclarationsLeadFreeNamesAndConsumeOnlyRenameClauses()
    {
        var script = Script.Compile("// from width\nin { rise: Number from height, w from width, spare }\nrise + w + gap");
        Assert.Equal(["rise", "w", "spare", "gap"], script.InputNames());
        Assert.Equal("// from width\nin { rise: Number, w, spare }\nrise + w + gap", script.SavedSource);
        Assert.Equal(script.InputNames(), Script.Compile(script.SavedSource).InputNames());
        Assert.Equal(["in"], Script.Compile("in + 1").InputNames());
    }

    [Theory]
    [InlineData("in { lib }\n1")]
    [InlineData("in { a, a }\n1")]
    [InlineData("in { a: Curv }\n1")]
    [InlineData("in { a }\na = 1\na")]
    [InlineData("in { a from x, b from x }\n1")]
    [InlineData("in { a from a }\n1")]
    public void RejectsBadDeclarations(string source) => Assert.Throws<FormatException>(() => Script.Compile(source));

    [Fact]
    public void GuardsAreLazyAndReportTheBadLeaf()
    {
        var s = Script.Compile("in { a: Number, enabled: Boolean }\nif(enabled, a, 1)");
        var values = new Dictionary<string, object> { ["enabled"] = false };
        Assert.Equal(1d, s.Run(values));
        values["a"] = new Tree([KeyValuePair.Create("0;2", new object[] { 1d, "oops" })]);
        Assert.Equal(1d, s.Run(values));
        values["enabled"] = true;
        var message = Assert.Throws<InvalidOperationException>(() => s.Run(values)).Message;
        Assert.Contains("Input 'a'{0;2}[1] expects Number, received Text", message);
        Assert.Contains("Line 1", message);
        Assert.Same(values["a"], Script.Compile("in { a: Tree }\na").Run(values));
    }

    [Fact]
    public void EditorUnderstandsDeclarationsBeforeWiring()
    {
        Assert.Contains("Curve", Editing.Complete("in { profile: Cu"));
        Assert.Contains("length → Number", Editing.Complete("in { profile: Curve }\nprofile."));
        var text = Editing.Format("in{width:Number,profile:Curve}\nwidth+profile.length");
        Assert.Equal(text, Editing.Format(text));
        Assert.Equal(["width", "profile"], Script.Compile(text).InputNames());
    }
}
