using Xunit;

namespace Slg;

public class ExpansionTests
{
    // Simulate a host reserving most of the allowance without actually
    // generating millions of points in the test process.
    private static readonly Dictionary<string, object> Library = new()
    {
        ["reserve"] = (Native)(args =>
        {
            ExpansionBudget.Reserve((long)(double)args[0]);
            return 0d;
        }),
        ["leave"] = (Native)(args =>
        {
            ExpansionBudget.Reserve(ExpansionBudget.Remaining - (long)(double)args[0]);
            return 0d;
        })
    };

    [Theory]
    [InlineData("reverse([1,2,3])")]
    [InlineData("range(3)")]
    [InlineData("[[], [], []] + 2")]
    [InlineData("map_index([1,2,3], (x, i) -> x + i)")]
    [InlineData("dispatch([1], [true,false,true])")]
    [InlineData("map([1,2], x -> reverse([1,2]))")]
    [InlineData("split(\"1,2,3\", \",\")")]
    public void AggregateLimitAppliesAcrossOperatorsAndResetsAfterErrors(string expression)
    {
        var script = Script.Compile("start = leave(2)\n" + expression);
        var error = Assert.Throws<InvalidOperationException>(() => script.Run(null, Library));
        Assert.Contains("more than 20 million list items", error.Message);
        Assert.Contains("Line 2", error.Message);
        Assert.Equal(0d, Script.Compile("leave(0)").Run(null, Library));
    }

    [Fact]
    public void ListsThatAFunctionOnlyUsesDoNotAddUp()
    {
        Assert.Equal(0d, Script.Compile("range(9) |> map(i -> reserve(10000000)) |> sum()").Run(null, Library));
        Assert.Contains("more than 20 million list items", Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("range(9) |> map(i -> [reserve(10000000)]) |> len()").Run(null, Library)).Message);
        // They still take time.
        Assert.Contains("more than 100 million steps", Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("range(11) |> map(i -> reserve(10000000)) |> sum()").Run(null, Library)).Message);
    }

    [Fact]
    public void NestedEvaluationSharesTheRemainingAllowance()
    {
        var inner = Script.Compile("reserve(5)");
        var library = new Dictionary<string, object>(Library)
        {
            ["nested"] = (Native)(_ => inner.Run(null, Library))
        };
        Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("start = leave(4); nested()").Run(null, library));
        Assert.Equal(0d, Script.Compile("start = leave(5); nested()").Run(null, library));
        // A host function invoked outside SLG must not see a stale allowance.
        ExpansionBudget.Reserve(long.MaxValue);
    }

    [Fact]
    public void StopBeforeCallingACallbackWhenMapIsTooLarge()
    {
        int calls = 0;
        var library = new Dictionary<string, object>(Library) { ["touch"] = (Native)(_ => (double)++calls) };
        Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("start = leave(1); map([1,2], touch)").Run(null, library));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void RepeatedParentChargesEachChildAndIdentifiesTheOffendingPath()
    {
        var inputs = new Dictionary<string, object>
        {
            ["kids"] = new Tree(new Dictionary<string, object[]> { ["0;1"] = [1d], ["0;2"] = [2d] }),
            ["rates"] = new Tree(new Dictionary<string, object[]> { ["0"] = [1d, 2d, 3d] })
        };
        var script = Script.Compile("start = leave(7); align_parent(kids, rates)");
        var error = Assert.Throws<InvalidOperationException>(() => script.Run(inputs, Library));
        Assert.Contains("Target {0;2}, lookup {0}", error.Message);
        Assert.Contains("more than 20 million list items", error.Message);
    }

    [Fact]
    public void LiftedBranchesCanRetainIndependentCallbackArguments()
    {
        var tree = new Tree(new Dictionary<string, object[]> { ["0;2"] = [1d], ["0;10"] = [2d] });
        var result = Assert.IsType<Tree>(Shapes.Lift(row => row, [tree, 42d]));
        Assert.Equal(["0;2", "0;10"], result.Branches.Keys);
        Assert.Equal(new object[] { 1d, 42d }, Assert.IsType<object[]>(result.Branches["0;2"].Single()));
        Assert.Equal(new object[] { 2d, 42d }, Assert.IsType<object[]>(result.Branches["0;10"].Single()));
    }
}
