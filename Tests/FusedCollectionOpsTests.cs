using Xunit;

namespace Slg;

public class FusedCollectionOpsTests
{
    private static readonly Dictionary<string, object> TestLibrary = new()
    {
        ["reserve"] = (Native)(args =>
        {
            ExpansionBudget.Reserve((long)(double)args[0]);
            return 0d;
        }),
        ["nan"] = (Native)(_ => double.NaN),
        ["inf"] = (Native)(_ => double.PositiveInfinity),
    };

    private static object Run(string source, IReadOnlyDictionary<string, object>? inputs = null,
        IReadOnlyDictionary<string, object>? library = null, string? module = null) =>
        Script.Compile(source, module).Run(inputs, library);

    private static object[] List(string source, IReadOnlyDictionary<string, object>? inputs = null,
        IReadOnlyDictionary<string, object>? library = null) =>
        Assert.IsType<object[]>(Run(source, inputs, library));

    [Fact]
    public void MinByAndMaxBySelectByNumericAndTextKeysWithFirstTieWinning()
    {
        // Numeric keys, including negatives, floats, and first-tie-wins behavior
        Assert.Equal(-1d, Run("min_by([-5, 2, -1, 1], abs)"));
        Assert.Equal(-5d, Run("max_by([-5, 2, 5, -1], abs)"));
        Assert.Equal(new object[] { 10d, 1d }, List("min_by([[10, 1], [20, 1], [30, 2]], row -> last(row))"));
        Assert.Equal(new object[] { 10d, 2d }, List("max_by([[10, 2], [20, 1], [30, 2]], row -> last(row))"));
        Assert.Equal(new object[] { 4d }, List("[[1, 2, 3], [4], [5, 6]] |> min_by(len)"));
        Assert.Equal(new object[] { 1d, 2d, 3d }, List("[[1, 2, 3], [4], [5, 6]] |> max_by(len)"));

        // Ordinal text keys and first-tie-wins
        Assert.Equal("Alpha", Run("""min_by(["beta", "Alpha", "gamma"], s -> s)"""));
        Assert.Equal("gamma", Run("""max_by(["beta", "Alpha", "gamma"], s -> s)"""));
        Assert.Equal("a", Run("""min_by(["B", "a", "A"], lower)"""));
        Assert.Equal("B", Run("""max_by(["B", "a", "b"], lower)"""));

        // Single element and bare scalar still execute and return the item
        Assert.Equal(7d, Run("min_by(7, n -> n * 2)"));
        Assert.Equal(7d, Run("max_by(7, n -> n * 2)"));
        Assert.Equal(7d, Run("min_by([7], n -> n * 2)"));
        Assert.Equal(7d, Run("max_by([7], n -> n * 2)"));

        // Empty list returns [] matching min/max/first/last
        Assert.Empty(List("min_by([], n -> n)"));
        Assert.Empty(List("max_by([], n -> n)"));
    }

    [Fact]
    public void MinByAndMaxBySupportOverloadsAndModuleClosures()
    {
        const string module = "_bias = 10\nscore = n -> abs(n - _bias)";
        Assert.Equal(9d, Run("[2, 9, 11, 15] |> min_by(score)", module: module));
        Assert.Equal(2d, Run("[2, 9, 11, 15] |> max_by(score)", module: module));

        const string overloaded = """
            weight = overload((n: Number) -> abs(n), (s: Text) -> 100)
            [3, "x", -2] |> min_by(weight)
            """;
        Assert.Equal(-2d, Run(overloaded));
    }

    [Fact]
    public void SumByFusesMapAndSumAcrossScalarsListsAndEmpty()
    {
        Assert.Equal(0d, Run("sum_by([], n -> n * 2)"));
        Assert.Equal(15d, Run("sum_by(5, n -> n * 3)"));
        Assert.Equal(14d, Run("[1, 2, 3] |> sum_by(n -> n * n)"));
        Assert.Equal(9d, Run("[-3, 2, -4] |> sum_by(abs)"));
        Assert.Equal(5d, Run("[[1, 2], [], [3, 4, 5]] |> sum_by(len)"));
        Assert.Equal(Run("range(50) |> map(n -> n * 3 - 1) |> sum()"),
            Run("range(50) |> sum_by(n -> n * 3 - 1)"));
    }

