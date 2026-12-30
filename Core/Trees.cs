using System.Collections.ObjectModel;
using System.Globalization;

namespace Slg;

/// <summary>Branches keyed by canonical Grasshopper paths, e.g. "0;12".</summary>
public sealed class Tree
{
    private static readonly IComparer<string> PathOrder = Comparer<string>.Create(ComparePaths);
    public IReadOnlyDictionary<string, object[]> Branches { get; }
    // SLG treats branch arrays as immutable. Only canonical flat trees inside the
    // host output bound can use direct lookup without rematerializing paths.
    internal bool IsFlat { get; }
    private static void Inspect(object[] items, ref long remaining)
    {
        if (remaining < 0) return;
        remaining -= items.Length + 1L;
        if (remaining < 0) return;
        foreach (var item in items)
            if (item is object[] or Tree) { remaining = -1; break; }
    }

    public Tree(IEnumerable<KeyValuePair<string, object[]>> branches)
    {
        var sorted = new SortedDictionary<string, object[]>(PathOrder);
        long remaining = ExpansionBudget.Limit - 1;
        foreach (var (path, items) in branches)
        {
            ExpansionBudget.Reserve(1);
            Inspect(items, ref remaining);
            foreach (var part in path.Split(';'))
            {
                if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                    || part != index.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidOperationException($"Invalid branch path {{{path}}}.");
            }
            if (!sorted.TryAdd(path, items))
                throw new InvalidOperationException($"Duplicate branch path {{{path}}}. Flatten or graft before combining.");
        }
        Branches = new ReadOnlyDictionary<string, object[]>(sorted);
        IsFlat = remaining >= 0;
    }

    // Transformations that leave keys untouched already have unique, validated
    // paths in numeric order. Store their results densely without parsing again.
    internal Tree MapBranches(Func<string, object[], object[]> transform) => new(this, transform);

    private Tree(Tree source, Func<string, object[], object[]> transform)
    {
        ExpansionBudget.Reserve(source.Branches.Count);
        var sorted = new SortedList<string, object[]>(source.Branches.Count, PathOrder);
        long remaining = ExpansionBudget.Limit - 1;
        foreach (var (path, items) in source.Branches)
        {
            var result = transform(path, items);
            Inspect(result, ref remaining);
            sorted.Add(path, result);
        }
        Branches = new ReadOnlyDictionary<string, object[]>(sorted);
        IsFlat = remaining >= 0;
    }

    // Canonical unsigned decimal components compare by digit count, then lexically.
    // No splitting or parsing allocations during lookups.
    private static int ComparePaths(string? left, string? right)
    {
        var a = left.AsSpan();
        var b = right.AsSpan();
        while (true)
        {
            int i = a.IndexOf(';'), j = b.IndexOf(';');
            var x = i < 0 ? a : a[..i];
            var y = j < 0 ? b : b[..j];
            int cmp = x.Length.CompareTo(y.Length);
            if (cmp != 0) return cmp;
            cmp = x.SequenceCompareTo(y);
            if (cmp != 0) return cmp;
            if (i < 0 || j < 0) return i.CompareTo(j);
            a = a[(i + 1)..];
            b = b[(j + 1)..];
        }
    }
}

public static class Shapes
{
    public static object Lift(Func<object[], object> fn, object[] args, string mode = "longest")
    {
        if (mode is not ("longest" or "shortest" or "cycle" or "strict"))
            throw new InvalidOperationException($"Unknown matching mode '{mode}'.");

        return Match(args, 0);

        Tree MatchTree(Tree first, object[] values, int depth)
        {
            var branch = new object[values.Length];
            return first.MapBranches((path, items) =>
            {
                for (int j = 0; j < values.Length; j++)
                    branch[j] = ReferenceEquals(values[j], first) ? items :
                        values[j] is Tree t ? t.Branches[path] : values[j];
                var result = Match(branch, depth + 1);
                return result as object[] ?? [result];
            });
        }

