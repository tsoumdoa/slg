using Xunit;

namespace Slg;

public class ConditionTests
{
    [Fact]
    public void PlaneCanBeAReceiverOrAConstructor()
    {
        string[] host = ["plane", "move", "origin"];
        Assert.Equal(["plane"], Script.Compile("plane |> plane.x |> 60").InputNames(host));
        Assert.Equal(["plane"], Script.Compile("plane |> :Z |> 60").InputNames(host));
        Assert.Empty(Script.Compile("plane = plane(origin)\nplane.x").InputNames(host));
        Assert.Equal(["points"], Script.Compile("map(points, plane)").InputNames(host));
    }

    [Fact]
    public void ExistingSocketsSurviveNewBuiltinNames()
    {
        var script = Script.Compile("range + 1");
        Assert.Equal(["range"], script.InputNames([], ["range"]));
        Assert.Equal(3d, script.Run(new Dictionary<string, object> { ["range"] = 2d }));
    }

    [Theory]
    [InlineData("true or false and false", true)]
    [InlineData("(true or false) and false", false)]
    [InlineData("not 3 < 4", false)]
    [InlineData("not false and 2 * -3 == -6", true)]
    [InlineData("false and (1 / 0 > 1)", false)]
    [InlineData("true or missing()", true)]
    [InlineData("if(false, missing(), true)", true)]
    [InlineData("true != false", true)]
    [InlineData("\"A\" < \"a\"", true)]
    [InlineData("\"hi\" + \"!\" == \"hi!\"", true)]
    public void BooleanExpressions(string source, bool expected) =>
        Assert.Equal(expected, Script.Compile(source).Run());

    [Fact]
    public void BooleanNotCanBePassedToMap()
    {
        var result = Script.Compile("[true,false] |> map(not)").Run();
        Assert.Equal(new object[] { false, true }, Assert.IsType<object[]>(result));
    }

    [Fact]
    public void PipeStagesMayContinueAfterDirectionShorthand()
    {
        var source = "p=2; p |> p.x |> 3 |> :Z |> -1 |> abs()";
        var host = new Dictionary<string, object>
        {
            [".x"] = (Native)(args => 2d),
            [":Z"] = 10d,
            ["move"] = (Native)(args => (double)args[0] + (double)args[1] * (double)args[2])
        };
        var formatted = Editing.Format(source);
        Assert.Equal("p = 2;\np\n  |> p.x\n  |> 3\n  |> :Z\n  |> -1\n  |> abs()", formatted);
        Assert.Equal(2d, Script.Compile(formatted).Run(null, host));
    }

    [Fact]
    public void DisconnectedWireIsOnlyRequiredOnSelectedBranch()
    {
        var script = Script.Compile("if(flag, 3, offset)");
        Assert.Equal(["flag", "offset"], script.InputNames());
        var inputs = new Dictionary<string, object> { ["flag"] = true, ["offset"] = new MissingInput("offset") };
        Assert.Equal(3d, script.Run(inputs));
        inputs["flag"] = false;
        var e = Assert.Throws<InvalidOperationException>(() => script.Run(inputs));
        Assert.Contains("Line 1, column 13: Missing input: offset", e.Message);
    }

    [Fact]
    public void FilterAndClassifyWithoutEvaluatingGuardedDivision()
    {
        var text = """
            data = [0, -2, 2, 8, 10]
              |> filter(v -> v != 0 and 10 / v >= 1 and not v == 8)
              |> map(v -> if(v < 4, "low", "high"))
            data |> filter(s -> s != "low")
            """;
        Assert.Equal(new object[] { "high" }, Assert.IsType<object[]>(Script.Compile(text).Run()));
    }

    [Fact]
    public void LiteralContentsAndEscapesSurviveFormatting()
    {
        const string source = """if(1==1,"// |> :Z \"hello\" \n \t \u2603 \\","other")""";
        var result = Editing.Format(source);
        Assert.Equal("// |> :Z \"hello\" \n \t ☃ \\", Script.Compile(result).Run());
        Assert.Equal(result, Editing.Format(result));
        Assert.Empty(Script.Compile(result).InputNames());
    }

    [Theory]
    [InlineData("if(0, 3, 4)", "boolean")]
    [InlineData("if([true], 3, 4)", "map")]
    [InlineData("if(true, 3)", "3 arguments")]
    [InlineData("true and 1", "boolean")]
    [InlineData("false or 1", "boolean")]
    [InlineData("not 1", "boolean")]
    public void ConditionsRejectImplicitTruthiness(string source, string reason)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Script.Compile(source).Run());
        Assert.Contains(reason, error.Message);
        Assert.Contains("Line 1,", error.Message);
    }

    [Theory]
    [InlineData("p |> p.x |> 60", 12, 60)]
    [InlineData("p |> :Z |> -60", 33, -60)]
    [InlineData("p |> :X |> 2 * 5", 11, 10)]
    [InlineData("p |> move(:Y, 20)", 22, 20)]
    public void PipeDirectionLowersToMoveWithAxisAndDistance(string source, double axis, double distance)
    {
        var host = new Dictionary<string, object>
        {
            [":X"] = 11d, [":Y"] = 22d, [":Z"] = 33d,
            [".x"] = (Native)(args => (double)args[0] + 2d),
            ["move"] = (Native)(args => args)
        };
        var formatted = Editing.Format(source);
        Assert.Equal(formatted, Editing.Format(formatted));
        Assert.Equal(["p"], Script.Compile(source).InputNames());
        Assert.Equal(new object[] { 10d, axis, distance },
            Assert.IsType<object[]>(Script.Compile(formatted).Run(new Dictionary<string, object> { ["p"] = 10d }, host)));
    }

    [Fact]
    public void WorldAxesAreDistinctFromVariablesAndOutputColons()
    {
        var source = "X = 3; out {a:X,b::X,c:[:X,:Y,:Z]}";
        var formatted = Editing.Format(source);
        Assert.Equal("X = 3;\nout { a: X, b: :X, c: [:X, :Y, :Z] }", formatted);
        var results = Script.Compile(formatted).RunOutputs(null,
            new Dictionary<string, object> { [":X"] = 1d, [":Y"] = 2d, [":Z"] = 3d });
        Assert.Equal(3d, results["a"]);
        Assert.Equal(1d, results["b"]);
        Assert.Equal(new object[] { 1d, 2d, 3d }, Assert.IsType<object[]>(results["c"]));
    }

    [Theory]
    [InlineData("\"abc", "Unterminated")]
    [InlineData("\"bad\\q\"", "escape")]
    [InlineData(":foo", "world axis")]
    [InlineData("p |> :Z", "distance")]
    public void InvalidSyntaxGivesContext(string source, string reason) =>
        Assert.Contains(reason, Assert.Throws<FormatException>(() => Script.Compile(source)).Message);
}
