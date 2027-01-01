using Xunit;

namespace Slg;

/// <summary>What the scripts in Idioms/syntax.txt cannot show: inputs, caching, limits and the editor.</summary>
public class SyntaxTests
{
    private static Dictionary<string, object> Inputs(params (string Name, object Value)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Value);

    [Fact]
    public void DefaultsFillInputsThatHaveNoData()
    {
        var script = Script.Compile("in { width: Number = 3000, label: Text = \"A\", angle = 0.5pi }\n$\"{label}{width}\"");
        Assert.Equal(["width", "label", "angle"], script.InputNames());
        Assert.Equal("A3000", script.Run());
        Assert.Equal("A3000", script.Run(Inputs(("width", new MissingInput("width")))));
        Assert.Equal("B5", script.Run(Inputs(("width", 5d), ("label", "B"))));
        var cache = new SolveCache();
        Assert.Equal("A3000", script.RunCached(cache: cache)["R"]);
        Assert.Equal("A7", script.RunCached(Inputs(("width", 7d)), cache: cache)["R"]);
        Assert.Equal("A3000", script.RunCached(cache: cache)["R"]);
    }

    [Theory]
    [InlineData("in { a = 1, b = a }\nb", "The default of 'b' must be a fixed value")]
    [InlineData("in { b = sin(1) }\nb", "The default of 'b' must be a fixed value")]
    [InlineData("in { b = }\nb", "Expected a value for 'b'")]
    [InlineData("in { b: Number = \"a\" }\nb", "Input 'b'{0}[0] expects Number, received Text")]
    public void DefaultsAreFixedValues(string source, string message) =>
        Assert.Contains(message, Assert.ThrowsAny<Exception>(() => Script.Compile(source).Run()).Message);

    [Fact]
    public void SocketEditsKeepDefaults()
    {
        const string source = "in { width: Number = 3000, label: Text = \"A\" }\n$\"{label}{width}\"";
        string renamed = PortEditing.Change(source, true, "width", "w");
        Assert.Equal("in { w: Number from width = 3000, label: Text = \"A\" }\n$\"{label}{w}\"", renamed);
        Assert.Equal("in { w: Number = 3000, label: Text = \"A\" }\n$\"{label}{w}\"", Script.Compile(renamed).SavedSource);
        Assert.Equal("in { width: Number = 3000, label: Text = \"A\", depth }\n$\"{label}{width}\"",
            PortEditing.Change(source, true, null, "depth"));
    }

    [Theory]
    [InlineData("0 < w <= 10", "0 < v <= 10")]
    [InlineData("0 < w * 2 <= w", "0 < v * 2 <= v")]
    [InlineData("$\"a {w:0.0} {[w, w][0]}\"", "$\"a {v:0.0} {[v, v][0]}\"")]
    [InlineData("w |> [_, _^w]", "v |> [_, _^v]")]
    [InlineData("if w > 1 then w else -w", "if v > 1 then v else -v")]
    [InlineData("xs = 0..w by w\nxs[w..]", "xs = 0..v by v\nxs[v..]")]
    [InlineData("[a, b] = [w, 2]\n[..[a], w]", "[a, b] = [v, 2]\n[..[a], v]")]
    [InlineData("f = n -> if n < w then n else f(n - w)\ntry(f(w), w)", "f = n -> if n < v then n else f(n - v)\ntry(f(v), v)")]
    [InlineData("[[1]] |> sort_by(len(w))", "[[1]] |> sort_by(len(v))")]
    public void RenamingASocketReachesEveryForm(string source, string expected)
    {
        Assert.Equal(["w"], Script.Compile(source).InputNames());
        Assert.Equal("in { v from w }\n" + expected, PortEditing.Change(source, true, "w", "v"));
    }

    [Theory]
    [InlineData("n -> if n < 1 then 0 else n + f(n - 1)")]
    [InlineData("n -> if n < 1 then 0 else [n] |> map(m -> f(m - 1)) |> sum() |> _ + n")]
    public void RecursionRunsOnASmallStack(string body)
    {
        var script = Script.Compile($"f = {body}\nf(n)");
        object? result = null;
        string? error = null;
        // The thread of a host such as Rhino can have as little as 1 MB.
        var thread = new Thread(() =>
        {
            result = script.Run(Inputs(("n", 150d)));
            error = Assert.ThrowsAny<InvalidOperationException>(() => script.Run(Inputs(("n", 1e6)))).Message;
        }, 1 << 20);
        thread.Start();
        thread.Join();
        Assert.Equal(150d * 151 / 2, result);
        Assert.Contains("nesting limit exceeded", error);
    }

    [Fact]
    public void RecursiveFunctionsAreCachedLikeOthers()
    {
        var script = Script.Compile("""
            f = n -> if n < 1 then k else f(n - 1) + 1
            total = range(1000) |> map(i -> f(3)) |> sum()
            total
            """);
        var cache = new SolveCache();
        Assert.Equal(5000d, script.RunCached(Inputs(("k", 2d)), cache: cache)["R"]);
        Assert.Equal(5000d, script.RunCached(Inputs(("k", 2d)), cache: cache)["R"]);
        Assert.True(cache.Hits > 0);
        Assert.Equal(6000d, script.RunCached(Inputs(("k", 3d)), cache: cache)["R"]);
    }

    [Fact]
    public void ModulesUseTheNewForms()
    {
        const string library = "[a, b] = [1, 2]\nfact = n -> if n < 2 then a else n * fact(n - 1)\nbetween = x -> 0 < x + 1 < b";
        Assert.Equal(["a", "b", "between", "fact"], Script.Compile("1", library).ModuleExports.Order());
        Assert.Equal(new object[] { 24d, true }, Script.Compile("[fact(4), between(0)]", library).Run());
    }

    [Theory]
    [InlineData("0..3", "Number")]
    [InlineData("\"abc\"[1]", "Text")]
    [InlineData("$\"{1}\"", "Text")]
    [InlineData("#fff", "Color")]
    [InlineData("f = n -> if n < 2 then 1 else n * f(n - 1)\nf(3)", "Number")]
    [InlineData("f = n -> f(n)\nf(3)", null)]
    [InlineData("zip([1], [2]) |> map((a, b) -> a + b)", "Number")]
    [InlineData("[a, b] = [\"x\", \"y\"]\na", "Text")]
    [InlineData("in { label = \"A\" }\nlabel", "Text")]
    [InlineData("try(number(\"x\"), 0)", "Number")]
    [InlineData("if [true, false] then 1 else 2", "Number")]
    [InlineData("2^[1, 2]", "Number")]
    [InlineData("3 |> _ * 2", "Number")]
    public void TypesAreInferred(string source, string? type) =>
        Assert.Equal(type, Editing.InferOutputs(source).GetValueOrDefault("R"));
}