        object Match(object[] values, int depth)
        {
            CheckDepth(depth);
            Tree? first = null;
            int min = int.MaxValue, max = -1;
            foreach (var value in values)
            {
                if (value is Tree tree)
                {
                    if (first is null) first = tree;
                    else if (!ReferenceEquals(first, tree)) RequireSamePaths(first, tree);
                }
                else if (value is object[] list)
                {
                    min = Math.Min(min, list.Length);
                    max = Math.Max(max, list.Length);
                }
            }

            // Resolve paths before matching items. A plain list is reused in every branch.
            if (first is not null) return MatchTree(first, values, depth);

            if (max < 0) return fn(values);
            if (mode == "strict" && min != max)
                throw new InvalidOperationException($"Strict matching requires equal list lengths (got {min} and {max}).");

            int count = min == 0 || mode == "shortest" ? min : max;
            ExpansionBudget.Reserve(count);
            var output = new object[count];
            for (int i = 0; i < count; i++)
            {
                var row = new object[values.Length];
                for (int j = 0; j < row.Length; j++)
                {
                    row[j] = values[j] is object[] items
                        ? items[mode == "cycle" ? i % items.Length : Math.Min(i, items.Length - 1)]
                        : values[j];
                }
                output[i] = Match(row, depth + 1);
            }
            return output;
        }
    }

    internal static void RequireSamePaths(Tree a, Tree b)
    {
        if (a.Branches.Keys.SequenceEqual(b.Branches.Keys)) return;
        var missing = a.Branches.Keys.Except(b.Branches.Keys)
            .Concat(b.Branches.Keys.Except(a.Branches.Keys)).First();
        throw new InvalidOperationException($"Tree path mismatch. One tree has no branch {{{missing}}}.");
    }

    // Finish each branch, including all its nested rows, before the next path.
    // Synthesizing addresses here could interleave or collide with real children.
    internal static object[] Flatten(object value)
    {
        // Count before allocating so a shared sublist cannot bypass the budget.
        int count = Walk(value, null);
        ExpansionBudget.Reserve(count);
        if (count == 0) return [];
        var result = new object[count];
        Walk(value, result);
        return result;

        static int Walk(object root, object[]? destination)
        {
            long remaining = ExpansionBudget.Limit;
            int index = 0;
            Visit(root, 0);
            return index;

            void Visit(object item, int depth)
            {
                if (--remaining < 0) throw new InvalidOperationException("Flatten input too large.");
                if (item is Tree tree)
                {
                    CheckDepth(depth);
                    foreach (var branch in tree.Branches.Values) Visit(branch, depth + 1);
                }
                else if (item is object[] items)
                {
                    CheckDepth(depth);
                    foreach (var child in items) Visit(child, depth + 1);
                }
                else
                {
                    if (destination != null) destination[index] = item;
                    index++;
                }
            }
        }
    }

    /// <summary>Materialize nested lists at the host boundary without renumbering existing paths.</summary>
    public static Tree ToTree(object value)
    {
        var branches = new List<KeyValuePair<string, object[]>>();
        long itemsRemaining = ExpansionBudget.Limit;
        Visit(value, null, 0);
        return new Tree(branches);

        void Visit(object item, string? parent, int depth)
        {
            CheckDepth(depth);
            itemsRemaining -= item is object[] array ? array.Length + 1L : 1;
            if (itemsRemaining < 0) throw new InvalidOperationException("Tree output too large.");
            if (item is Tree tree)
            {
                foreach (var (path, branch) in tree.Branches)
                    Visit(branch, Append(parent, path), depth + 1);
            }
            else if (item is object[] list && list.Any(v => v is object[] or Tree))
            {
                for (int i = 0; i < list.Length; i++)
                    Visit(list[i], Append(parent, i.ToString(CultureInfo.InvariantCulture)), depth + 1);
            }
            else
            {
                // The Tree constructor charges the generated branches. Also cap
                // the staging list before allocating its next entry.
                ExpansionBudget.Check(branches.Count + 1L);
                branches.Add(new(parent ?? "0", item as object[] ?? [item]));
            }
        }
    }

    private static string Append(string? prefix, string path) => prefix is null ? path : $"{prefix};{path}";

    private static void CheckDepth(int depth)
    {
        if (depth > 128) throw new InvalidOperationException("Collection nesting exceeds 128 levels.");
    }
}