    [Fact]
    public void TabulateGeneratesIndexedItemsAndMatchesRangeMap()
    {
        Assert.Equal(new object[] { 0d, 1d, 4d, 9d }, List("tabulate(4, i -> i * i)"));
        Assert.Equal(new object[] { 0d, 10d, 20d }, List("3 |> tabulate((i, step = 10) -> i * step)"));
        Assert.Equal(new object[] { 0d, 1d, 2d }, List("tabulate(3, abs)"));
        Assert.Empty(List("tabulate(0, i -> 1 / i)"));
        Assert.Equal(List("range(25) |> map(i -> i * 2 + 1)"), List("tabulate(25, i -> i * 2 + 1)"));

        // Lifted list of counts matches range([2, 0, 3])
        var lifted = List("tabulate([2, 0, 3], i -> i + 1)");
        Assert.Equal(3, lifted.Length);
        Assert.Equal(new object[] { 1d, 2d }, Assert.IsType<object[]>(lifted[0]));
        Assert.Empty(Assert.IsType<object[]>(lifted[1]));
        Assert.Equal(new object[] { 1d, 2d, 3d }, Assert.IsType<object[]>(lifted[2]));
        Assert.Empty(List("tabulate([], i -> i)"));
    }

    [Fact]
    public void GridGenerates2DRowsAndHandlesZeroDimensionsAndLifting()
    {
        var matrix = List("grid(2, 3, (i, j) -> i * 10 + j)");
        Assert.Equal(2, matrix.Length);
        Assert.Equal(new object[] { 0d, 1d, 2d }, Assert.IsType<object[]>(matrix[0]));
        Assert.Equal(new object[] { 10d, 11d, 12d }, Assert.IsType<object[]>(matrix[1]));

        // Single row, single col, binary built-in, and piped first argument
        Assert.Equal(new object[] { 0d, 1d, 2d }, Assert.IsType<object[]>(List("grid(1, 3, (i, j) -> j)")[0]));
        Assert.Equal(new object[] { 0d, 1d, 2d }, Assert.IsType<object[]>(List("2 |> grid(3, max)")[0]));
        Assert.Equal(new object[] { 1d, 1d, 2d }, Assert.IsType<object[]>(List("2 |> grid(3, max)")[1]));

        // Zero dimensions never invoke the callback
        Assert.Empty(List("grid(0, 3, (i, j) -> 1 / 0)"));
        Assert.Empty(List("grid(0, 0, (i, j) -> 1 / 0)"));
        var emptyRows = List("grid(3, 0, (i, j) -> 1 / 0)");
        Assert.Equal(3, emptyRows.Length);
        Assert.All(emptyRows, row => Assert.Empty(Assert.IsType<object[]>(row)));

        // Tree materialization preserves empty rows as empty branches
        var asTree = Shapes.ToTree(emptyRows);
        Assert.Equal(["0", "1", "2"], asTree.Branches.Keys);
        Assert.All(asTree.Branches.Values, Assert.Empty);

        // Equivalent to nested range |> map
        var unfused = List("range(4) |> map(i -> range(3) |> map(j -> i * 100 + j))");
        var fused = List("grid(4, 3, (i, j) -> i * 100 + j)");
        Assert.Equal(unfused.Length, fused.Length);
        for (int i = 0; i < unfused.Length; i++)
            Assert.Equal((object[])unfused[i], (object[])fused[i]);

        // List lifting
        var lifted = List("grid([1, 2], [2, 1], (i, j) -> i * 10 + j)");
        Assert.Equal(2, lifted.Length);
        Assert.Single(Assert.IsType<object[]>(lifted[0]));
        Assert.Equal(2, Assert.IsType<object[]>(lifted[1]).Length);
        Assert.Empty(List("grid([], 3, (i, j) -> i + j)"));
    }

    [Fact]
    public void FilterMapFusesFilterAndMapAndShortCircuitsTransform()
    {
        Assert.Equal(new object[] { 20d, 40d },
            List("[1, 2, 3, 4] |> filter_map(n -> n % 2 == 0, n -> n * 10)"));
        // Transform must never run on filtered-out items (0 would divide by zero)
        Assert.Equal(new object[] { 5d, 2.5d },
            List("[0, 2, 0, 4] |> filter_map(n -> n != 0, n -> 10 / n)"));
        // Scalar and empty inputs match filter |> map
        Assert.Equal(new object[] { 10d }, List("filter_map(5, n -> n > 0, n -> n * 2)"));
        Assert.Empty(List("filter_map(-1, n -> n > 0, n -> 1 / 0)"));
        Assert.Empty(List("filter_map([], n -> true, n -> n)"));
        Assert.Equal(
            List("range(40) |> filter(n -> n % 3 == 0) |> map(n -> n * n + 1)"),
            List("range(40) |> filter_map(n -> n % 3 == 0, n -> n * n + 1)"));
    }

