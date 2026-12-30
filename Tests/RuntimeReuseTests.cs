using System.Collections.Frozen;
using Xunit;

namespace Slg;

public class RuntimeReuseTests
{
    [Fact]
    public void FrozenHostPreservesPrecedenceOperatorsAndScalarLifting()
    {
        var host = new Dictionary<string, object>
        {
            ["meter"] = 1000d,
            ["len"] = (Raw)(_ => -1d),
            ["abs"] = (Native)(_ => 37d),
            ["+"] = (Native)(_ => 12d)
        }.ToFrozenDictionary(StringComparer.Ordinal);
        var script = Script.Compile("[1m, len([4,5]), abs(5), 2+3, true+3, true+[1,2], sqrt(9)]");
        object[] values = Assert.IsType<object[]>(script.Run(library: host));
        Assert.Equal(new object[] { 1000d, 2d, 37d, 5d, 12d }, values[..5]);
        Assert.Equal(new object[] { 12d, 12d }, Assert.IsType<object[]>(values[5]));
        Assert.Equal(3d, values[6]);
    }

    [Fact]
    public void MutableHostIsStillSnapshotted()
    {
        var library = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["width"] = 7d };
        library["change"] = (Native)(_ => library["width"] = 11d);
        var script = Script.Compile("n = change(0); width");
        Assert.Equal(7d, script.Run(library: library));
        Assert.Equal(11d, script.Run(library: library));
        Assert.Throws<InvalidOperationException>(() => Script.Compile("WIDTH").Run(library: library));
    }

    [Fact]
    public void ExplicitTreeMaterializesNestedItemsAndKeepsFlatEmptyPaths()
    {
        var tree = new Tree(new Dictionary<string, object[]>
        {
            ["2;5"] = [new object[] { 41d }, new object[] { 42d }],
            ["3;9"] = []
        });
        var inputs = new Dictionary<string, object> { ["data"] = tree };
        Assert.Equal(42d, Script.Compile("branch(tree(data), [2,5,1]) |> first()").Run(inputs));
        Assert.Equal(0d, Script.Compile("branch(data, [3,9]) |> len()").Run(inputs));
        Assert.Throws<InvalidOperationException>(() => Script.Compile("branch(tree(data), [2,5])").Run(inputs));
        inputs["data"] = new Tree(new Dictionary<string, object[]> { ["3;9"] = [] });
        Assert.Equal(0d, Script.Compile("branch(data, [3,9]) |> len()").Run(inputs));
        Assert.Throws<InvalidOperationException>(() => Script.Compile("branch(data, [3,9,0])").Run(inputs));
    }

    [Fact]
    public void GuardsStillLocateDeepLeaf()
    {
        var tree = new Tree(new Dictionary<string, object[]> { ["3;6"] = [1d, new object[] { "bad" }] });
        var inputs = new Dictionary<string, object> { ["values"] = new object[] { tree } };
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("in { values: Number }; values").Run(inputs));
        Assert.Contains("Input 'values'[0]{3;6}[1][0] expects Number, received Text.", ex.Message);
    }
}
