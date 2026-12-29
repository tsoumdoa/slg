using Xunit;

namespace Slg;

public class FlatBindingTests
{
    private static string Bindings(int count) => "v0 = 1\n" +
        string.Concat(Enumerable.Range(1, count - 1).Select(i => $"v{i} = v{i - 1} + 1\n"));

    [Fact]
    public void LongProgramKeepsOrderedScopeAcrossEditorAndRuntime()
    {
        var bindings = Bindings(2500);
        var source = bindings + "out { count: v2499, result: v2499 + delta }";
        var script = Editing.AnalyzeDraft(source, null, null, out var hints, out var outputs);
        Assert.Equal(["delta"], script.InputNames());
        Assert.Equal("Number", outputs["count"]);
        Assert.Contains(hints, hint => hint.Name == "v2499" && hint.Type == "Number");
        Assert.Contains("v2499", Editing.Complete(bindings + "out { count: v249"));
        var result = script.RunOutputs(new Dictionary<string, object> { ["delta"] = 3d });
        Assert.Equal(2503d, result["result"]);
    }

    [Fact]
    public void LongModuleExportsAndLateForwardReferencesStillResolveInOrder()
    {
        var library = Bindings(800);
        var script = Script.Compile("v799 + 1", library);
        Assert.Empty(script.InputNames());
        Assert.Equal(801d, script.Run());
        var invalid = Script.Compile(library + "extra = later\nlater = 2\nextra");
        var error = Assert.Throws<FormatException>(() => invalid.InputNames());
        Assert.Contains("Line 801", error.Message);
        Assert.Contains("'later' is used before its binding", error.Message);
    }

    [Fact]
    public void FlatBindingsDoNotRelaxGuardsInsideExpressions()
    {
        var bindings = Bindings(300);
        var chain = string.Join(" + ", Enumerable.Repeat("1", 210));
        Assert.Contains("Expression tree too deep", Assert.Throws<FormatException>(() =>
            Script.Compile(bindings + "deeper = " + chain + "\ndeeper")).Message);
        Assert.Contains("Expression tree too deep", Assert.Throws<FormatException>(() =>
            Script.Compile(bindings + chain)).Message);
        Assert.Throws<FormatException>(() => Script.Compile(bindings + new string('(', 150) + "0" + new string(')', 150)));
        Assert.Throws<FormatException>(() => Script.Compile(Bindings(4000) + "0"));
    }
}
