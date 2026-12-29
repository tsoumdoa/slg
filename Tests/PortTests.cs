using Xunit;

namespace Slg;

public class PortTests
{
    [Fact]
    public void DiscoverValuesAcrossScopesAndPipes()
    {
        var script = Script.Compile("""
            pts = point(distances, 0) |> map(p -> move(p, z * lift))
            out { points: pts, count: len(pts), heights: pts.z + lift + offset }
            """);
        Assert.Equal(["distances", "lift", "offset"], script.InputNames(["point", "move", "z"]));
        Assert.Equal(["points", "count", "heights"], script.OutputNames);
    }

    [Fact]
    public void LocalScopeDoesNotLeakOrHideLaterInputs()
    {
        var script = Script.Compile("f = a -> b -> a + b + C; [f(1)(2), a, b, c, pi, true, false, -C]");
        Assert.Equal(["C", "a", "b", "c"], script.InputNames());
    }

    [Fact]
    public void ExportsButNotPrivateNamesAreInScope()
    {
        var script = Script.Compile("out { a: size * scale, b: _k, c: map(values, doubleIt) }",
            "_k = 2; scale = 3; doubleIt = n -> n * _k");
        Assert.Equal(["size", "_k", "values"], script.InputNames());
    }

    [Fact]
    public void PlainExpressionsKeepSingleResultAndOutIdentifier()
    {
        var script = Script.Compile("out = 2; out + 1");
        Assert.Equal(["R"], script.OutputNames);
        Assert.Equal(3d, script.Run());
        Assert.Equal(3d, script.RunOutputs()["R"]);
    }

    [Fact]
    public void EvaluateBindingsOnceAcrossOutputs()
    {
        var calls = 0;
        var library = new Dictionary<string, object> { ["read"] = (Raw)(_ => (double)++calls) };
        var result = Script.Compile("v = read(); out { total: v + 1, V: v, v: [v], }").RunOutputs(null, library);
        Assert.Equal(1, calls);
        Assert.Equal(2d, result["total"]);
        Assert.Equal(1d, result["V"]);
        Assert.Equal(new object[] { 1d }, Assert.IsType<object[]>(result["v"]));
    }

    [Fact]
    public void OutputTreesPreserveEmptyBranchesAndMatchingRules()
    {
        var result = Script.Compile("""
            rows = tree([[1,2,3], [], [4]])
            out {
              long: rows + [10,20],
              short: shortest(rows, [10,20], (a,b) -> a+b),
              sizes: len(rows)
            }
            """).RunOutputs();
        var longest = Shapes.ToTree(result["long"]).Branches;
        Assert.Equal(new object[] { 11d, 22d, 23d }, longest["0"]);
        Assert.Empty(longest["1"]);
        Assert.Equal(new object[] { 11d, 22d }, Shapes.ToTree(result["short"]).Branches["0"]);
        Assert.Equal(0d, Shapes.ToTree(result["sizes"]).Branches["1"][0]);
    }

    [Theory]
    [InlineData("out {}")]
    [InlineData("out { a: }")]
    [InlineData("out { a: 1, a: 2 }")]
    [InlineData("out { x = 1 }")]
    [InlineData("v = out { a: 2 }; v")]
    [InlineData("out { a: 1 } + 2")]
    public void RejectInvalidDeclarations(string code) =>
        Assert.Contains("Line 1", Assert.Throws<FormatException>(() => Script.Compile(code)).Message);

    [Fact]
    public void ReportFailingOutputAndUnderlyingError()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Script.Compile("out { fine: 1, bad: 1/0 }").RunOutputs());
        Assert.Contains("Output 'bad': Division by zero", ex.Message);
    }

    [Fact]
    public void NoFunctionSocketForTypos()
    {
        var script = Script.Compile("points |> mapp(p -> p.x)");
        Assert.Equal(["points"], script.InputNames());
        Assert.Contains("mapp", Assert.Throws<InvalidOperationException>(() => script.Run()).Message);
    }

    [Fact]
    public void NamedResultsStillRequireFullPathEquality()
    {
        var script = Script.Compile("out { original: a, combined: a + b }");
        var inputs = new Dictionary<string, object>
        {
            ["a"] = new Tree(new Dictionary<string, object[]> { ["2;4"] = [1d] }),
            ["b"] = new Tree(new Dictionary<string, object[]> { ["2;5"] = [1d] })
        };
        var error = Assert.Throws<InvalidOperationException>(() => script.RunOutputs(inputs));
        Assert.Contains("combined", error.Message);
        Assert.Contains("2;4", error.Message);
    }

    [Fact]
    public void PassingModuleFunctionAsValueNeedsNoWire()
    {
        var script = Script.Compile("out { result: map(values, shift) }", "_delta = 4; shift = v -> v + _delta");
        Assert.Equal(["values"], script.InputNames());
        var result = script.RunOutputs(new Dictionary<string, object> { ["values"] = new object[] { 1d, 2d } });
        Assert.Equal(new object[] { 5d, 6d }, Assert.IsType<object[]>(result["result"]));
    }

    [Fact]
    public void RejectForwardReferencesWhenPlanningPorts() =>
        Assert.Throws<FormatException>(() => Script.Compile("a = b; b = 1; a").InputNames());
}
