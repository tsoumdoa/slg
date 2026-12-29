using Xunit;

namespace Slg;

public class PathTests
{
    [Fact]
    public void SelectSparsePathAndBroadcastIt()
    {
        var tree = new Tree(new Dictionary<string, object[]> { ["4;8"] = [2d, 3d], ["4;2"] = [10d] });
        var inputs = new Dictionary<string, object> { ["a"] = tree };
        var result = Assert.IsType<Tree>(Script.Compile("a + branch(a, [4,2])").Run(inputs));
        Assert.Equal(new object[] { 12d, 13d }, result.Branches["4;8"]);
        Assert.Equal(3d, Script.Compile("a |> branch(paths(a) |> at(1)) |> at(1)").Run(inputs));
    }

    [Fact]
    public void RaggedListsStayNestedUntilOutput()
    {
        var output = Shapes.ToTree(Script.Compile("[[1,2],[],[3]] + 10").Run());
        Assert.Equal(new object[] { 11d, 12d }, output.Branches["0"]);
        Assert.Empty(output.Branches["1"]);
        Assert.Equal(new object[] { 13d }, output.Branches["2"]);
    }
}