    [Fact]
    public void TreeOperationsPreservePathsEmptyBranchesAndImmutability()
    {
        const string setup = "t = with_paths([[0, 10], [0, 2], [0, 5]], [[7], [3, -1, 2], []]); ";

        var mins = Assert.IsType<Tree>(Run(setup + "t |> min_by(n -> n * n)"));
        Assert.Equal(["0;2", "0;5", "0;10"], mins.Branches.Keys);
        Assert.Equal(new object[] { -1d }, mins.Branches["0;2"]);
        Assert.Empty(mins.Branches["0;5"]);
        Assert.Equal(new object[] { 7d }, mins.Branches["0;10"]);

        var maxs = Assert.IsType<Tree>(Run(setup + "t |> max_by(n -> n * n)"));
        Assert.Equal(["0;2", "0;5", "0;10"], maxs.Branches.Keys);
        Assert.Equal(new object[] { 3d }, maxs.Branches["0;2"]);
        Assert.Empty(maxs.Branches["0;5"]);
        Assert.Equal(new object[] { 7d }, maxs.Branches["0;10"]);

        var sums = Assert.IsType<Tree>(Run(setup + "t |> sum_by(abs)"));
        Assert.Equal(["0;2", "0;5", "0;10"], sums.Branches.Keys);
        Assert.Equal(new object[] { 6d }, sums.Branches["0;2"]);
        Assert.Equal(new object[] { 0d }, sums.Branches["0;5"]);
        Assert.Equal(new object[] { 7d }, sums.Branches["0;10"]);

        var fm = Assert.IsType<Tree>(Run(setup + "t |> filter_map(n -> n > 1, n -> n * 10)"));
        Assert.Equal(["0;2", "0;5", "0;10"], fm.Branches.Keys);
        Assert.Equal(new object[] { 30d, 20d }, fm.Branches["0;2"]);
        Assert.Empty(fm.Branches["0;5"]);
        Assert.Equal(new object[] { 70d }, fm.Branches["0;10"]);

        // Tree branch containing list items matches sort_by |> first
        var treeOfLists = new Tree(new Dictionary<string, object[]>
        {
            ["0;2"] = [new object[] { 1d, 2d }, new object[] { 3d }],
            ["0;5"] = []
        });
        var inputs = new Dictionary<string, object> { ["t"] = treeOfLists };
        var byMin = Assert.IsType<Tree>(Run("t |> min_by(len)", inputs));
        var bySort = Assert.IsType<Tree>(Run("t |> sort_by(len) |> first()", inputs));
        Assert.Equal(bySort.Branches["0;2"], byMin.Branches["0;2"]);
        Assert.Empty(byMin.Branches["0;5"]);

        // Empty trees (0 branches)
        Assert.Empty(Assert.IsType<Tree>(Run("with_paths([], []) |> min_by(x -> x)")).Branches);
        Assert.Empty(Assert.IsType<Tree>(Run("with_paths([], []) |> max_by(x -> x)")).Branches);
        Assert.Empty(Assert.IsType<Tree>(Run("with_paths([], []) |> sum_by(x -> x)")).Branches);
        Assert.Empty(Assert.IsType<Tree>(Run("with_paths([], []) |> filter_map(x -> true, x -> x)")).Branches);
        Assert.Empty(Assert.IsType<Tree>(Run("with_paths([], []) |> tabulate(i -> i)")).Branches);
        Assert.Empty(Assert.IsType<Tree>(Run("grid(with_paths([], []), 2, (i, j) -> i + j)")).Branches);
    }

