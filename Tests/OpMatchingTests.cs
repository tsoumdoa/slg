using System.Reflection;
using Xunit;

namespace Slg;

/// <summary>Which overload runs, and what lists and trees do around it.</summary>
public class OpMatchingTests
{
    private static object Run(string source, params Op[] ops) =>
        Script.Compile(source).Run(library: ops.ToDictionary(op => op.Name, op => (object)op.Bind(new Units(1000))));

    private static string Show(object value) => Idiom.Show(value);

    private static Op Named(params Delegate[] overloads) => new("f", "", "", overloads);

    [Fact]
    public void AnEmptyListLeavesTheChoiceToTheTypesBesideIt()
    {
        // The list on its own suits the second overload better, which cannot take a text.
        var op = Named((string text, string part) => text.Contains(part), (double[] items, double n) => items.Contains(n));
        Assert.Equal("[]", Show(Run("f([], \"a\")", op)));
        Assert.Equal("false", Show(Run("f([], 1)", op)));
        Assert.Equal("[]", Show(Run("f([], true)", Named((string text, string part) => text.Contains(part)))));
    }

    [Fact]
    public void ATreeStaysWholeWithTheListsItHolds()
    {
        var keep = Named((double n, Tree tree) => tree);
        Assert.Equal("{0} [[1, 2]]", Show(Run("f(1, tree([[1, 2], [3]]) |> map_branches((items, path) -> [items]) |> filter_branches((items, path) -> first(path) == 0))", keep)));
    }

    [Theory]
    [InlineData("f([[1, 2], [3, 4]])", "2")]
    [InlineData("f([[[1, 2], [3, 4]], [[5, 6]]])", "[2, 1]")]
    [InlineData("f([[[[1], [2]]], [[[3]], [[4]]]])", "[[2], [1, 1]]")]
    [InlineData("f(tree([[1, 2], [3, 4], [5]]))", "-3")]
    public void AListBecomesATreeOnlyWhenNothingElseWorks(string source, string expected) =>
        Assert.Equal(expected, Show(Run(source, Named((Tree rows) => -rows.Count, (double[][] rows) => rows.Length))));

    [Fact]
    public void AListOrAnItemBecomesATreeForAnOperationOnTreesAlone()
    {
        var count = Named((Tree rows) => rows.Count);
        Assert.Equal("[2, 1]", Show(Run("[f([[1, 2], [3, 4]]), f(7)]", count)));
        Assert.Equal("[2, 1]", Show(Run("f([tree([[1, 2], [3, 4]]), tree([[5]])])", count)));
    }

    [Fact]
    public void AWholeListIsLookedAtOnceHoweverManyItemsMatchAroundIt()
    {
        // Looking at 100,000 numbers again for each of 50,000 items would take many seconds.
        Conversions.Register<Numbers>("Number[]", from: v => v is object[] items ? new Numbers(items.Length) : null, shared: true);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("100000", Show(((object[])Run("f(range(50000), range(100000))", Named((double n, Numbers items) => items.Count)))[^1]));
        Assert.InRange(watch.ElapsedMilliseconds, 0, 3000);
    }

    private sealed record Numbers(int Count);

    // Every overload answers with its own parameters.
    private static readonly Delegate[] Overloads =
    [
        (double a, double b) => "number number",
        (double a, string b) => "number text",
        (string a, double b) => "text number",
        (double[] a, double b) => "numbers number",
        (double a, double[] b) => "number numbers",
        (string[] a, double b) => "texts number",
        (double[] a, double[] b) => "numbers numbers",
        (double[][] a, double b) => "rows number",
        (Tree a, double b) => "tree number",
        (object a, double b) => "item number",
        (object[] a, double b) => "items number",
        (Value a, double b) => "value number",
    ];

    private static readonly string[] Arguments = ["1", "\"a\"", "[1, 2]", "[\"a\", \"b\"]", "[[1, 2], [3]]", "tree([[1, 2], [3]])", "[tree([[1, 2], [3]])]"];

