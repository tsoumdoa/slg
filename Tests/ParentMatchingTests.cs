using Xunit;

namespace Slg;

public class ParentMatchingTests
{
    private static object Run(string source, Tree target, object lookup) =>
        Script.Compile(source).Run(new Dictionary<string, object> { ["target"] = target, ["rates"] = lookup });

    private static Tree Branch(string path, params object[] items) =>
        new(new Dictionary<string, object[]> { [path] = items });

    [Fact]
    public void ExactThenDeepestParentPreservesFullAddress()
    {
        var source = """
            details = with_paths([[0,2,7], [0,2,10], [0,3,4,5], [0,20,1]], [[1], [2], [3], [4]])
            rates = with_paths([[0], [0,2], [0,2,7], [0,3], [0,9]], [[2], [10], [100], [20], [90]])
            details |> match_parent(rates, (item, rate) -> item * rate)
            """;
        var result = Assert.IsType<Tree>(Script.Compile(source).Run()).Branches;
        Assert.Equal(["0;2;7", "0;2;10", "0;3;4;5", "0;20;1"], result.Keys);
        Assert.Equal([100d, 20d, 60d, 8d], result.Values.Select(a => Assert.IsType<double>(Assert.Single(a))));
    }

    [Fact]
    public void AlignedTreeCanUseNormalArithmetic()
    {
        var target = Branch("0;2;1", 1d, 2d);
        var values = Run("target + align_parent(target, rates)", target, Branch("0;2", 3d));
        Assert.Equal(new object[] { 4d, 5d }, Assert.IsType<Tree>(values).Branches["0;2;1"]);
        Assert.Throws<InvalidOperationException>(() => Run("target + rates", target, Branch("0;2", 3d)));
        Assert.Equal(new object[] { 1d, 2d }, target.Branches["0;2;1"]);
    }

    [Theory]
    [InlineData("0;2", "0;2;4")]
    [InlineData("0;20", "0;2")]
    [InlineData("2;1", "1;1")]
    [InlineData("0;2;4", "0;2;5")]
    public void NeverBorrowFromChildSiblingOrPartialComponent(string path, string candidate)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Run("align_parent(target, rates)", Branch(path, 1d), Branch(candidate, 2d)));
        Assert.Contains($"{{{path}}}", error.Message);
        Assert.Contains("ancestor", error.Message);
    }

    [Fact]
    public void EmptyExactOrNearestParentDoesNotFallThrough()
    {
        var lookup = new Tree(new Dictionary<string, object[]> { ["0"] = [4d], ["0;2"] = [] });
        foreach (var path in new[] { "0;2", "0;2;5" })
        {
            var result = Run("match_parent(target, rates, (x,y) -> 1 / 0)", Branch(path, 7d), lookup);
            Assert.Empty(Assert.IsType<Tree>(result).Branches[path]);
        }
        var empty = Run("match_parent(target, rates, (x,y) -> 1 / 0)", Branch("0;1"), lookup);
        Assert.Empty(Assert.IsType<Tree>(empty).Branches["0;1"]);
    }

    [Theory]
    [InlineData("longest", 5, 7, 8)]
    [InlineData("shortest", 5, 7)]
    [InlineData("cycle", 5, 7, 7)]
    public void ItemModesOperateWithinTheChosenParent(string mode, params int[] expected)
    {
        var value = Run($"match_parent(target, rates, (u,v) -> u + v, \"{mode}\")",
            Branch("0;2;4", 1d, 2d, 3d), Branch("0;2", 4d, 5d));
        Assert.Equal(expected.Select(i => (double)i), Assert.IsType<Tree>(value).Branches["0;2;4"].Cast<double>());
    }

    [Fact]
    public void RepeatLastRecursesAndStrictErrorsIdentifyBothPaths()
    {
        var a = Branch("0;2;3", new object[] { new object[] { 1d, 2d } });
        var b = Branch("0;2", 5d);
        var value = Run("match_parent(target, rates, (x,y) -> x + y)", a, b);
        Assert.Equal(new object[] { 6d, 7d }, Shapes.ToTree(value).Branches["0;2;3;0"]);
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Run("match_parent(target, rates, (x,y) -> x + y, \"strict\")", Branch("0;2;3", 1d, 2d), b));
        Assert.Contains("{0;2;3}", ex.Message);
        Assert.Contains("{0;2}", ex.Message);
        Assert.Contains("equal list lengths", ex.Message);
    }

    [Fact]
    public void CallbackErrorsKeepTheOffendingToken()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Run("match_parent(target, rates,\n (x,y) -> x / y)", Branch("0;2", 1d), Branch("0", 0d)));
        Assert.Contains("Line 2", error.Message);
        Assert.DoesNotContain("Line 1", error.Message);
        Assert.Contains("{0;2}", error.Message);
    }

    [Fact]
    public void SingleBranchHostInputMapsToZeroOnly()
    {
        Assert.Equal(new object[] { 8d }, Assert.IsType<Tree>(
            Run("match_parent(target, rates, (x,y) -> x * y)", Branch("0;2", 4d), 2d)).Branches["0;2"]);
        Assert.Throws<InvalidOperationException>(() => Run("align_parent(target, rates)", Branch("7;2", 4d), 2d));
    }

    [Fact]
    public void LookupReturnsParentListWithoutPairing()
    {
        var result = Script.Compile("tree([[1,2],[3]]) |> parent_branch([0,4,9])").Run();
        Assert.Equal(new object[] { 1d, 2d }, Assert.IsType<object[]>(result));
    }

    [Theory]
    [InlineData("parent_branch(tree([[1]]), [])", "path")]
    [InlineData("parent_branch(tree([[1]]), [0,-1])", "integer")]
    [InlineData("match_parent([], [], 1)", "match_parent")]
    [InlineData("match_parent([], [], (x,y) -> x, \"unknown\")", "matching mode")]
    public void InvalidArgumentsAreLocated(string source, string expected)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Script.Compile(source).Run());
        Assert.Contains("Line 1", error.Message);
        Assert.Contains(expected, error.Message);
    }
}