    [Fact]
    public void TabulateAndGridLiftAcrossTreesAndReportPathMismatches()
    {
        var counts = new Tree(new Dictionary<string, object[]>
        {
            ["0;2"] = [2d],
            ["0;5"] = []
        });
        var cols = new Tree(new Dictionary<string, object[]>
        {
            ["0;2"] = [3d],
            ["0;5"] = [1d]
        });
        var mismatched = new Tree(new Dictionary<string, object[]> { ["0;9"] = [1d] });

        var tab = Assert.IsType<Tree>(Run("tabulate(a, i -> i * 10)", new Dictionary<string, object> { ["a"] = counts }));
        Assert.Equal(["0;2", "0;5"], tab.Branches.Keys);
        Assert.Equal(new object[] { 0d, 10d }, Assert.IsType<object[]>(Assert.Single(tab.Branches["0;2"])));
        Assert.Empty(tab.Branches["0;5"]);

        var gr = Assert.IsType<Tree>(Run("grid(a, b, (i, j) -> i * 10 + j)",
            new Dictionary<string, object> { ["a"] = counts, ["b"] = cols }));
        Assert.Equal(["0;2", "0;5"], gr.Branches.Keys);
        var cell = Assert.IsType<object[]>(Assert.Single(gr.Branches["0;2"]));
        Assert.Equal(2, cell.Length);
        Assert.Equal(new object[] { 0d, 1d, 2d }, Assert.IsType<object[]>(cell[0]));
        Assert.Equal(new object[] { 10d, 11d, 12d }, Assert.IsType<object[]>(cell[1]));
        Assert.Empty(gr.Branches["0;5"]);

        var mismatch = Assert.Throws<InvalidOperationException>(() =>
            Run("grid(a, b, (i, j) -> i + j)", new Dictionary<string, object> { ["a"] = counts, ["b"] = mismatched }));
        Assert.Contains("path mismatch", mismatch.Message);
    }

    [Theory]
    [InlineData("tabulate(3, i -> i)")]
    [InlineData("grid(2, 2, (i, j) -> i + j)")]
    [InlineData("grid(3, 0, (i, j) -> i + j)")]
    [InlineData("filter_map([1, 2, 3], n -> true, n -> n)")]
    public void ExpansionBudgetAppliesAndResetsAfterErrors(string expression)
    {
        var script = Script.Compile("start = reserve(1999998)\n" + expression);
        var error = Assert.Throws<InvalidOperationException>(() => script.Run(null, TestLibrary));
        Assert.Contains("Collection expansion budget exceeded", error.Message);
        Assert.Contains("Line 2", error.Message);
        Assert.Equal(0d, Script.Compile("reserve(2000000)").Run(null, TestLibrary));
    }

    [Fact]
    public void BudgetFailuresStopBeforeInvokingCallbacks()
    {
        int calls = 0;
        var library = new Dictionary<string, object>(TestLibrary)
        {
            ["touch1"] = (Native)(_ => (double)++calls),
            ["touch2"] = (Native)(_ => (double)++calls),
            ["pred"] = (Native)(_ => { calls++; return true; })
        };

        Assert.Throws<InvalidOperationException>(() =>
            Run("start = reserve(1999999); tabulate(2, touch1)", library: library));
        Assert.Equal(0, calls);

        Assert.Throws<InvalidOperationException>(() =>
            Run("start = reserve(1999993); grid(2, 3, touch2)", library: library));
        Assert.Equal(0, calls);

        Assert.Throws<InvalidOperationException>(() =>
            Run("grid(1000, 1000, touch2)", library: library));
        Assert.Equal(0, calls);

        Assert.Throws<InvalidOperationException>(() =>
            Run("grid(100000, 100000, touch2)", library: library));
        Assert.Equal(0, calls);

        Assert.Throws<InvalidOperationException>(() =>
            Run("start = reserve(1999999); filter_map([1, 2], pred, touch1)", library: library));
        Assert.Equal(0, calls);

        // Exact fit for grid(2, 3, ...) requires 2 + 6 = 8 slots.
        Assert.Equal(2, List("start = reserve(1999992); grid(2, 3, touch2)", library: library).Length);
        Assert.Equal(6, calls);
    }

    [Fact]
    public void SequenceBudgetIsSharedAcrossTabulateAndGrid()
    {
        // 10 * 100,000 = 1,000,000 succeeds; one more item exceeds the shared sequence budget.
        var error = Assert.Throws<InvalidOperationException>(() => Run("""
            a = tabulate(100000, abs)
            b = tabulate(100000, abs)
            c = tabulate(100000, abs)
            d = tabulate(100000, abs)
            e = tabulate(100000, abs)
            f = tabulate(100000, abs)
            g = tabulate(100000, abs)
            h = tabulate(100000, abs)
            i = tabulate(100000, abs)
            j = tabulate(100000, abs)
            tabulate(1, x -> x)
            """));
        Assert.Contains("Sequence budget exceeded", error.Message);

        var gridError = Assert.Throws<InvalidOperationException>(() => Run("grid(1000, 1000, (i, j) -> 0)"));
        Assert.Contains("Sequence budget exceeded", gridError.Message);
    }

