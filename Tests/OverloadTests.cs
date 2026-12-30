using Xunit;

namespace Slg;

public class OverloadTests
{
    [Fact]
    public void ModelingCallAndSocketCanShareAName()
    {
        var lib = new Dictionary<string, object> { ["offset"] = (Native)(a => a[1]), ["mesh"] = (Raw)(a => a[0]) };
        var script = Script.Compile("offset(mesh, offset)");
        Assert.Equal(["mesh", "offset"], script.InputNames(lib.Keys));
        Assert.Equal(4d, script.Run(new Dictionary<string, object> { ["mesh"] = 3d, ["offset"] = 4d }, lib));
        Assert.Equal(["items"], Script.Compile("map(items, mesh)").InputNames(lib.Keys));
        Assert.Empty(Script.Compile("offset = a -> a; offset(1)").InputNames(lib.Keys));
    }

    [Theory]
    [InlineData("map = (a,b) -> a+b; map(1, mesh)", null, "mesh")]
    [InlineData("1 |> map(offset)", "map = (a,b) -> a+b", "offset")]
    [InlineData("apply = map -> map(1, mesh); apply((a,b) -> a+b)", null, "mesh")]
    [InlineData("fold = (a,b,c) -> a+b+c; fold(1, 0, offset)", null, "offset")]
    public void ShadowedCallbacksDiscoverDataSockets(string source, string? module, string socket)
    {
        var host = new Dictionary<string, object> { [socket] = (Native)(a => a[0]) };
        var script = Script.Compile(source, module);
        script.CheckNames(host.Keys);
        Assert.Equal([socket], script.InputNames(host.Keys));
        Assert.Equal(5d, script.Run(new Dictionary<string, object> { [socket] = 4d }, host));
    }

    [Fact]
    public void DataSocketsAndFunctionCallbacksCoexist()
    {
        var lib = new Dictionary<string, object> { ["mesh"] = (Raw)(a => a[0]) };
        var script = Script.Compile("out { original: mesh, created: map([1], mesh) }");
        var result = script.RunOutputs(new Dictionary<string, object> { ["mesh"] = 3d }, lib);
        Assert.Equal(3d, result["original"]);
        Assert.Equal(new object[] { 1d }, Assert.IsType<object[]>(result["created"]));
        Assert.Equal("true and :X == :X", Editing.Format("true and :X == :X"));
        Assert.Equal("false or not :Z == :Y", Editing.Format("false or not :Z == :Y"));
    }

    [Theory]
    [InlineData("f = (x: Number, y = x + 2, z = y * x) -> z; 3 |> f()", 15)]
    [InlineData("f = (x, y = 1 / 0) -> x * y; f(2, 3)", 6)]
    [InlineData("f = (size: Number = 60mm) -> size; f()", 0.06)]
    [InlineData("f = (a = max(4, 7), b = [2,3]) -> a + sum(b); f()", 12)]
    [InlineData("f = (a: Function = n -> n + 1) -> a(2); f()", 3)]
    [InlineData("f = overload((n: Number) -> 1, n -> 2); f(7)", 1)]
    [InlineData("f = overload(n -> 2, (n: Number) -> 1); f(7)", 1)]
    [InlineData("f = overload((n: Number, y = 1) -> y, (n: Number) -> 2); f(3)", 2)]
    [InlineData("f = overload(() -> 1, x -> 2); f()", 1)]
    [InlineData("f = overload((a: List) -> sum(a), (a: Tree) -> 2); f([1,3])", 4)]
    [InlineData("f = overload((a: List) -> sum(a), (a: Tree) -> 2); f(tree([1,3]))", 2)]
    [InlineData("f = overload((x: Boolean) -> 2, (x: Text) -> 5); f(true)", 2)]
    public void DispatchAndDefaults(string source, double expected) =>
        Assert.Equal(expected, (double)Script.Compile(source).Run(), 10);

    [Fact]
    public void OverloadsCanBeSharedAndMapped()
    {
        const string module = """
            _inc = (n: Number, delta = 5) -> n + delta
            describe = overload(_inc, (label: Text) -> label + "!")
            """;
        var script = Script.Compile("""[2, "a", 4] |> map(describe)""", module);
        Assert.Empty(script.InputNames());
        Assert.Equal(new object[] { 7d, "a!", 9d }, Assert.IsType<object[]>(script.Run()));
    }

    [Fact]
    public void DefaultsDiscoverSocketsButReadOnlyWhenRequired()
    {
        var script = Script.Compile("f = (x, y = x + extra) -> y; f(1,2)");
        Assert.Equal(["extra"], script.InputNames());
        Assert.Equal(2d, script.Run(new Dictionary<string, object> { ["extra"] = new MissingInput("extra") }));
    }

    [Fact]
    public void HostTypeNamesSelectOverloads()
    {
        var lib = new Dictionary<string, object>
        {
            ["type_of"] = (Native)(_ => "Plane"),
            ["frame"] = new object()
        };
        var script = Script.Compile("f = overload((x: Point) -> 0, (x: Plane) -> 1); frame |> f()");
        Assert.Equal(1d, script.Run(library: lib));
    }

    [Fact]
    public void AnnotationAndAxisColonsStayDistinct()
    {
        var source = Editing.Format("f=overload((a:Plane,v:Vector=:Z)->a |> move(v),(p:Point)->p);out{axis::X}");
        Assert.Contains("(a: Plane, v: Vector = :Z)", source);
        Assert.Contains("axis: :X", source);
        Assert.Equal(source, Editing.Format(source));
    }

    [Theory]
    [InlineData("f = (x = 4,y) -> y; f(1)", "Required parameter")]
    [InlineData("f = (x: Ponit) -> x; f(1)", "Unknown parameter type")]
    [InlineData("f = (x: Point, x = 3) -> x; f(1)", "Duplicate parameter")]
    public void ParseDiagnostics(string source, string expected) =>
        Assert.Contains(expected, Assert.Throws<FormatException>(() => Script.Compile(source)).Message);

    [Theory]
    [InlineData("f = (x: Text) -> x; f(1)", "expects Text, received Number")]
    [InlineData("f = (a: Number = true) -> a; f()", "expects Number, received Boolean")]
    [InlineData("f = (x, a = 1) -> x; f()", "expects (x, a = ...)")]
    [InlineData("f = overload((x: Number) -> 3, (y: Number) -> 2); f(1)", "Ambiguous overload")]
    [InlineData("f = overload((x: Number) -> 3, (y: Text) -> 2); f(true)", "No matching overload for (Boolean)")]
    [InlineData("f = overload((x: Number) -> 1 / 0, x -> x); f(1)", "Division by zero")]
    [InlineData("overload(abs, x -> 2)", "expects SLG lambdas")]
    [InlineData("overload(x -> 2)", "at least two lambdas")]
    public void RuntimeDiagnostics(string source, string expected)
    {
        var message = Assert.Throws<InvalidOperationException>(() => Script.Compile(source).Run()).Message;
        Assert.Contains(expected, message);
        Assert.Contains("Line 1", message);
    }
}
