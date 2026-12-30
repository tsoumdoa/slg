using Xunit;

namespace Slg;

public class NestedTreeAddressTests
{
    private const string Pairs = "zip(with_paths([[3]], [[1,3]]), [2,4])";

    [Theory]
    [InlineData(Pairs)]
    [InlineData("group_by(with_paths([[3]], [[1,2,3,4]]), n -> floor((n - 1) / 2))")]
    [InlineData("with_paths([[3]], [[[1,2],[3,4]]])")]
    public void ReadsAndCallbacksUseTheSameAddressForListValuedItems(string expression)
    {
        var result = Script.Compile("t = " + expression + "; " + """
            p = first(paths(t))
            out {
              address: p,
              branchCount: len(paths(t)),
              pair: item_at(t, p, 0),
              next: last(branch(t, p)),
              lengths: branches(t, len),
              mapped: map_branches(t, (items, path) -> [len(items), first(path)]),
              filtered: filter_branches(t, (items, path) -> len(items) == 2),
              shifted: repath(t, path -> path + 10)
            }
            """).RunOutputs();
        Assert.Equal(new object[] { 3d }, Assert.IsType<object[]>(result["address"]));
        Assert.Equal(1d, result["branchCount"]);
        Assert.Equal(new object[] { 1d, 2d }, Assert.IsType<object[]>(result["pair"]));
        Assert.Equal(new object[] { 3d, 4d }, Assert.IsType<object[]>(result["next"]));
        Assert.Equal(new object[] { 2d }, Assert.IsType<Tree>(result["lengths"]).Branches["3"]);
        Assert.Equal(new object[] { 2d, 3d }, Assert.IsType<Tree>(result["mapped"]).Branches["3"]);
        Assert.Equal(["3"], Assert.IsType<Tree>(result["filtered"]).Branches.Keys);
        Assert.Equal(["13"], Assert.IsType<Tree>(result["shifted"]).Branches.Keys);
    }

    [Fact]
    public void TreeConversionCreatesChildPathsOnlyWhenRequested()
    {
        var source = $"t = {Pairs}; ";
        foreach (var reader in new[] { "branch(t, [3,0])", "item_at(t, [3,0], 0)" })
            Assert.Contains("Missing branch {3;0}", Assert.Throws<InvalidOperationException>(() =>
                Script.Compile(source + reader).Run()).Message);
        var output = Script.Compile(source + """
            u = tree(t)
            out { expanded: u, firstValue: item_at(u, first(paths(u)), 0), secondPair: branch(u, [3,1]), flat: flatten(t) }
            """).RunOutputs();
        Assert.Equal(["3;0", "3;1"], Assert.IsType<Tree>(output["expanded"]).Branches.Keys);
        Assert.Equal(1d, output["firstValue"]);
        Assert.Equal(new object[] { 3d, 4d }, Assert.IsType<object[]>(output["secondPair"]));
        Assert.Equal(new object[] { 1d, 2d, 3d, 4d }, Assert.IsType<object[]>(output["flat"]));
    }

    [Fact]
    public void ExplicitChildAndEmptySiblingAreIndependentOfListValuedParent()
    {
        var output = Script.Compile("""
            t = with_paths([[3],[3,0],[3,1]], [[[1,2]], [[9,10]], []])
            targets = with_paths([[3,0],[3,1,7],[3,2]], [[1],[1],[1]])
            out {
              exact: branch(t, [3,0]),
              ancestor: parent_branch(t, [3,2]),
              aligned: align_parent(targets, t),
              matched: match_parent(targets, t, (a,b) -> a+b),
              sizes: branches(t, len)
            }
            """).RunOutputs();
        static object[] SinglePair(object value) => Assert.IsType<object[]>(Assert.Single(Assert.IsType<object[]>(value)));
        Assert.Equal(new object[] { 9d, 10d }, SinglePair(output["exact"]));
        Assert.Equal(new object[] { 1d, 2d }, SinglePair(output["ancestor"]));
        var aligned = Assert.IsType<Tree>(output["aligned"]).Branches;
        Assert.Equal(new object[] { 9d, 10d }, SinglePair(aligned["3;0"]));
        Assert.Empty(aligned["3;1;7"]);
        Assert.Equal(new object[] { 1d, 2d }, SinglePair(aligned["3;2"]));
        var matched = Assert.IsType<Tree>(output["matched"]).Branches;
        Assert.Equal(new object[] { 10d, 11d }, SinglePair(matched["3;0"]));
        Assert.Empty(matched["3;1;7"]);
        Assert.Equal(new object[] { 2d, 3d }, SinglePair(matched["3;2"]));
        Assert.Equal(["3", "3;0", "3;1"], Assert.IsType<Tree>(output["sizes"]).Branches.Keys);
    }

    [Fact]
    public void PlainListsStillAcquirePathsWhenAddressed()
    {
        var result = Script.Compile("""
            rows = [[1,2], [], [3,4]]
            out {
              firstPair: branch(rows, first(paths(rows))),
              empty: branch(rows, 1),
              lastValue: item_at(rows, last(paths(rows)), 1),
              inherited: parent_branch(rows, [2,9])
            }
            """).RunOutputs();
        Assert.Equal(new object[] { 1d, 2d }, Assert.IsType<object[]>(result["firstPair"]));
        Assert.Empty(Assert.IsType<object[]>(result["empty"]));
        Assert.Equal(4d, result["lastValue"]);
        Assert.Equal(new object[] { 3d, 4d }, Assert.IsType<object[]>(result["inherited"]));
    }

    [Fact]
    public void BranchHintsKeepBothListLayersInsideTheCallback()
    {
        var hints = Editing.InferHints($"t = {Pairs}; branches(t, pairs -> first(pairs))", null, out _);
        Assert.Contains(hints, h => h.Name == "pairs" && h.Type == "List<List<Number>>");
    }
}
