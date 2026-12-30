using Xunit;

namespace Slg;

public class TreePerformanceContractTests
{
    private static Tree MakeTree(params (string Path, object[] Items)[] branches) =>
        new(branches.Select(b => KeyValuePair.Create(b.Path, b.Items)));

    [Fact]
    public void SharedImmutablePathsAcrossTransformations()
    {
        var tree = MakeTree(("0;2", [1d, 2d]), ("0;10", [3d]), ("1;0", []));

        var mapped = tree.MapBranches((_, items) => items);
        Assert.Same(tree.Paths, mapped.Paths);

        var liftedUnary = Assert.IsType<Tree>(Shapes.Lift(r => -(double)r[0], [tree]));
        Assert.Same(tree.Paths, liftedUnary.Paths);

        var liftedBinary = Assert.IsType<Tree>(Shapes.Lift(r => (double)r[0] + (double)r[1], [tree, 5d]));
        Assert.Same(tree.Paths, liftedBinary.Paths);

        var liftedTwoTrees = Assert.IsType<Tree>(Shapes.Lift(r => (double)r[0] + (double)r[1], [tree, liftedBinary]));
        Assert.Same(tree.Paths, liftedTwoTrees.Paths);

        var liftedThree = Assert.IsType<Tree>(Shapes.Lift(r => (double)r[0] + (double)r[1] + (double)r[2], [tree, liftedBinary, 1d]));
        Assert.Same(tree.Paths, liftedThree.Paths);

        var inputs = new Dictionary<string, object> { ["a"] = tree, ["b"] = liftedBinary };
        var zipped = Assert.IsType<Tree>(Script.Compile("zip(a, b)").Run(inputs));
        Assert.Same(tree.Paths, zipped.Paths);

        var concatenated = Assert.IsType<Tree>(Script.Compile("concat(a, [9])").Run(inputs));
        Assert.Same(tree.Paths, concatenated.Paths);

        var mappedIndex = Assert.IsType<Tree>(Script.Compile("map_index(a, (v, i) -> v + i)").Run(inputs));
        Assert.Same(tree.Paths, mappedIndex.Paths);

        var filteredAll = Assert.IsType<Tree>(Script.Compile("filter_branches(a, (items, p) -> true)").Run(inputs));
        Assert.Same(tree.Paths, filteredAll.Paths);

        var simplifiedNoOp = Assert.IsType<Tree>(Script.Compile("simplify(a)").Run(inputs));
        Assert.Same(tree.Paths, simplifiedNoOp.Paths);

        var lookup = MakeTree(("0", [10d]), ("1", [20d]));
        var aligned = Assert.IsType<Tree>(Script.Compile("align_parent(a, lookup)")
            .Run(new Dictionary<string, object> { ["a"] = tree, ["lookup"] = lookup }));
        Assert.Same(tree.Paths, aligned.Paths);

        var matched = Assert.IsType<Tree>(Script.Compile("match_parent(a, lookup, (x, y) -> x + y)")
            .Run(new Dictionary<string, object> { ["a"] = tree, ["lookup"] = lookup }));
        Assert.Same(tree.Paths, matched.Paths);
    }

