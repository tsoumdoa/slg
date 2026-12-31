using Xunit;

namespace Slg;

public class PipeOutputTests
{
    [Fact]
    public void TapsShareOneEvaluationAndNeverDeclareInputs()
    {
        int count = 0;
        var lib = new Dictionary<string, object> { ["sample"] = (Raw)(args => { count++; return args[0]; }) };
        var script = Script.Compile("sample(x) |> out(start) |> sqrt() |> out(end)");
        Assert.Equal(["x"], script.InputNames());
        Assert.Equal(["start", "end"], script.OutputNames);
        var input = new Dictionary<string, object> { ["x"] = 16d };
        var values = script.RunOutputs(input, lib);
        Assert.Equal(1, count);
        Assert.Equal(16d, values["start"]);
        Assert.Equal(4d, values["end"]);
        var cache = new SolveCache();
        Assert.Equal(4d, script.RunCached(input, lib, cache)["end"]);
        input["x"] = 25d;
        Assert.Equal(5d, script.RunCached(input, lib, cache)["end"]);
    }

    [Fact]
    public void NamesAndTypesFollowTheStage()
    {
        const string source = "in { curve: Curve, plane: Plane }\ncurve.mid |> out() |> plane.y |> 300 |> out()";
        var script = Script.Compile(source);
        Assert.Equal(["mid", "moved"], script.OutputNames);
        Assert.EndsWith("out(mid) |> plane.y |> 300 |> out(moved)", script.SavedSource);
        Assert.Equal("out(mid)", Editing.Complete("curve.mid |> o")[0]);
        Assert.Equal("out(moved)", Editing.Complete("curve.mid |> out(start) |> plane.y |> 300 |> out")[0]);
        Assert.Equal("mid → Point", Editing.Complete("in { curve: Curve }\ncurve.middle")[0]);
        Assert.Empty(Editing.Complete("curve.mid |> out(st"));
        var code = Editing.Format(script.SavedSource);
        var hints = Editing.InferHints(code, null, out var outputs);
        Assert.Equal(["Point", "Point"], outputs.Values);
        Assert.Contains(hints, h => h.Name == "moved" && h.Type == "Point");
        Assert.Equal([3, 6], Script.Compile(code).PipeOutputLines);
        Assert.Equal("Number", Editing.InferOutputs("interval(2, 4).mid |> out()")["mid"]);
    }

    [Fact]
    public void AutomaticNamesAreUniqueAndTerminalNamesReplaceR()
    {
        var script = Script.Compile("a = 4\na |> out()\na |> out()\na |> sqrt() |> out()");
        Assert.Equal(["a", "a_2", "sqrt"], script.OutputNames);
        Assert.Equal([4d, 4d, 2d], script.RunOutputs().Values.Cast<double>());
        Assert.Equal(["a", "R"], Script.Compile("a |> out() |> sqrt()").OutputNames);
        Assert.Equal(["a", "b"], Script.Compile("1 |> out(a); 2 |> out(b)").OutputNames);
        Assert.Equal(["plane"], Script.Compile("plane |> out(frame)").InputNames(["plane"]));
        Assert.Equal(3d, Script.Compile("out = (v,n) -> v + n; 1 |> out(2)").Run());
    }

    [Fact]
    public void TransfersOneWireAndSavesAllTheOtherNames()
    {
        var script = Script.Compile("x |> out() |> sqrt() |> out(tip from R) |> abs() |> out()");
        Assert.Equal("R", Assert.Single(script.OutputRenames).From);
        Assert.Equal("x |> out(x) |> sqrt() |> out(tip) |> abs() |> out(abs)", script.SavedSource);
        Assert.Equal(script.OutputNames, Script.Compile(script.SavedSource).OutputNames);
        Assert.Equal("Point", Editing.ReceiverType("curve.mid |> out(start) |> "));
        Assert.DoesNotContain(Editing.Complete("curve.mid |> out(start) |> "), item => item.StartsWith('$'));
    }

    [Theory]
    [InlineData("1 |> out(a) |> out(a)")]
    [InlineData("1 |> out(23)")]
    [InlineData("1 |> out(a,b)")]
    [InlineData("1 |> out(R) |> sqrt()")]
    [InlineData("1 |> out(a) 2 |> out(b)")]
    public void RejectInvalidOutputs(string code) => Assert.Throws<FormatException>(() => Script.Compile(code));

    [Fact]
    public void EditsPreserveValuesAndWires()
    {
        const string source = "16 |> out(start) |> sqrt() |> out(end)";
        var renamed = PortEditing.Change(source, false, "start", "before");
        var script = Script.Compile(renamed);
        Assert.Equal("start", Assert.Single(script.OutputRenames).From);
        Assert.Equal(source.Replace("start", "before"), script.SavedSource);
        Assert.Equal(4d, Assert.Single(Script.Compile(PortEditing.Change(source, false, "start", null)).RunOutputs()).Value);
        Assert.Equal(16d, Assert.Single(Script.Compile(PortEditing.Change(source, false, "end", null)).RunOutputs()).Value);
        Assert.Contains("out(x)", PortEditing.Change("x |> out()", true, "x", "width"));
        foreach (var code in new[] { source, "_stage1 = 16\n_stage1 |> out(start) |> sqrt()", "16 |> out(start)\n4 |> out(end)" })
        foreach (int index in new[] { 0, 1, 2 })
        {
            var inserted = PortEditing.Change(code, false, null, "extra", "12", index: index);
            var expected = new List<double> { 16, 4 };
            expected.Insert(index, 12);
            Assert.Equal(expected, Script.Compile(inserted).RunOutputs().Values.Cast<double>());
        }
    }
}
