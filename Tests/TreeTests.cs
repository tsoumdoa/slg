using Xunit;

namespace Slg;

public class TreeTests
{
    private static Tree Run(string source, Tree a, Tree? b = null)
    {
        var inputs = new Dictionary<string, object> { ["a"] = a };
        if (b != null) inputs.Add("b", b);
        return Assert.IsType<Tree>(Script.Compile(source).Run(inputs));
    }

    [Fact]
    public void RaggedListsRepeatLastAtEachLevel()
    {
        var result = Script.Compile("[[1,2], [3], []] + [[10], [20,30]]").Run();
        var branches = Shapes.ToTree(result).Branches;
        Assert.Equal(new[] { "0", "1", "2" }, branches.Keys);
        Assert.Equal(new object[] { 11d, 12d }, branches["0"]);
        Assert.Equal(new object[] { 23d, 33d }, branches["1"]);
        Assert.Empty(branches["2"]);
    }

    [Fact]
    public void MatchByPathThenByItemWithNumericBranchOrder()
    {
        var a = new Tree(new Dictionary<string, object[]> { ["4;10"] = [3d], ["4;2"] = [1d, 2d] });
        var b = new Tree(new Dictionary<string, object[]> { ["4;2"] = [10d], ["4;10"] = [20d, 30d] });
        var branches = Run("a + b", a, b).Branches;
        Assert.Equal(new[] { "4;2", "4;10" }, branches.Keys);
        Assert.Equal(new object[] { 11d, 12d }, branches["4;2"]);
        Assert.Equal(new object[] { 23d, 33d }, branches["4;10"]);
    }

    [Fact]
    public void EqualBranchCountsCannotMaskPathMismatch()
    {
        var a = new Tree(new Dictionary<string, object[]> { ["0;2"] = [1d] });
        var b = new Tree(new Dictionary<string, object[]> { ["1;2"] = [2d] });
        var error = Assert.Throws<InvalidOperationException>(() => Run("a + b", a, b));
        Assert.Contains("0;2", error.Message);
    }

    [Fact]
    public void PlainListsBroadcastToEachBranchPreservingEmptyBranches()
    {
        var a = new Tree(new Dictionary<string, object[]> { ["3"] = [1d], ["5"] = [2d], ["9"] = [] });
        var branches = Run("a + [10,20]", a).Branches;
        Assert.Equal(new object[] { 11d, 21d }, branches["3"]);
        Assert.Equal(new object[] { 12d, 22d }, branches["5"]);
        Assert.Empty(branches["9"]);
    }

    [Fact]
    public void BranchPipelineIsLocalAndLeavesSourceUntouched()
    {
        var a = new Tree(new Dictionary<string, object[]> { ["2;3"] = [1d, 2d], ["9"] = [3d, 4d] });
        var result = Run("a |> branches(xs -> xs |> reverse() |> take(1))", a);
        Assert.Equal(new object[] { 2d }, result.Branches["2;3"]);
        Assert.Equal(new object[] { 4d }, result.Branches["9"]);
        Assert.Equal(new object[] { 1d, 2d }, a.Branches["2;3"]);
    }

    [Fact]
    public void NestedOutputsExtendExistingPathsWithoutRenumbering()
    {
        var tree = new Tree(new Dictionary<string, object[]>
        {
            ["8;3"] = [new object[] { 1d, 2d }, Array.Empty<object>()],
            ["9"] = [3d]
        });
        var branches = Shapes.ToTree(tree).Branches;
        Assert.Equal(new[] { "8;3;0", "8;3;1", "9" }, branches.Keys);
        Assert.Empty(branches["8;3;1"]);
    }

    [Fact]
    public void ConvertingNestedOutputsCannotSilentlyOverwriteAnExistingPath()
    {
        var tree = new Tree(new Dictionary<string, object[]>
        {
            ["0"] = [new object[] { 1d }],
            ["0;0"] = [2d]
        });
        Assert.Throws<InvalidOperationException>(() => Shapes.ToTree(tree));
    }
}
