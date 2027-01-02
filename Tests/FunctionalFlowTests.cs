using Xunit;

namespace Slg;

public class FunctionalFlowTests
{
    private static object Check(string source, string? lib = null)
    {
        var formatted = Editing.Format(source);
        Assert.Equal(formatted, Editing.Format(formatted));
        var script = Script.Compile(formatted, lib);
        Assert.Empty(script.InputNames());
        return script.Run();
    }

    [Fact]
    public void ClosuresUseTheirOwnCapturedStateAcrossMultipleStages()
    {
        const string lib = "_adder = k -> n -> n + k\nraise = _adder(4)\nstep = (acc, n) -> acc + n";
        var result = Check("delta = 3\n[1,2,3] |> map(raise) |> map(n -> n * delta) |> scan(1, step) |> pairwise((a,b) -> b-a)", lib);
        Assert.Equal(new object[] { 15d, 18d, 21d }, Assert.IsType<object[]>(result));
    }

    [Fact]
    public void FoldIsLeftAssociativeAndRespectsTheSeedOnEmpty()
    {
        Assert.Equal(3d, Check("[3,4] |> fold(10, (s,n) -> s-n)"));
        Assert.Equal(10d, Check("[] |> fold(10, (s,n) -> s-n)"));
        Assert.Equal("abc", Check("""["a","b","c"] |> fold("", (s,n) -> s+n)"""));
        Assert.Equal(new object[] { 9d }, Assert.IsType<object[]>(Check("[] |> scan(9, (s,n) -> s+n)")));
    }

    [Fact]
    public void TreeOperationsRestartOnEachBranch()
    {
        const string src = "with_paths([[1,5],[1,9],[9]], [[3,4],[],[9]])";
        var levels = Assert.IsType<Tree>(Check(src + " |> scan(10, (s,n) -> s+n)"));
        Assert.Equal(new object[] { 10d, 13d, 17d }, levels.Branches["1;5"]);
        Assert.Equal(new object[] { 10d }, levels.Branches["1;9"]);
        Assert.Equal(new object[] { 10d, 19d }, levels.Branches["9"]);
        var totals = Assert.IsType<Tree>(Check(src + " |> fold(10, (s,n) -> s+n)"));
        Assert.Equal(new object[] { 10d }, totals.Branches["1;9"]);
        var diffs = Assert.IsType<Tree>(Check(src + " |> pairwise((a,b) -> b-a)"));
        Assert.Equal(new object[] { 1d }, diffs.Branches["1;5"]);
        Assert.Empty(diffs.Branches["1;9"]);
        Assert.Empty(diffs.Branches["9"]);
    }

    [Fact]
    public void FlatMapFlattensOnlyCallbackListsAndKeepsEmptyPaths()
    {
        var tree = Assert.IsType<Tree>(Check("with_paths([[0,2],[0,7]], [[1,2],[]]) |> flat_map(n -> [n, [n*2]])"));
        var items = tree.Branches["0;2"];
        Assert.Equal(4, items.Length);
        Assert.Equal(new object[]{4d}, Assert.IsType<object[]>(items[3]));
        Assert.Empty(tree.Branches["0;7"]);
        var error = Assert.Throws<InvalidOperationException>(() => Check("[1] |> flat_map(n -> n)"));
        Assert.Contains("List", error.Message);
        Assert.Contains("item 0", error.Message);
    }

    [Fact]
    public void InferenceTracksAccumulatorsAndAdjacentItems()
    {
        Assert.Equal("Number", Editing.InferOutputs("[1,2] |> fold(0,(s,n)->s+n)")["R"]);
        Assert.Equal("Line", Editing.InferOutputs("[origin,point(2,0)] |> pairwise(line)")["R"]);
        Assert.Contains("z → Number", Editing.Complete("[origin] |> scan(origin,(p,v) -> p."));
        Assert.Contains("length → Number", Editing.Complete("[origin,origin] |> pairwise(line) |> first()."));
        Assert.Equal("Point", Editing.InferOutputs("[1] |> flat_map(n -> [point(n,0)])")["R"]);
    }

    [Fact]
    public void GroupingPreservesEncounterOrderAndComparesComputedPathKeys()
    {
        var rows = (object[])Check("[3,2,5,6,4] |> group_by(n -> [n % 2]) |> map(sum)");
        Assert.Equal(new object[] { 8d, 12d }, rows);
    }

    [Fact]
    public void PairListsPreserveNestedItemsAndUseFullPaths()
    {
        var t = (Tree)Check("a = with_paths([[0,2],[3]], [[5,6],[]]); b = with_paths([[3],[0,2]], [[],[20,30]]); a |> zip(b) |> map(sum)");
        Assert.Equal(new object[] { 25d, 36d }, t.Branches["0;2"]);
        Assert.Empty(t.Branches["3"]);
        var lengths = (object[])Check("[[1,2]] |> concat([[3]]) |> map(len)");
        Assert.Equal(new object[] { 2d, 1d }, lengths);
        var appended = (Tree)Check("with_paths([[0,2],[3]], [[5,6],[]]) |> concat([7])");
        Assert.Equal(new object[] { 7d }, appended.Branches["3"]);
    }

    [Theory]
    [InlineData("zip([1,2],[3])", "equal lengths")]
    [InlineData("concat(with_paths([[1]], [[]]), with_paths([[2]], [[]]))", "path mismatch")]
    [InlineData("zip(with_paths([[2,4]], [[3]]), [])", "Branch {2;4}: zip requires equal lengths")]
    public void UnevenPairsFailLoudly(string source, string problem) =>
        Assert.Contains(problem, Assert.Throws<InvalidOperationException>(() => Check(source)).Message);
}