    [Fact]
    public void RuntimeAndEditorChooseTheSameOverload()
    {
        int compared = 0;
        var wrong = new List<string>();
        foreach (var first in Overloads)
            foreach (var second in Overloads.Where(other => other != first))
                foreach (string a in Arguments)
                    foreach (string b in Arguments)
                    {
                        var op = Named(first, second);
                        string source = $"f({a}, {b})";
                        ArgumentKind[] kinds = [ArgumentKind.Of(Run(a)), ArgumentKind.Of(Run(b))];
                        var chosen = OpSignature.Choose(op.Signatures, kinds, out _);
                        if (chosen == null)
                        {
                            Assert.ThrowsAny<InvalidOperationException>(() => Run(source, op));
                            continue;
                        }
                        var expected = chosen == op.Signatures[0] ? first : second;
                        var result = Run(source, op);
                        if (Leaves(result).Any(leaf => !leaf.Equals(expected.DynamicInvoke(new object[2])))) wrong.Add($"{source}: {chosen.Text} gave {Show(result)}");
                        // One list around the result for every level that was matched. A branch of a tree that is
                        // taken apart is always a list.
                        int levels = Enumerable.Range(0, 2).Max(i => !chosen.Parameters[i].IsDeeper(kinds[i]) ? 0 : Math.Max(
                            chosen.Parameters[i].Lift(kinds[i]), !chosen.Parameters[i].IsWhole && (kinds[i].IsTree || kinds[i].Outside > 0) ? kinds[i].Outside + 1 : 0));
                        if (levels != ArgumentKind.Of(result).Rank) wrong.Add($"{source}: {chosen.Text} gave {Show(result)}, not {levels} levels");
                        compared++;
                    }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(60)));
        Assert.InRange(compared, 1000, int.MaxValue);

        static IEnumerable<object> Leaves(object value) => value switch
        {
            object[] items => items.SelectMany(Leaves),
            Tree tree => tree.Branches.Values.SelectMany(Leaves),
            _ => [value]
        };
    }

    [Theory]
    [InlineData("f([1, 2], [10, 20])", "[13, 23]")]
    [InlineData("f(1, \"a\")", "1")]
    public void AnOverloadForOtherTypesDoesNotTakeListsApart(string source, string expected)
    {
        Delegate text = (double n, string s) => n, sum = (double[] items, double n) => items.Sum() + n;
        Assert.Equal(expected, Show(Run(source, Named(text, sum))));
        Assert.Equal(expected, Show(Run(source, Named(sum, text))));
    }

    [Fact]
    public void TheNumberOfValuesInABranchDoesNotChooseTheOverload()
    {
        Delegate each = (double a, double b) => a + b, all = (double[] items, double n) => items.Sum() * n;
        Assert.Equal("{0} [11, 22] {1} [31, 32]", Show(Run("f([1, 2], tree([[10, 20], [30]]))", Named(each, all))));
        Assert.Equal("{0} [30, 60] {1} [90]", Show(Run("f([1, 2], tree([[10, 20], [30]]))", Named(all, each))));
    }

    [Fact]
    public void ATreeIsOnlyTakenWholeByAnOverloadForIt()
    {
        Delegate branch = (Tree tree, int index) => tree.Count + index, sum = (double[] items) => items.Sum();
        Assert.Equal("{0} [3] {1} [3]", Show(Run("f(tree([[1, 2], [3]]))", Named(branch, sum))));
        Assert.Equal("7", Show(Run("f(tree([[1, 2], [3]]), 5)", Named(branch, sum))));
    }

    [Theory]
    [InlineData("min([tree([[2], [3]])], 4)", "[{0} [2] {1} [3]]")]
    [InlineData("min([[5, 1], tree([[2, 7], [3]])], 4)", "[[4, 1], {0} [2, 4] {1} [3]]")]
    [InlineData("max(tree([[2, 9], [3]]), [4, 5])", "{0} [4, 9] {1} [4, 5]")]
    [InlineData("window([tree([[1, 2, 3]])], 2)", "[]")]
    [InlineData("window(tree([[1, 2, 3], [4, 5]]), tree([[2], [1]]))", "{0} [[1, 2], [2, 3]] {1} [[4], [5]]")]
    public void TreesAreMatchedWhereverTheyAre(string source, string expected) => Assert.Equal(expected, Show(Run(source)));

    [Fact]
    public void AnErrorInATreeNamesTheBranch() =>
        Assert.Contains("Branch {1}: size must be at least 1.",
            Assert.Throws<InvalidOperationException>(() => Run("window(tree([[1, 2], [3]]), tree([[2], [0]]))")).Message);

    [Theory]
    [InlineData("iterate([1, 2], 1, s -> reverse(s))", "[[1, 2], [2, 1]]")]
    [InlineData("iterate([1, 2], [0, 1], s -> reverse(s))", "[[[1, 2]], [[1, 2], [2, 1]]]")]
    [InlineData("iterate([], 1, s -> concat(s, [1]))", "[[], [1]]")]
    public void AValueStaysWhole(string source, string expected) => Assert.Equal(expected, Show(Run(source)));

    [Fact]
    public void AnObjectIsOneItemOfAnyType()
    {
        var op = Named((object item) => item is string ? "text" : "other");
        Assert.Equal("[\"text\", [\"other\", \"text\"]]", Show(Run("f([\"a\", [1, \"b\"]])", op)));
        var beside = Named((double[] items, object item) => items.Count(n => Equals(n, item)));
        Assert.Equal("[2, 0]", Show(Run("f([1, 1, 2], [1, 3])", beside)));
    }

    [Theory]
    [InlineData("f([1, \"a\"])", "[1, \"text\"]")]
    [InlineData("f([1, 2])", "3")]
    [InlineData("f(tree([[1, 2], [3, \"a\"]]))", "{0} [3] {1} [3, \"text\"]")]
    [InlineData("f([[1, 2], [3, \"a\"]])", "[3, [3, \"text\"]]")]
    public void AListOfMixedTypesIsMatchedItemByItem(string source, string expected)
    {
        Delegate each = (object item) => item is double ? item : "text", all = (double[] items) => items.Sum();
        Assert.Equal(expected, Show(Run(source, Named(each, all))));
        Assert.Equal(expected, Show(Run(source, Named(all, each))));
    }

    [Fact]
    public void AnOlderFunctionServesTheTypesThatNoOverloadTakes()
    {
        var op = Named((double[] items) => items.Sum());
        var units = new Units(1000);
        object Call(Delegate older, object value) => Callback.Invoke(op.Bind(units, older), [value]);
        Native each = args => "text " + args[0];
        Raw all = args => args[0] is object[] items ? "texts " + items.Length : "text";

        Assert.Equal(3d, Call(each, new object[] { 1d, 2d }));
        Assert.Equal("text a", Call(each, "a"));
        Assert.Equal("[\"text a\", \"text b\"]", Show(Call(each, new object[] { "a", "b" })));
        Assert.Equal(3d, Call(all, new object[] { 1d, 2d }));
        Assert.Equal("text", Call(all, "a"));
        Assert.Equal("texts 2", Call(all, new object[] { "a", "b" }));
    }

    private sealed class Temporary(double value) : IDisposable
    {
        internal static readonly List<Temporary> Made = [];
        internal bool Disposed { get; private set; }
        internal double Value => value;
        public void Dispose() => Disposed = true;
    }

    [Theory]
    [InlineData("f(1, [2, 3])", "numbers", 1)]
    [InlineData("f(1, [2, \"a\"])", "items", 2)]
    [InlineData("f([1, 2])", "list 2", 2)]
    [InlineData("f([[1, 2], [3]])", "rows 2", 3)]
    [InlineData("f([1, 2, \"a\"])", null, 2)]
    [InlineData("f([[1, 2], [3, \"a\"]])", null, 3)]
    [InlineData("f(1, 2, 3)", null, 2)]
    public void WhatAConversionMadeIsDisposedOf(string source, string? expected, int atLeast)
    {
        var op = Named(
            (Temporary a, double[] b) => "numbers",
            (Temporary a, object[] b) => "items",
            (Temporary[] items) => "list " + items.Length,
            (Temporary[][] rows) => "rows " + rows.Length,
            (Temporary a, Temporary b, double c) => c == 3 ? throw new ArgumentException("No.") : "three");
        Temporary.Made.Clear();
        Conversions.Register<Temporary>("Temporary", "Number", v =>
        {
            if (v is not double d) return null;
            var made = new Temporary(d);
            Temporary.Made.Add(made);
            return made;
        });
        if (expected == null) Assert.ThrowsAny<Exception>(() => Run(source, op));
        else Assert.Equal(expected, Run(source, op));
        Assert.InRange(Temporary.Made.Count, atLeast, int.MaxValue);
        Assert.All(Temporary.Made, made => Assert.True(made.Disposed));
    }

    [Fact]
    public void EveryListCountsTowardTheLimit()
    {
        // A list of anything is no exception: 25 copies hold 2.5 million items.
        var copy = Named((object[] items) => items.ToArray());
        Assert.Equal("[100000]", Show(Run("items = range(100000); map(range(1), i -> len(f(items)))", copy)));
        Assert.Contains("expansion budget", Assert.Throws<InvalidOperationException>(() =>
            Run("items = range(100000); map(range(25), i -> len(f(items)))", copy)).Message);
        // Checking a count before the work does not count it twice: 5 times 300,000 fit.
        Assert.Equal("99999", Show(Run("items = range(100000); map(range(5), i -> len(window(items, 2))) |> last()")));
    }

    [Theory]
    [InlineData("f(1.00000000001)", "index must be a whole number, received 1.00000000001.")]
    [InlineData("f(3000000000)", "index is too large, received 3000000000.")]
    public void AWrongWholeNumberIsShownExactly(string source, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => Run(source, Named((int index) => index))).Message);

    [Fact]
    public void TheSmallestWholeNumberFits() =>
        Assert.Equal(-2147483648d, Run("f(-2147483648)", Named((int index) => index)));

    [Theory]
    [InlineData("f(sum)", "6")]
    [InlineData("f(items -> len(items))", "3")]
    public void ACallbackReceivesLanguageValues(string source, string expected) =>
        Assert.Equal(expected, Show(Run(source, Named((Func<double[], double> lookup) => lookup([1, 2, 3])))));

    [Fact]
    public void ACallbackReceivesWholeNumbersAsNumbers() =>
        Assert.Equal(7d, Run("f(i -> i + 1)", Named((Func<int, double> lookup) => lookup(6))));
}