    [Fact]
    public void FlatToTreeReusesTreeAndStillChargesBudget()
    {
        var tree = MakeTree(("0;1", [1d, 2d]), ("0;2", [3d]));
        Assert.True(tree.IsFlat);
        Assert.Same(tree, Shapes.ToTree(tree));

        var library = new Dictionary<string, object>
        {
            ["reserve"] = (Native)(args => { ExpansionBudget.Reserve((long)(double)args[0]); return 0d; })
        };
        var inputs = new Dictionary<string, object> { ["t"] = tree };
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("n = reserve(1999999); tree(t)").Run(inputs, library));
        Assert.Contains("Collection expansion budget exceeded", ex.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(64)]
    [InlineData(300)]
    public void LookupWorksAcrossColdBinarySearchAndWarmHashTable(int size)
    {
        var pairs = new List<KeyValuePair<string, object[]>>(size);
        for (int i = 0; i < size; i++)
            pairs.Add(KeyValuePair.Create($"0;{i}", new object[] { (double)i }));
        var tree = new Tree(pairs);

        // Perform enough lookups to traverse both cold binary search and promoted hash table.
        for (int pass = 0; pass < 6; pass++)
        {
            for (int i = 0; i < size; i++)
            {
                string key = $"0;{i}";
                Assert.True(tree.Branches.ContainsKey(key));
                Assert.True(tree.Branches.TryGetValue(key, out var items));
                Assert.Equal((double)i, items[0]);
                Assert.Same(items, tree.Branches[key]);
            }

            foreach (var missing in new[] { "", "00", "0;00", "0;", ";0", "abc", $"0;{size}", "1;0" })
            {
                Assert.False(tree.Branches.ContainsKey(missing));
                Assert.False(tree.Branches.TryGetValue(missing, out _));
                Assert.Throws<KeyNotFoundException>(() => tree.Branches[missing]);
            }
        }

        if (size > 8)
        {
            Assert.True(tree.Paths.HasHashTable);
            var derived = tree.MapBranches((_, items) => items);
            Assert.True(derived.Paths.HasHashTable);
            Assert.Same(tree.Paths, derived.Paths);
        }

        Assert.Throws<ArgumentNullException>(() => tree.Branches.ContainsKey(null!));
        Assert.Throws<ArgumentNullException>(() => tree.Branches.TryGetValue(null!, out _));
        Assert.Equal(size, tree.Branches.Count);
        Assert.Equal(size, tree.Branches.ToList().Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("00")]
    [InlineData("01")]
    [InlineData("0;01")]
    [InlineData("0;")]
    [InlineData(";0")]
    [InlineData("0;;1")]
    [InlineData("2147483648")]
    [InlineData("99999999999")]
    [InlineData("a")]
    [InlineData("0;a")]
    [InlineData("1.0")]
    public void TreeRejectsInvalidCanonicalPaths(string badPath)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new Tree([KeyValuePair.Create(badPath, Array.Empty<object>())]));
        Assert.Contains($"Invalid branch path {{{badPath}}}", ex.Message);
    }

    [Fact]
    public void TreeAcceptsIntMaxAndOrdersUnsortedAndRejectsDuplicates()
    {
        var valid = MakeTree(("0;2147483647", [1d]), ("0;10", [2d]), ("0;2", [3d]), ("0", [4d]));
        Assert.Equal(["0", "0;2", "0;10", "0;2147483647"], valid.Branches.Keys);

        var dupOrdered = Assert.Throws<InvalidOperationException>(() =>
            MakeTree(("0;1", [1d]), ("0;1", [2d])));
        Assert.Contains("Duplicate branch path {0;1}", dupOrdered.Message);

        var dupUnsorted = Assert.Throws<InvalidOperationException>(() =>
            MakeTree(("0;10", [1d]), ("0;2", [2d]), ("0;10", [3d])));
        Assert.Contains("Duplicate branch path {0;10}", dupUnsorted.Message);
    }

    [Fact]
    public void PathMismatchErrorsPreserveExactFirstMissingBranchOrder()
    {
        // a has 0;5 missing from b, and b has 0;1 missing from a.
        // a's missing key (0;5) must be reported before b's missing key (0;1).
        var a = MakeTree(("0;2", [1d]), ("0;5", [2d]));
        var b = MakeTree(("0;1", [3d]), ("0;2", [4d]));

        var liftErr = Assert.Throws<InvalidOperationException>(() => Shapes.RequireSamePaths(a, b));
        Assert.Contains("{0;5}", liftErr.Message);

        var combineErr = Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("zip(a, b)").Run(new Dictionary<string, object> { ["a"] = a, ["b"] = b }));
        Assert.Contains("Missing right branch {0;5}", combineErr.Message);

        // When all of a is in b, report first key in b missing from a.
        var subset = MakeTree(("0;2", [1d]));
        var liftErr2 = Assert.Throws<InvalidOperationException>(() => Shapes.RequireSamePaths(subset, b));
        Assert.Contains("{0;1}", liftErr2.Message);

        var combineErr2 = Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("concat(a, b)").Run(new Dictionary<string, object> { ["a"] = subset, ["b"] = b }));
        Assert.Contains("Missing left branch {0;1}", combineErr2.Message);
    }

    [Fact]
    public void ParentMatchingStrategiesAgreeAcrossSizesAndDeepPaths()
    {
        // Empty target with empty lookup succeeds.
        var empty = new Tree([]);
        var emptyAligned = Assert.IsType<Tree>(Script.Compile("align_parent(t, l)")
            .Run(new Dictionary<string, object> { ["t"] = empty, ["l"] = empty }));
        Assert.Empty(emptyAligned.Branches);

        // Non-empty target with empty lookup fails on first target path.
        var nonEmpty = MakeTree(("0;1", [1d]), ("0;2", [2d]));
        var emptyLookupErr = Assert.Throws<InvalidOperationException>(() =>
            Script.Compile("align_parent(t, l)").Run(new Dictionary<string, object> { ["t"] = nonEmpty, ["l"] = empty }));
        Assert.Contains("{0;1}", emptyLookupErr.Message);

        // Same TreePaths exact fast path.
        var same = Assert.IsType<Tree>(Script.Compile("match_parent(t, t, (a, b) -> a + b)")
            .Run(new Dictionary<string, object> { ["t"] = nonEmpty }));
        Assert.Equal(new object[] { 2d }, same.Branches["0;1"]);
        Assert.Equal(new object[] { 4d }, same.Branches["0;2"]);

        // Tiny target against huge lookup (indexed span hash path, both cold and warm).
        var hugeLookup = new Tree(Enumerable.Range(0, 500)
            .Select(i => KeyValuePair.Create($"0;{i}", new object[] { (double)(i * 10) })));
        var tinyTarget = MakeTree(("0;7;3;1", [1d]), ("0;499;2", [2d]));
        for (int pass = 0; pass < 3; pass++)
        {
            var matched = Assert.IsType<Tree>(Script.Compile("match_parent(t, l, (a, b) -> a + b)")
                .Run(new Dictionary<string, object> { ["t"] = tinyTarget, ["l"] = hugeLookup }));
            Assert.Equal(new object[] { 71d }, matched.Branches["0;7;3;1"]);
            Assert.Equal(new object[] { 4992d }, matched.Branches["0;499;2"]);
        }

        // Large target against moderate lookup (monotonic stack path) including partial-component traps.
        var lookupTraps = MakeTree(("0", [1d]), ("0;2", [20d]), ("0;2;7", [700d]), ("0;20", [2000d]));
        var targetTraps = MakeTree(
            ("0;1;1", [1d]),
            ("0;2", [2d]),
            ("0;2;7", [3d]),
            ("0;2;7;9", [4d]),
            ("0;2;10", [5d]),
            ("0;20;0", [6d]),
            ("0;200;0", [7d]));
        var trapAligned = Assert.IsType<Tree>(Script.Compile("match_parent(t, l, (a, b) -> a + b)")
            .Run(new Dictionary<string, object> { ["t"] = targetTraps, ["l"] = lookupTraps }));
        Assert.Equal(new object[] { 2d }, trapAligned.Branches["0;1;1"]);
        Assert.Equal(new object[] { 22d }, trapAligned.Branches["0;2"]);
        Assert.Equal(new object[] { 703d }, trapAligned.Branches["0;2;7"]);
        Assert.Equal(new object[] { 704d }, trapAligned.Branches["0;2;7;9"]);
        Assert.Equal(new object[] { 25d }, trapAligned.Branches["0;2;10"]);
        Assert.Equal(new object[] { 2006d }, trapAligned.Branches["0;20;0"]);
        Assert.Equal(new object[] { 8d }, trapAligned.Branches["0;200;0"]);
    }

    [Fact]
    public void DeepPathsExceedingStackBuffersWorkInLookupAndParentMatching()
    {
        // Build a chain of 75 nested components (> 64 monotonic stack buffer and > 128 chars).
        var components = Enumerable.Range(0, 75).Select(i => (object)(double)(100 + i)).ToArray();
        string fullPath = string.Join(";", Enumerable.Range(0, 75).Select(i => (100 + i).ToString()));
        string parentPath = string.Join(";", Enumerable.Range(0, 70).Select(i => (100 + i).ToString()));
        Assert.True(fullPath.Length > 128);

        var lookupChain = Enumerable.Range(1, 70)
            .Select(depth => KeyValuePair.Create(
                string.Join(";", Enumerable.Range(0, depth).Select(i => (100 + i).ToString())),
                new object[] { (double)depth }))
            .ToList();
        var lookup = new Tree(lookupChain);
        var target = MakeTree((fullPath, [5d]));

        var inputs = new Dictionary<string, object>
        {
            ["lookup"] = lookup,
            ["target"] = target,
            ["fullPath"] = components,
            ["parentPath"] = components[..70]
        };

        Assert.Equal(new object[] { 70d }, Assert.IsType<object[]>(Script.Compile("branch(lookup, parentPath)").Run(inputs)));
        Assert.Equal(70d, Script.Compile("item_at(lookup, parentPath, 0)").Run(inputs));
        Assert.Equal(new object[] { 70d }, Assert.IsType<object[]>(Script.Compile("parent_branch(lookup, fullPath)").Run(inputs)));
        var matched = Assert.IsType<Tree>(Script.Compile("match_parent(target, lookup, (a, b) -> a + b)").Run(inputs));
        Assert.Equal(new object[] { 75d }, matched.Branches[fullPath]);
    }

    [Fact]
    public void SimplifyAndFilterBranchesHandleEdgeCases()
    {
        var tree = MakeTree(("2;3;4", [1d]), ("2;10;4", [2d]), ("2;30;4", [3d]));
        var simplified = Assert.IsType<Tree>(Script.Compile("simplify(t)")
            .Run(new Dictionary<string, object> { ["t"] = tree }));
        Assert.Equal(["3;4", "10;4", "30;4"], simplified.Branches.Keys);

        var largeComponents = MakeTree(("0;300;1000", [1d]), ("0;300;2000", [2d]));
        var addrResult = Assert.IsType<object[]>(Script.Compile("paths(t)")
            .Run(new Dictionary<string, object> { ["t"] = largeComponents }));
        Assert.Equal(new object[] { 0d, 300d, 1000d }, Assert.IsType<object[]>(addrResult[0]));
        Assert.Equal(new object[] { 0d, 300d, 2000d }, Assert.IsType<object[]>(addrResult[1]));

        var filteredNone = Assert.IsType<Tree>(Script.Compile("filter_branches(t, (b, p) -> false)")
            .Run(new Dictionary<string, object> { ["t"] = tree }));
        Assert.Empty(filteredNone.Branches);

        var filteredMid = Assert.IsType<Tree>(Script.Compile("filter_branches(t, (b, p) -> at(p, 1) == 10)")
            .Run(new Dictionary<string, object> { ["t"] = tree }));
        Assert.Equal(["2;10;4"], filteredMid.Branches.Keys);
    }

    [Fact]
    public void CallbackArgumentEscapeSemanticsArePreservedEverywhere()
    {
        // 1-arg lift
        var unary = Assert.IsType<object[]>(Shapes.Lift(row => row, [new object[] { 1d, 2d, 3d }]));
        Assert.Equal(new object[] { 1d }, Assert.IsType<object[]>(unary[0]));
        Assert.Equal(new object[] { 2d }, Assert.IsType<object[]>(unary[1]));
        Assert.Equal(new object[] { 3d }, Assert.IsType<object[]>(unary[2]));
        Assert.NotSame(unary[0], unary[1]);

        // 2-arg lift: list + scalar, scalar + list, list + list (longest, shortest, cycle)
        var listScalar = Assert.IsType<object[]>(Shapes.Lift(row => row, [new object[] { 1d, 2d }, 9d]));
        Assert.Equal(new object[] { 1d, 9d }, Assert.IsType<object[]>(listScalar[0]));
        Assert.Equal(new object[] { 2d, 9d }, Assert.IsType<object[]>(listScalar[1]));

        var scalarList = Assert.IsType<object[]>(Shapes.Lift(row => row, [9d, new object[] { 1d, 2d }]));
        Assert.Equal(new object[] { 9d, 1d }, Assert.IsType<object[]>(scalarList[0]));
        Assert.Equal(new object[] { 9d, 2d }, Assert.IsType<object[]>(scalarList[1]));

        var cycle = Assert.IsType<object[]>(Shapes.Lift(row => row, [new object[] { 1d, 2d, 3d }, new object[] { 10d, 20d }], "cycle"));
        Assert.Equal(new object[] { 1d, 10d }, Assert.IsType<object[]>(cycle[0]));
        Assert.Equal(new object[] { 2d, 20d }, Assert.IsType<object[]>(cycle[1]));
        Assert.Equal(new object[] { 3d, 10d }, Assert.IsType<object[]>(cycle[2]));

        // 3-arg lift
        var three = Assert.IsType<object[]>(Shapes.Lift(row => row, [new object[] { 1d, 2d }, new object[] { 10d }, 100d]));
        Assert.Equal(new object[] { 1d, 10d, 100d }, Assert.IsType<object[]>(three[0]));
        Assert.Equal(new object[] { 2d, 10d, 100d }, Assert.IsType<object[]>(three[1]));

        // TreeAccess callbacks capturing their argument array
        var lib = new Dictionary<string, object> { ["capture"] = (Raw)(args => args) };
        var mappedIdx = Assert.IsType<object[]>(Script.Compile("map_index([10, 20], capture)").Run(library: lib));
        Assert.Equal(new object[] { 10d, 0d }, Assert.IsType<object[]>(mappedIdx[0]));
        Assert.Equal(new object[] { 20d, 1d }, Assert.IsType<object[]>(mappedIdx[1]));
        Assert.NotSame(mappedIdx[0], mappedIdx[1]);
    }
}
