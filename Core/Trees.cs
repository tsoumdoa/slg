using System.Collections.ObjectModel;
using System.Globalization;

namespace Slg;

/// <summary>Branches keyed by canonical Grasshopper paths, e.g. "0;12".</summary>
public sealed class Tree
{
    public IReadOnlyDictionary<string, object[]> Branches { get; }

    public Tree(IEnumerable<KeyValuePair<string, object[]>> branches)
    {
        var sorted = new SortedDictionary<string, object[]>(Comparer<string>.Create(ComparePaths));
        foreach (var (path, items) in branches)
        {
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
            if (first is not null)
            {
                var branches = new List<KeyValuePair<string, object[]>>(first.Branches.Count);
                foreach (string path in first.Branches.Keys)
                {
                    var branch = Array.ConvertAll(values, v => v is Tree t ? t.Branches[path] : v);
                    var result = Match(branch, depth + 1);
                    branches.Add(new(path, result as object[] ?? [result]));
                }
                return new Tree(branches);
            }

            if (max < 0) return fn(values);
            if (mode == "strict" && min != max)
                throw new InvalidOperationException($"Strict matching requires equal list lengths (got {min} and {max}).");

            int count = min == 0 || mode == "shortest" ? min : max;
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

    /// <summary>Materialize nested lists at the host boundary without renumbering existing paths.</summary>
    public static Tree ToTree(object value)
    {
        var branches = new List<KeyValuePair<string, object[]>>();
        long itemsRemaining = 2_000_000;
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