    [Fact]
    public void FusedPrimitivesAvoidIntermediateExpansionCharges()
    {
        // Reserve all but 10 slots out of 2,000,000; 10-item input + reduction succeeds without expanding.
        var items = Enumerable.Range(1, 10).Select(i => (object)(double)i).ToArray();
        var inputs = new Dictionary<string, object> { ["xs"] = items };
        Assert.Equal(55d, Run("start = reserve(2000000); sum_by(xs, n -> n)", inputs, TestLibrary));
        Assert.Equal(1d, Run("start = reserve(2000000); min_by(xs, n -> n)", inputs, TestLibrary));
        Assert.Equal(10d, Run("start = reserve(2000000); max_by(xs, n -> n)", inputs, TestLibrary));
        // tabulate(10, ...) needs only 10 slots (vs 20 for range(10) |> map(...))
        Assert.Equal(10, List("start = reserve(1999990); tabulate(10, i -> i)", inputs, TestLibrary).Length);
        // filter_map on 10 items needs only 10 slots (vs 10 + 10 for filter |> map)
        Assert.Equal(10, List("start = reserve(1999990); filter_map(xs, n -> true, n -> n * 2)", inputs, TestLibrary).Length);
    }

    [Theory]
    [InlineData("min_by([1])", "expects 2 arguments")]
    [InlineData("max_by([1], x -> x, 3)", "expects 2 arguments")]
    [InlineData("sum_by([1])", "expects 2 arguments")]
    [InlineData("tabulate(3)", "expects 2 arguments")]
    [InlineData("grid(2, 3)", "expects 3 arguments")]
    [InlineData("filter_map([1], x -> true)", "expects 3 arguments")]
    [InlineData("[1] |> min_by()", "pipe supplies the first argument")]
    [InlineData("min_by([], 42)", "Expected a function")]
    [InlineData("max_by([], 42)", "Expected a function")]
    [InlineData("sum_by([], 42)", "Expected a function")]
    [InlineData("tabulate(0, 42)", "Expected a function")]
    [InlineData("tabulate([], 42)", "Expected a function")]
    [InlineData("grid(0, 0, 42)", "Expected a function")]
    [InlineData("filter_map([], 42, x -> x)", "Expected a function")]
    [InlineData("filter_map([], x -> true, 42)", "Expected a function")]
    [InlineData("with_paths([], []) |> min_by(42)", "Expected a function")]
    [InlineData("min_by([1], x -> true)", "all Number or all Text")]
    [InlineData("max_by([1], x -> [x])", "all Number or all Text")]
    [InlineData("min_by([1, 2], x -> if(x == 1, \"a\", 2))", "all Number or all Text")]
    [InlineData("max_by([1, 2], x -> if(x == 1, 1, \"b\"))", "all Number or all Text")]
    [InlineData("sum_by([1, \"a\"], x -> x)", "Expected a number")]
    [InlineData("sum_by([1], x -> [x])", "Expected a number")]
    [InlineData("sum_by([1e308, 1e308], x -> x)", "finite real number")]
    [InlineData("tabulate(-1, i -> i)", "integer between 0 and 100000")]
    [InlineData("tabulate(1.5, i -> i)", "integer between 0 and 100000")]
    [InlineData("tabulate(100001, i -> i)", "integer between 0 and 100000")]
    [InlineData("tabulate(\"3\", i -> i)", "Expected a number")]
    [InlineData("grid(0, -1, (i, j) -> 0)", "integer between 0 and 100000")]
    [InlineData("grid(-1, 0, (i, j) -> 0)", "integer between 0 and 100000")]
    [InlineData("grid(2, 1.5, (i, j) -> 0)", "integer between 0 and 100000")]
    [InlineData("grid(100001, 0, (i, j) -> 0)", "integer between 0 and 100000")]
    [InlineData("filter_map([1, 2], x -> x, x -> x)", "boolean predicate")]
    [InlineData("filter_map([1], x -> [true], x -> x)", "boolean predicate")]
    public void InvalidArgumentsReportClearLocatedDiagnostics(string code, string expectedMessage)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Run(code));
        Assert.Contains("Line 1", error.Message);
        Assert.Contains(expectedMessage, error.Message);
    }

    [Theory]
    [InlineData("min_by([1], nan)")]
    [InlineData("min_by([1, 2], x -> if(x == 1, 1, nan(x)))")]
    [InlineData("max_by([1], inf)")]
    [InlineData("sum_by([1], nan)")]
    public void NonFiniteCallbackValuesAreRejected(string code)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Run(code, library: TestLibrary));
        Assert.Contains("Line 1", error.Message);
        Assert.Contains("finite real number", error.Message);
    }

    [Fact]
    public void InnermostCallbackLocationsArePreserved()
    {
        var minErr = Assert.Throws<InvalidOperationException>(() =>
            Run("min_by([0],\n  x -> 1 / x)"));
        Assert.Contains("Division by zero", minErr.Message);
        Assert.Contains("Line 2", minErr.Message);

        var predErr = Assert.Throws<InvalidOperationException>(() =>
            Run("filter_map([0],\n  x -> 1 / x > 0,\n  x -> x)"));
        Assert.Contains("Division by zero", predErr.Message);
        Assert.Contains("Line 2", predErr.Message);

        var mapErr = Assert.Throws<InvalidOperationException>(() =>
            Run("filter_map([0],\n  x -> true,\n  x -> 1 / x)"));
        Assert.Contains("Division by zero", mapErr.Message);
        Assert.Contains("Line 3", mapErr.Message);

        var gridErr = Assert.Throws<InvalidOperationException>(() =>
            Run("grid(2, 2,\n  (i, j) -> 1 / (i + j))"));
        Assert.Contains("Division by zero", gridErr.Message);
        Assert.Contains("Line 2", gridErr.Message);
    }

    [Fact]
    public void BuiltinNamesDoNotCreateInputsAndSupportTypoSuggestionsAndShadowing()
    {
        var script = Script.Compile("""
            a = tabulate(4, i -> i + 1)
            b = grid(2, 2, (i, j) -> i + j)
            c = filter_map(a, n -> n > 1, n -> n * 2)
            out {
              lo: min_by(c, n -> n),
              hi: max_by(c, n -> n),
              total: sum_by(c, n -> n),
              rows: len(b)
            }
            """);
        Assert.Empty(script.InputNames());
        var outputs = script.RunOutputs();
        Assert.Equal(4d, outputs["lo"]);
        Assert.Equal(8d, outputs["hi"]);
        Assert.Equal(18d, outputs["total"]);
        Assert.Equal(2d, outputs["rows"]);

        var typo = Assert.Throws<InvalidOperationException>(() => Run("minby([1], x -> x)"));
        Assert.Contains("Did you mean 'min_by'?", typo.Message);

        // Local shadowing remains legal
        Assert.Equal(99d, Run("sum_by = x -> 99; sum_by(1)"));
    }

    [Fact]
    public void HostCallbacksDoNotObserveAliasedArgumentArraysAndRepeatedRunsResetState()
    {
        var seen = new List<object[]>();
        var library = new Dictionary<string, object>
        {
            ["spy"] = (Native)(args => { seen.Add(args); return (double)args[0]; })
        };
        Assert.Equal(1d, Run("min_by([3, 1, 2], spy)", library: library));
        Assert.Equal(new object[] { 3d, 1d, 2d }, seen.Select(a => a[0]).ToArray());
        seen.Clear();
        Assert.Equal(6d, Run("sum_by([3, 1, 2], spy)", library: library));
        Assert.Equal(new object[] { 3d, 1d, 2d }, seen.Select(a => a[0]).ToArray());

        // Repeated runs of a compiled script with changing inputs have isolated sequence budgets and results.
        var script = Script.Compile("out { t: tabulate(n, i -> i * 2), g: grid(n, 2, (i, j) -> i + j) }");
        var r1 = script.RunOutputs(new Dictionary<string, object> { ["n"] = 2d });
        var r2 = script.RunOutputs(new Dictionary<string, object> { ["n"] = 3d });
        Assert.Equal(new object[] { 0d, 2d }, Assert.IsType<object[]>(r1["t"]));
        Assert.Equal(new object[] { 0d, 2d, 4d }, Assert.IsType<object[]>(r2["t"]));
        Assert.Equal(2, Assert.IsType<object[]>(r1["g"]).Length);
        Assert.Equal(3, Assert.IsType<object[]>(r2["g"]).Length);
    }
}
