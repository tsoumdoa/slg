using Xunit;

namespace Slg;

public class ListKitTests
{
    private static object Run(string source, params (string Name, object Value)[] inputs) =>
        Script.Compile(source).Run(inputs.ToDictionary(i => i.Name, i => i.Value));
    private static object[] List(string source, params (string Name, object Value)[] inputs) =>
        Assert.IsType<object[]>(Run(source, inputs));

    [Fact]
    public void CombinationsMatchASearchOverAllSubsets()
    {
        for (int n = 1; n <= 9; n++)
            for (int size = 1; size <= n; size++)
            {
                var expected = Enumerable.Range(0, 1 << n).Select(bits => Enumerable.Range(0, n).Where(i => (bits >> i & 1) == 1).ToArray())
                    .Where(row => row.Length == size).Select(row => string.Join(",", row)).Order(StringComparer.Ordinal);
                Assert.Equal(expected, List($"combinations(range({n}), {size})").Select(row => string.Join(",", (object[])row)));
            }
    }

    [Fact]
    public void UnevenRowsReadByColumnLikeANestedLoop()
    {
        var rng = new Rng(4);
        for (int round = 0; round < 50; round++)
        {
            var rows = new object[rng.Next(8)];
            for (int r = 0; r < rows.Length; r++)
                rows[r] = Enumerable.Range(0, rng.Next(7)).Select(c => (object)(r * 10d + c)).ToArray();
            var columns = Enumerable.Range(0, 7)
                .Select(c => rows.Cast<object[]>().Where(row => row.Length > c).Select(row => row[c]).ToArray())
                .Where(column => column.Length > 0).ToArray();
            Assert.Equal(columns, List("transpose(rows)", ("rows", rows)));
            Assert.Equal(columns.SelectMany(column => column), List("weave(rows)", ("rows", rows)));
        }
    }

    [Fact]
    public void SlicesFollowPython()
    {
        // Python: list(range(5))[start:stop]
        for (int start = -7; start <= 7; start++)
            for (int stop = -7; stop <= 7; stop++)
            {
                int from = Math.Clamp(start < 0 ? start + 5 : start, 0, 5), to = Math.Clamp(stop < 0 ? stop + 5 : stop, 0, 5);
                string expected = from < to ? "01234"[from..to] : "";
                Assert.Equal(expected, string.Concat(List($"slice(range(5), {start}, {stop})")));
                Assert.Equal(expected, Run($"slice(\"01234\", {start}, {stop})"));
            }
    }

    [Fact]
    public void RemovingAnInsertedItemRestoresTheList()
    {
        for (int i = -4; i <= 3; i++)
            Assert.Equal([0d, 1d, 2d], List($"range(3) |> insert_at({i}, 9) |> remove_at({i})"));
    }

    [Fact]
    public void RandomPicksAreFairAndRepeatable()
    {
        Assert.Equal(List("shuffle(range(50), 7)"), List("shuffle(range(50), 7)"));
        Assert.NotEqual(List("shuffle(range(50), 7)"), List("shuffle(range(50), 8)"));
        Assert.Equal(List("range(50)"), List("shuffle(range(50), 7) |> sort()"));

        var picked = new int[10];
        var firsts = new int[4];
        for (int seed = 0; seed < 4000; seed++)
        {
            var sample = List($"sample(range(10), 3, {seed})");
            Assert.Equal(3, sample.Length);
            Assert.Equal(sample.Order(), sample);
            foreach (double n in sample) picked[(int)n]++;
            firsts[(int)(double)List($"shuffle(range(4), {seed})")[0]]++;
        }
        Assert.All(picked, n => Assert.InRange(n, 1050, 1350));
        Assert.All(firsts, n => Assert.InRange(n, 880, 1120));
    }

    [Fact]
    public void SortingByAListOfKeysMatchesStableSortsFromTheLastKey()
    {
        var rng = new Rng(1);
        var rows = Enumerable.Range(0, 2000).Select(i => (object)new object[] { (double)rng.Next(8), ((char)('a' + rng.Next(5))).ToString(), (double)i }).ToArray();
        static object Part(object row, int i) => ((object[])row)[i];
        var expected = rows.OrderBy(r => (double)Part(r, 0)).ThenBy(r => (string)Part(r, 1), StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, List("sort_by(rows, r -> [at(r, 0), at(r, 1)])", ("rows", rows)));
        Assert.Equal(rows.OrderBy(r => (double)Part(r, 0)), List("sort_by(rows, r -> at(r, 0))", ("rows", rows)));
        Assert.Equal(rows.OrderBy(r => (string)Part(r, 1), StringComparer.Ordinal), List("sort_by(rows, r -> at(r, 1))", ("rows", rows)));
    }

    [Fact]
    public void StatisticsMatchTheirDefinitions()
    {
        var rng = new Rng(9);
        var items = Enumerable.Range(0, 501).Select(_ => (object)rng.Next(-3, 12)).ToArray();
        var sorted = items.Cast<double>().Order().ToArray();
        double mean = sorted.Average();
        Assert.Equal(sorted[250], Run("median(items)", ("items", items)));
        Assert.Equal(sorted[125], (double)Run("percentile(items, 0.25)", ("items", items)), 12);
        Assert.Equal(Math.Sqrt(sorted.Average(n => (n - mean) * (n - mean))), (double)Run("deviation(items)", ("items", items)), 12);
        Assert.Equal(sorted.Sum(), (double)Run("last(running_sum(items))", ("items", items)), 9);

        double low = sorted[0], width = (sorted[^1] - low) / 7;
        var bins = Enumerable.Range(0, 7).Select(i => (object)(double)sorted.Count(n => n >= low + i * width && (i == 6 || n < low + (i + 1) * width)));
        Assert.Equal(bins, List("histogram(items, 7)", ("items", items)));
    }

