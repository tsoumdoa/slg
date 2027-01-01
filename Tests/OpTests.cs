using Xunit;

namespace Slg;

public class OpTests
{
    private static object Run(string source, params Op[] ops) =>
        Script.Compile(source).Run(library: ops.ToDictionary(op => op.Name, op => (object)op.Bind(new Units(1000))));

    private static readonly Op Scale = new("scale_by", "", "", (double n, double factor = 2) => n * factor);
    private static readonly Op Total = new("total", "", "", (double[] items, double start = 0) => items.Sum() + start);
    private static readonly Op Rows = new("row_lengths", "", "", (double[][] rows) => rows.Select(r => (double)r.Length).ToArray());
    private static readonly Op Sample = new("sample_at", "", "", (Func<double, double> f, double x) => f(x));

    [Theory]
    [InlineData("scale_by(3)", "6")]
    [InlineData("scale_by([1, 2], [10, 100])", "[10, 200]")]
    [InlineData("total([1, 2, 3])", "6")]
    [InlineData("total(5)", "5")]
    [InlineData("total([])", "0")]
    [InlineData("total([[1, 2], [3]])", "[3, 3]")]
    [InlineData("total([[1, 2], [3]], [10, 20])", "[13, 23]")]
    [InlineData("total([1, 2], [10, 20])", "[13, 23]")]
    [InlineData("row_lengths([[1, 2], [3]])", "[2, 1]")]
    [InlineData("row_lengths([[[1], [2, 3]], [[4]]])", "[[1, 2], [1]]")]
    [InlineData("sample_at(x -> x * x, 3)", "9")]
    [InlineData("sample_at(abs, [-1, -2])", "[1, 2]")]
    public void ListsMatchAroundTypedParameters(string source, string expected) =>
        Assert.Equal(expected, Show(Run(source, Scale, Total, Rows, Sample)));

    [Fact]
    public void TreesMatchPerBranch()
    {
        var tree = (Tree)Run("tree([[1, 2], [3]]) |> total()", Total);
        Assert.Equal([3d], tree.Branches["0"]);
        Assert.Equal([3d], tree.Branches["1"]);
    }

    [Fact]
    public void ListsMatchAroundTheOverloadThatTakesTheirItems()
    {
        var op = new Op("glue", "", "", (double n, string[] words, double times = 1) => $"{n * times}{string.Concat(words)}",
            (double n, double m, string[] words) => $"{n}-{m}{string.Concat(words)}");
        Assert.Equal("[1-3ab, 2-4ab]", Show(Run("glue([1, 2], [3, 4], [\"a\", \"b\"])", op)));
        Assert.Equal("[10ab, 20ab]", Show(Run("glue([1, 2], [\"a\", \"b\"], 10)", op)));
    }

    [Fact]
    public void ASingleItemInABranchStandsForItself()
    {
        var op = new Op("repeat_each", "", "", (double n, double[] items) => items.Select(i => i * n).ToArray());
        var tree = (Tree)Run("repeat_each(tree([[2], [3]]), tree([[1, 2], [5]]))", op);
        Assert.Equal([2d, 4d], tree.Branches["0"]);
        Assert.Equal([15d], tree.Branches["1"]);
    }

    [Theory]
    [InlineData("scale_by(\"a\")", "Expected scale_by(n, [factor = 2]). Received Text.")]
    [InlineData("scale_by(1, 2, 3)", "Expected scale_by(n, [factor = 2]). Received Number, Number, Number.")]
    [InlineData("pick(1, 2.5)", "index must be a whole number, received 2.5.")]
    [InlineData("scale_by(1e300, 1e300)", "The result is not a finite number.")]
    [InlineData("sample_at(x -> \"a\", 1)", "The function must return Number, received Text.")]
    public void ErrorsNameTheExpectedArguments(string source, string message)
    {
        var pick = new Op("pick", "", "", (object[] items, int index) => items[index]);
        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => Run(source, Scale, pick, Sample)).Message);
    }

    [Fact]
    public void AnExactTypeWinsOverAConvertedOne()
    {
        Conversions.Register<Meters>("Meters", from: v => v is double d ? new Meters(d) : null);
        var op = new Op("describe", "", "", (Meters m) => "converted", (double n) => "exact");
        Assert.Equal("exact", Run("describe(3)", op));
        Assert.Equal("converted", Run("describe(3)", new Op("describe", "", "", (Meters m) => "converted")));
    }
    private readonly record struct Meters(double Value);

    [Fact]
    public void SignaturesDescribeTheDeclaration()
    {
        Assert.Equal("total(items: Number[], [start = 0]) → Number", Total.Signatures[0].Text);
        Assert.Equal("sample_at(f: Number -> Number, x) → Number", Sample.Signatures[0].Text);
        var signature = OpSignature.Parse("fold_all(items: Item[], seed: State, step: (State, Item) -> State, [count = 1]) → State[]");
        Assert.Equal(3, signature.Required);
        Assert.Equal("fold_all(seed: State, step: (State, Item) -> State, [count = 1]) → State[]", signature.PipeText);
        Assert.Equal(["State", "Item"], OpSignature.Callback(signature.Parameters[2].Type).Arguments);
    }

    internal static string Show(object value) => value is object[] items
        ? "[" + string.Join(", ", items.Select(Show)) + "]" : FormattableString.Invariant($"{value}");
}
