using Xunit;

namespace Slg;

public class TreeAccessTests
{
    private const string Setup = "t = with_paths([[0,10],[0,2,9],[0,2,4]], [[],[12,13],[1,2,3]]); ";
    private static Tree Result(string expression) => Assert.IsType<Tree>(Script.Compile(Setup + expression).Run());

    [Fact]
    public void PositionsRestartInEachBranchAndKeepEmptyPaths()
    {
        var mapped = Result("t |> map_index((v, i) -> v + i * 10)");
        Assert.Equal(["0;2;4", "0;2;9", "0;10"], mapped.Branches.Keys);
        Assert.Equal(new object[] { 1d, 12d, 23d }, mapped.Branches["0;2;4"]);
        Assert.Equal(new object[] { 12d, 23d }, mapped.Branches["0;2;9"]);
        Assert.Empty(mapped.Branches["0;10"]);
        var filtered = Result("t |> filter_index((v, i) -> i == 2)");
        Assert.Equal(new object[] { 3d }, filtered.Branches["0;2;4"]);
        Assert.Empty(filtered.Branches["0;2;9"]);
        Assert.Empty(filtered.Branches["0;10"]);
    }

    [Fact]
    public void FlatListsAndScalarsUseTheSameIndexConvention()
    {
        var result = Script.Compile("range(5) |> filter_index((v, i) -> i % 2 == 0) |> map_index((v, i) -> v + i)").Run();
        Assert.Equal(new object[] { 0d, 3d, 6d }, Assert.IsType<object[]>(result));
        Assert.Equal(new object[] { 7d }, Assert.IsType<object[]>(Script.Compile("map_index(7,(n,i) -> n+i)").Run()));
    }

    [Fact]
    public void BranchArgumentsAreItemsThenNumericPath()
    {
        var mapped = Result("t |> map_branches((items: List, p: List) -> [sum(items), last(p)])");
        Assert.Equal(new object[] { 6d, 4d }, mapped.Branches["0;2;4"]);
        Assert.Equal(new object[] { 0d, 10d }, mapped.Branches["0;10"]);
        var filtered = Result("t |> filter_branches((items,p) -> last(p) > 4)");
        Assert.Equal(["0;2;9", "0;10"], filtered.Branches.Keys);
        Assert.Empty(filtered.Branches["0;10"]);
        var lengths = Result("t |> map_branches((b,p) -> len(b))");
        Assert.Equal(new object[] { 0d }, lengths.Branches["0;10"]);
    }

    [Theory]
    [InlineData("t |> item_at([0,2,9],1)", 13)]
    [InlineData("item_at(t,[0,2,4],0)", 1)]
    [InlineData("with_paths([4,2],[20,10]) |> item_at(2,0)", 10)]
    [InlineData("item_at(tree([[3],[4]]),[1],0)", 4)]
    public void ItemLookupIsByFullAddress(string expression, double expected) =>
        Assert.Equal(expected, Script.Compile(Setup + expression).Run());

    [Fact]
    public void RepathIsImmutableAndPreservesEmptyBranches()
    {
        var outputs = Script.Compile(Setup + "out { a: t, b: repath(t, p -> [5, last(p)]) }").RunOutputs();
        var original = Assert.IsType<Tree>(outputs["a"]);
        var changed = Assert.IsType<Tree>(outputs["b"]);
        Assert.Equal(["0;2;4", "0;2;9", "0;10"], original.Branches.Keys);
        Assert.Equal(["5;4", "5;9", "5;10"], changed.Branches.Keys);
        Assert.Equal(original.Branches["0;2;4"], changed.Branches["5;4"]);
        Assert.Empty(changed.Branches["5;10"]);
    }

    [Theory]
    [InlineData("t", "2;4,2;9,10")]
    [InlineData("with_paths([[2,3,4]], [[]])", "4")]
    [InlineData("with_paths([[2,3],[2,3,4]], [1,2])", "3,3;4")]
    [InlineData("with_paths([[2,30,4],[2,3,4]], [1,2])", "3;4,30;4")]
    [InlineData("with_paths([[2,30,4],[20,3,4]], [1,2])", "2;30;4,20;3;4")]
    [InlineData("with_paths([], [])", "")]
    public void SimplifyOnlyDropsWholeSharedPathComponents(string input, string paths) =>
        Assert.Equal(paths, string.Join(",", Result(input + " |> simplify()").Branches.Keys));

    [Theory]
    [InlineData("item_at(t, [0,2], 0)", "Missing branch {0;2}")]
    [InlineData("item_at(t, [0,10], 0)", "outside branch {0;10} of length 0")]
    [InlineData("item_at(t, [0,2,4], -1)", "nonnegative integer")]
    [InlineData("with_paths([[2]], [])", "one path per branch")]
    [InlineData("with_paths([[3,4],[3,4]], [1,2])", "Duplicate branch path {3;4}")]
    [InlineData("with_paths([[]], [[]])", "nonempty path")]
    [InlineData("with_paths([[0.5]], [1])", "nonnegative integer")]
    [InlineData("filter_index([1], (v,i) -> 0)", "boolean predicate")]
    [InlineData("filter_branches(t, (b,p) -> [true])", "boolean predicate")]
    [InlineData("repath(t, p -> [0])", "Duplicate branch path {0}")]
    [InlineData("repath(t, p -> [])", "nonempty path")]
    [InlineData("item_at(t, [0])", "expects 3 arguments")]
    public void BadAddressesAndPredicatesAreLocated(string expression, string message)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Script.Compile(Setup + expression).Run());
        Assert.Contains(message, ex.Message);
        Assert.Contains("Line 1, column", ex.Message);
    }
}