    [Fact]
    public void RewritingMatchesReplacingOneCharacterAtATime()
    {
        string expected = "X";
        for (int i = 0; i < 6; i++)
            expected = string.Concat(expected.Select(c => c switch { 'X' => "F+[[X]-X]-F[-FX]+X", 'F' => "FF", _ => c.ToString() }));
        Assert.Equal(expected, Run("rewrite(\"X\", [[\"X\", \"F+[[X]-X]-F[-FX]+X\"], [\"F\", \"FF\"]], 6)"));
    }

    [Fact]
    public void ArgumentsAreNeverChanged()
    {
        var items = new object[] { 3d, 1d, 2d };
        foreach (string call in new[] { "sort(a)", "shuffle(a, 1)", "shift(a, 1)", "replace_at(a, 0, 9)", "insert_at(a, 0, 9)", "remove_at(a, 0)",
            "sort_by(a, n -> n)", "median(a)", "without(a, [1])", "concat(a, a)" })
        {
            Run(call, ("a", items));
            Assert.Equal([3d, 1d, 2d], items);
        }
    }

    [Theory]
    [InlineData("r = slice([1, 2], 1)\nr", "List<Number>")]
    [InlineData("r = slice(\"abc\", 1)\nr", "Text")]
    [InlineData("r = text([1, 2])\nr", "List<Text>")]
    [InlineData("r = join([1, 2], \",\")\nr", "Text")]
    [InlineData("r = split([\"a\"], \",\")\nr", "List<List<Text>>")]
    [InlineData("r = \"abc\".length\nr", "Number")]
    [InlineData("r = [\"abc\"].length\nr", "List<Number>")]
    [InlineData("r = includes([1, 2], [1, 2])\nr", "List<Boolean>")]
    [InlineData("r = transpose([[1, 2], [3]])\nr", "List<List<Number>>")]
    [InlineData("r = weave([[1, 2], [3]])\nr", "List<Number>")]
    [InlineData("r = all_pairs([1], [2])\nr", "List<List<Number>>")]
    [InlineData("r = dispatch([1, 2], [true])\nr", "List<List<Number>>")]
    [InlineData("r = find([origin], p -> p.z > 0)\nr", "Point")]
    [InlineData("r = median(tree([[1, 2], [3]]))\nr", "Tree<Number>")]
    [InlineData("r = iterate([0, 1], 3, p -> [at(p, 1), 2])\nr", "List<List<Number>>")]
    [InlineData("r = fold([1, 2, 3], max)\nr", "Number")]
    [InlineData("r = fold(tree([[1, 2, 3]]), max)\nr", "Tree<Number>")]
    [InlineData("r = scan([1, 2, 3], (a, b) -> a + b)\nr", "List<Number>")]
    [InlineData("r = repeat(5, 3)\nr", "List<Number>")]
    [InlineData("r = repeat([1, 2], 3)\nr", "List<Number>")]
    [InlineData("r = insert_at([1, 2], 0, 3)\nr", "List<Number>")]
    public void HintsFollowTheResult(string source, string type) =>
        Assert.Equal(type, Editing.InferHints(source, null, out _).First(h => h.Name == "r").Type);

    [Fact]
    public void MergedBranchesMatchALookupByPath()
    {
        var rng = new Rng(3);
        for (int round = 0; round < 40; round++)
        {
            Tree Random() => new(Enumerable.Range(0, 12).Where(_ => rng.Next(2) == 0).Select(i => KeyValuePair.Create($"{i % 2};{i}",
                Enumerable.Range(0, rng.Next(4)).Select(_ => (object)rng.Next()).ToArray())));
            Tree a = Random(), b = Random();
            var merged = Assert.IsType<Tree>(Run("merge_branches(a, b)", ("a", a), ("b", b)));
            var expected = new Tree(a.Branches.Keys.Union(b.Branches.Keys).Select(path => KeyValuePair.Create(path,
                (object[])[.. a.Branches.GetValueOrDefault(path) ?? [], .. b.Branches.GetValueOrDefault(path) ?? []])));
            Assert.Equal(expected.Branches, merged.Branches);
            Assert.Equal(expected.IsFlat, merged.IsFlat);
        }
    }

    [Theory]
    [InlineData("r = flip(tree([[1, 2], [3]]))\nr", "Tree<Number>")]
    [InlineData("r = flip([[1, 2], [3]])\nr", "Tree<Number>")]
    [InlineData("r = flip(zip(tree([1, 2]), [3, 4]))\nr", "Tree<List<Number>>")]
    [InlineData("r = merge_branches(tree([1]), tree([2]))\nr", "Tree<Number>")]
    [InlineData("r = merge_branches(tree([1]), tree([\"a\"]))\nr", "Tree")]
    public void TreeResultsKeepTheirItems(string source, string type) =>
        Assert.Equal(type, Editing.InferHints(source, null, out _).First(h => h.Name == "r").Type);

    [Fact]
    public void ListsOfDifferentTypesHaveNoCommonItemType() =>
        Assert.Empty(Editing.InferOutputs("all_pairs([1], [\"a\"])"));

    [Fact]
    public void AFunctionWithoutASeedIsNotASocket() => Assert.Empty(Script.Compile("fold([1, 2], max)").InputNames());

    [Fact]
    public void TheEditorOffersTextMembersAndTheShortFold()
    {
        Assert.Contains("length → Number", Editing.Complete("\"abc\"."));
        Assert.Contains(Editing.Complete("5 |> rep"), item => item.StartsWith("repeat("));
        Assert.Contains("fold(function) → Item", Editing.Complete("[1, 2] |> fol"));
        Assert.Contains("x → Number", Editing.Complete("[origin] |> fold((a, b) -> a."));
    }
}
