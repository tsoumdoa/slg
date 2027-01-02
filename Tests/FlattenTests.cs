using Xunit;

namespace Slg;

public class FlattenTests
{
    private static object[] Values(string source) =>
        Assert.IsType<object[]>(Script.Compile(source).Run());

    [Fact]
    public void ZippedParentCanShareItsGeneratedRowAddressWithAnEmptyChild()
    {
        const string setup = "t = with_paths([[3],[3,0]], [[1],[]]); ";
        Assert.Equal(new object[] { 1d, 1d }, Values(setup + "zip(t,t) |> flatten()"));
        // Explicit conversion still has to create real, unique addresses.
        var error = Assert.Throws<InvalidOperationException>(() => Script.Compile(setup + "zip(t,t) |> tree()").Run());
        Assert.Contains("Duplicate branch path {3;0}", error.Message);
    }

    [Fact]
    public void DescendantPathsNeverInterleaveRowsOfTheirParent()
    {
        var items = Values("t = with_paths([[3],[3,0,0]], [[[1,2],[3,4]], [9]]); flatten(t)");
        Assert.Equal(new object[] { 1d, 2d, 3d, 4d, 9d }, items);
    }

    [Fact]
    public void NestedTreesKeepNumericBranchOrderAndRepeatedOccurrences()
    {
        var items = Values("""
            t = with_paths([[10],[2],[2,0]], [[7],[[1,2],[],[3]], [5]])
            flatten([0, t, [], [t, 8]])
            """);
        Assert.Equal(new object[] { 0d, 1d, 2d, 3d, 5d, 7d, 1d, 2d, 3d, 5d, 7d, 8d }, items);
        Assert.Empty(Values("flatten([[], with_paths([], [])])"));
        Assert.Equal(new object[] { "hello" }, Values("flatten(\"hello\")"));
    }

    [Fact]
    public void FlattenChecksBothOutputBudgetAndInputDepth()
    {
        var library = new Dictionary<string, object>
        {
            ["leave"] = (Native)(a => { ExpansionBudget.Reserve(ExpansionBudget.Remaining - (long)(double)a[0]); return 0d; })
        };
        var inputs = new Dictionary<string, object> { ["rows"] = new object[] { 1d, 2d } };
        var script = Script.Compile("n = leave(3); flatten([rows, rows])");
        var budget = Assert.Throws<InvalidOperationException>(() => script.Run(inputs, library));
        Assert.Contains("more than 20 million list items", budget.Message);

        object nested = 1d;
        for (int i = 0; i < 140; i++) nested = new object[] { nested };
        inputs["rows"] = nested;
        var depth = Assert.Throws<InvalidOperationException>(() => Script.Compile("flatten(rows)").Run(inputs));
        Assert.Contains("Collection nesting exceeds", depth.Message);
    }
}
