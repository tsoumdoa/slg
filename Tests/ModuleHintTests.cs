using Xunit;

namespace Slg;

public class ModuleHintTests
{
    private const string Library = "_at = (size: Number) -> point(size, 2); " +
        "anchor = _at; mark = (d: Number, h = 3) -> _at(d); " +
        "select = overload((p: Point) -> p.x, (n: Number) -> _at(n)); " +
        "apply = (n: Number, f: Function) -> f(n); gain = 2";
    private static readonly Editing.ModuleInfo Lib = new(Library);

    [Fact]
    public void ExportsHaveSignaturesAndReturnTypesWithoutPrivateBindings()
    {
        Assert.Contains("mark(d: Number, h = ...) → Point", Editing.Complete("mar", module: Lib));
        Assert.Contains("gain", Editing.Complete("gai", module: Lib));
        Assert.Empty(Editing.Complete("_at", module: Lib));
        Assert.Null(Editing.Signature("_at(", module: Lib));
        Assert.Equal("anchor(size: Number) → Point", Editing.Signature("anchor(", module: Lib));
        Assert.Equal("mark(h = ...) → Point", Editing.Signature("4 |> mark(", module: Lib));
        Assert.Equal("select() → Number", Editing.Signature("origin |> select(", module: Lib));
        Assert.DoesNotContain(Editing.Complete("origin |> mar", module: Lib), x => x.StartsWith("mark("));
        Assert.Contains("x → Number", Editing.Complete("mark(3).", module: Lib));
        Assert.DoesNotContain("area → Number", Editing.Complete("mark(3).", module: Lib));
        Assert.Equal("Point", Editing.InferOutputs("apply(2, anchor)", module: Lib)["R"]);
        Assert.Equal("Number", Editing.InferOutputs("select(origin)", module: Lib)["R"]);
    }

    [Fact]
    public void ShadowingAndLambdaParametersAreLexicallyScoped()
    {
        Assert.Contains("width", Editing.Complete("f = (width, height) -> wid"));
        Assert.Contains("height", Editing.Complete("f = (width, height) -> width + hei"));
        Assert.Contains("corner", Editing.Complete("a = points |> map(corner -> cor"));
        Assert.DoesNotContain("corner", Editing.Complete("a = points |> map(corner -> corner.x)\ncor"));
        Assert.DoesNotContain("width", Editing.Complete("f = (width, height) -> width + height\nwid"));
        Assert.Equal("mark(x)", Editing.Signature("mark = x -> x\nmark(", module: Lib));
        Assert.Null(Editing.Signature("mark = 1\nmark(", module: Lib));
        Assert.Equal(["mark"], Editing.Complete("map(points, mark -> mar", module: Lib));
        Assert.Equal("mark(d: Number, h = ...) → Point", Editing.Signature("mark(", module: Lib));
    }

    [Fact]
    public void DraftLocationsAreLocalAndContainerAnnotationsKeepWireLeafTypes()
    {
        const string src = "in { numbers: List, points: Tree }\nout { pts: map(numbers, anchor), x: points.x }";
        Editing.AnalyzeDraft(src, Library, new Dictionary<string,string> { ["numbers"]="Number[]", ["points"]="Tree<Point>" },
            out var hints, out var outputs);
        Assert.Equal("Point", outputs["pts"]);
        Assert.Equal("Number", outputs["x"]);
        Assert.Contains(hints, h => h.Name == "points" && h.Type == "Tree<Point>");
        Assert.Contains(hints, h => h.Name == "numbers" && h.Type == "List<Number>");
        Assert.All(hints, h => Assert.Equal(h.Name.TrimStart('.'), src.Substring(h.Start, h.Length)));
    }
}
