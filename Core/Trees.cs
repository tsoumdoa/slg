using System.Collections;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Slg;

/// <summary>Shared immutable canonical branch path layout with fast indexed and span lookups.</summary>
internal sealed class TreePaths
{
    internal static readonly TreePaths Empty = new([]);
    internal static readonly TreePaths Zero = new(["0"]);
    internal static readonly IComparer<string> Order = Comparer<string>.Create(ComparePaths);

    internal readonly string[] Keys;
    private ReadOnlyCollection<string>? keysView;
    private int lookupCount;
    private int[]? hashTable;

    internal TreePaths(string[] keys) => Keys = keys;

    internal int Count => Keys.Length;
    internal bool HasHashTable => Volatile.Read(ref hashTable) is not null;
    internal IReadOnlyList<string> KeysView => keysView ??= Array.AsReadOnly(Keys);

    internal bool TryGetIndex(string key, out int index)
    {
        var keys = Keys;
        int count = keys.Length;
        if (count == 0) { index = -1; return false; }
        if (count == 1)
        {
            if (string.Equals(keys[0], key, StringComparison.Ordinal)) { index = 0; return true; }
            index = -1;
            return false;
        }
        return TryGetIndex(key.AsSpan(), out index);
    }

    internal bool TryGetIndex(ReadOnlySpan<char> key, out int index)
    {
        var keys = Keys;
        int count = keys.Length;
        if (count == 0) { index = -1; return false; }
        if (count == 1)
        {
            if (keys[0].AsSpan().SequenceEqual(key)) { index = 0; return true; }
            index = -1;
            return false;
        }

        var table = Volatile.Read(ref hashTable);
        if (table is not null) return ProbeHashTable(table, key, out index);

        if (count <= 8) return BinarySearch(keys, key, out index);

        if (Interlocked.Increment(ref lookupCount) >= 4)
            return ProbeHashTable(EnsureHashTable(), key, out index);

        return BinarySearch(keys, key, out index);
    }

    internal int[] EnsureHashTable()
    {
        var existing = Volatile.Read(ref hashTable);
        if (existing is not null) return existing;

        var keys = Keys;
        int capacity = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(16, keys.Length * 2));
        int mask = capacity - 1;
        var table = new int[capacity];
        for (int i = 0; i < keys.Length; i++)
        {
            int slot = string.GetHashCode(keys[i].AsSpan(), StringComparison.Ordinal) & mask;
            while (table[slot] != 0) slot = (slot + 1) & mask;
            table[slot] = i + 1;
        }
        return Interlocked.CompareExchange(ref hashTable, table, null) ?? table;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ProbeHashTable(int[] table, ReadOnlySpan<char> key, out int index)
    {
        var keys = Keys;
        int mask = table.Length - 1;
        int slot = string.GetHashCode(key, StringComparison.Ordinal) & mask;
        while (true)
        {
            int entry = table[slot];
            if (entry == 0) { index = -1; return false; }
            int candidate = entry - 1;
            if (keys[candidate].AsSpan().SequenceEqual(key)) { index = candidate; return true; }
            slot = (slot + 1) & mask;
        }
    }

    internal bool TryFindAncestor(ReadOnlySpan<char> path, out int index)
    {
        var keys = Keys;
        if (keys.Length == 0) { index = -1; return false; }
        if (keys.Length == 1)
        {
            if (IsPrefixOrEqual(keys[0].AsSpan(), path)) { index = 0; return true; }
            index = -1;
            return false;
        }
        var span = path;
        while (true)
        {
            if (TryGetIndex(span, out index)) return true;
            int split = span.LastIndexOf(';');
            if (split < 0) { index = -1; return false; }
            span = span[..split];
        }
    }

    internal bool TryFindAncestorIndexed(ReadOnlySpan<char> path, int[] table, out int index)
    {
        var span = path;
        while (true)
        {
            if (ProbeHashTable(table, span, out index)) return true;
            int split = span.LastIndexOf(';');
            if (split < 0) { index = -1; return false; }
            span = span[..split];
        }
    }

    private static bool BinarySearch(string[] keys, ReadOnlySpan<char> key, out int index)
    {
        int lo = 0, hi = keys.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            int cmp = ComparePaths(keys[mid].AsSpan(), key);
            if (cmp == 0) { index = mid; return true; }
            if (cmp < 0) lo = mid + 1;
            else hi = mid - 1;
        }
        index = -1;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsPrefixOrEqual(ReadOnlySpan<char> ancestor, ReadOnlySpan<char> path)
    {
        int len = ancestor.Length;
        return path.Length >= len
            && (path.Length == len || path[len] == ';')
            && path[..len].SequenceEqual(ancestor);
    }

    internal static bool IsValidCanonicalPath(ReadOnlySpan<char> path)
    {
        if (path.Length == 0) return false;
        int pos = 0;
        while (true)
        {
            int start = pos;
            long value = 0;
            while (pos < path.Length)
            {
                char c = path[pos];
                if (c == ';') break;
                uint digit = (uint)(c - '0');
                if (digit > 9) return false;
                value = value * 10 + digit;
                if (value > int.MaxValue) return false;
                pos++;
            }
            int len = pos - start;
            if (len == 0 || (len > 1 && path[start] == '0')) return false;
            if (pos == path.Length) return true;
            pos++;
            if (pos == path.Length) return false;
        }
    }

    // Canonical unsigned decimal components compare by digit count, then lexically.
    // No splitting or parsing allocations during lookups.
    internal static int ComparePaths(string? left, string? right)
    {
        if (ReferenceEquals(left, right)) return 0;
        return ComparePaths(left.AsSpan(), right.AsSpan());
    }

    internal static int ComparePaths(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int ia = 0, ib = 0;
        int la = a.Length, lb = b.Length;
        while (true)
        {
            int sa = ia;
            while (ia < la && a[ia] != ';') ia++;
            int sb = ib;
            while (ib < lb && b[ib] != ';') ib++;

            int xa = ia - sa;
            int xb = ib - sb;
            if (xa != xb) return xa < xb ? -1 : 1;

            for (int k = 0; k < xa; k++)
            {
                int diff = a[sa + k] - b[sb + k];
                if (diff != 0) return diff;
            }

            bool endA = ia == la;
            bool endB = ib == lb;
            if (endA || endB) return endA == endB ? 0 : (endA ? -1 : 1);
            ia++;
            ib++;
        }
    }
}

/// <summary>Branches keyed by canonical Grasshopper paths, e.g. "0;12".</summary>
public sealed class Tree
{
    internal static readonly Tree Empty = new(TreePaths.Empty, Array.Empty<object[]>(), isFlat: true);

    internal TreePaths Paths { get; }
    internal object[][] Values { get; }
    internal int Count => Values.Length;
    private IReadOnlyDictionary<string, object[]>? branchesView;
    public IReadOnlyDictionary<string, object[]> Branches => branchesView ??= new BranchMap(Paths, Values);

    // SLG treats branch arrays as immutable. Only canonical flat trees inside the
    // host output bound can use direct lookup without rematerializing paths.
    internal bool IsFlat { get; }

    internal static void Inspect(object[] items, ref long remaining)
    {
        if (remaining < 0) return;
        remaining -= items.Length + 1L;
        if (remaining < 0) return;
        for (int i = 0; i < items.Length; i++)
            if (items[i] is object[] or Tree) { remaining = -1; break; }
    }

    public Tree(IEnumerable<KeyValuePair<string, object[]>> branches)
        : this(branches, validatePaths: true) { }

    internal Tree(IEnumerable<KeyValuePair<string, object[]>> branches, bool validatePaths)
    {
        int capacity = branches is ICollection<KeyValuePair<string, object[]>> col ? Math.Min(col.Count, 16384)
            : branches is IReadOnlyCollection<KeyValuePair<string, object[]>> rcol ? Math.Min(rcol.Count, 16384)
            : 4;
        var keys = capacity == 0 ? Array.Empty<string>() : new string[capacity];
        var vals = capacity == 0 ? Array.Empty<object[]>() : new object[capacity][];
        int count = 0;
        bool inOrder = true;
        string? prev = null;
        long remaining = ExpansionBudget.Limit - 1;

        foreach (var (path, items) in branches)
        {
            ExpansionBudget.Reserve(1);
            Inspect(items, ref remaining);
            if (validatePaths && (path is null || !TreePaths.IsValidCanonicalPath(path.AsSpan())))
                throw new InvalidOperationException($"Invalid branch path {{{path}}}.");

            if (prev is not null)
            {
                int cmp = TreePaths.ComparePaths(prev, path);
                if (cmp == 0)
                    throw new InvalidOperationException($"Duplicate branch path {{{path}}}. Flatten or graft before combining.");
                if (cmp > 0) inOrder = false;
            }
            prev = path;

            if (count == keys.Length)
            {
                int next = keys.Length == 0 ? 4 : keys.Length * 2;
                Array.Resize(ref keys, next);
                Array.Resize(ref vals, next);
            }
            keys[count] = path;
            vals[count] = items;
            count++;
        }

        if (count == 0)
        {
            Paths = TreePaths.Empty;
            Values = Array.Empty<object[]>();
            IsFlat = true;
            return;
        }

        if (count != keys.Length)
        {
            Array.Resize(ref keys, count);
            Array.Resize(ref vals, count);
        }

        if (!inOrder)
        {
            Array.Sort(keys, vals, TreePaths.Order);
            for (int i = 1; i < count; i++)
            {
                if (string.Equals(keys[i - 1], keys[i], StringComparison.Ordinal))
                    throw new InvalidOperationException($"Duplicate branch path {{{keys[i]}}}. Flatten or graft before combining.");
            }
        }

        Paths = count == 1 && keys[0] == "0" ? TreePaths.Zero : new TreePaths(keys);
        Values = vals;
        IsFlat = remaining >= 0;
    }

    private Tree(TreePaths paths, object[][] values, bool isFlat)
    {
        Paths = paths;
        Values = values;
        IsFlat = isFlat;
    }

    internal static Tree FromPrevalidated(TreePaths paths, object[][] values, bool isFlat) =>
        values.Length == 0 ? Empty : new(paths, values, isFlat);

    internal static Tree FromSortedValid(string[] keys, object[][] values, bool isFlat)
    {
        if (keys.Length == 0) return Empty;
        var paths = keys.Length == 1 && keys[0] == "0" ? TreePaths.Zero : new TreePaths(keys);
        return new(paths, values, isFlat);
    }

    /// <summary>A tree that an operation made, which counts toward the limit. The paths are valid and in order.</summary>
    internal static Tree Of(string[] paths, object[][] branches, bool isFlat)
    {
        ExpansionBudget.Reserve(branches.Sum(branch => branch.Length + 1L));
        return FromSortedValid(paths, branches, isFlat);
    }

    // Transformations that leave keys untouched already have unique, validated
    // paths in numeric order. Share the immutable path layout directly.
    internal Tree MapBranches(Func<string, object[], object[]> transform)
    {
        int count = Values.Length;
        ExpansionBudget.Reserve(count);
        if (count == 0) return Empty;

        var keys = Paths.Keys;
        var srcValues = Values;
        var dstValues = new object[count][];
        long remaining = ExpansionBudget.Limit - 1;
        for (int i = 0; i < count; i++)
        {
            var result = transform(keys[i], srcValues[i]);
            Inspect(result, ref remaining);
            dstValues[i] = result;
        }
        return new(Paths, dstValues, remaining >= 0);
    }

    private sealed class BranchMap(TreePaths paths, object[][] values) : IReadOnlyDictionary<string, object[]>
    {
        private ReadOnlyCollection<object[]>? valuesView;

        public object[] this[string key] =>
            TryGetValue(key, out var value) ? value
                : throw new KeyNotFoundException($"The given key '{key}' was not present in the dictionary.");

        public IEnumerable<string> Keys => paths.KeysView;
        public IEnumerable<object[]> Values => valuesView ??= Array.AsReadOnly(values);
        public int Count => values.Length;

        public bool ContainsKey(string key)
        {
            ArgumentNullException.ThrowIfNull(key);
            return paths.TryGetIndex(key, out _);
        }

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out object[] value)
        {
            ArgumentNullException.ThrowIfNull(key);
            if (paths.TryGetIndex(key, out int index))
            {
                value = values[index];
                return true;
            }
            value = null;
            return false;
        }

        public IEnumerator<KeyValuePair<string, object[]>> GetEnumerator()
        {
            var keys = paths.Keys;
            for (int i = 0; i < keys.Length; i++)
                yield return new KeyValuePair<string, object[]>(keys[i], values[i]);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

internal enum MatchMode : byte
{
    Longest,
    Shortest,
    Cycle,
    Strict
}

public static class Shapes
{
    private static readonly string[] SmallIndexStrings = BuildSmallIndexStrings();

    private static string[] BuildSmallIndexStrings()
    {
        var result = new string[256];
        for (int i = 0; i < result.Length; i++)
            result[i] = i.ToString(CultureInfo.InvariantCulture);
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string IndexString(int index) =>
        (uint)index < (uint)SmallIndexStrings.Length
            ? SmallIndexStrings[index]
            : index.ToString(CultureInfo.InvariantCulture);

    internal static MatchMode ParseMode(string mode) => mode switch
    {
        "longest" => MatchMode.Longest,
        "shortest" => MatchMode.Shortest,
        "cycle" => MatchMode.Cycle,
        "strict" => MatchMode.Strict,
        _ => throw new InvalidOperationException($"Unknown matching mode '{mode}'.")
    };

    public static object Lift(Func<object[], object> fn, object[] args, string mode = "longest")
    {
        var matchMode = ParseMode(mode);
        return Match(fn, args, matchMode, 0);
    }

    internal static object LiftBinary(Func<object[], object> fn, object left, object right, MatchMode matchMode) =>
        MatchBinary(fn, left, right, matchMode, 0);

    private static Tree MatchTree(Func<object[], object> fn, Tree first, object[] values, MatchMode matchMode, int depth)
    {
        int branchCount = first.Count;
        ExpansionBudget.Reserve(branchCount);
        if (branchCount == 0) return Tree.Empty;

        var branch = new object[values.Length];
        var dstValues = new object[branchCount][];
        long remaining = ExpansionBudget.Limit - 1;
        for (int b = 0; b < branchCount; b++)
        {
            for (int j = 0; j < values.Length; j++)
            {
                var v = values[j];
                branch[j] = v is Tree t ? t.Values[b] : v;
            }
            var result = Match(fn, branch, matchMode, depth + 1);
            var arr = result as object[] ?? [result];
            Tree.Inspect(arr, ref remaining);
            dstValues[b] = arr;
        }
        return Tree.FromPrevalidated(first.Paths, dstValues, remaining >= 0);
    }

    private static object Match(Func<object[], object> fn, object[] values, MatchMode matchMode, int depth)
    {
        if (values.Length == 2) return MatchBinary(fn, values[0], values[1], matchMode, depth, values);
        if (values.Length == 1) return MatchUnary(fn, values[0], matchMode, depth, values);

        CheckDepth(depth);
        Tree? first = null;
        int min = int.MaxValue, max = -1;
        for (int j = 0; j < values.Length; j++)
        {
            var value = values[j];
            if (value is Tree tree)
            {
                if (first is null) first = tree;
                else if (!ReferenceEquals(first, tree)) RequireSamePaths(first, tree);
            }
            else if (value is object[] list)
            {
                if (list.Length < min) min = list.Length;
                if (list.Length > max) max = list.Length;
            }
        }

        // Resolve paths before matching items. A plain list is reused in every branch.
        if (first is not null) return MatchTree(fn, first, values, matchMode, depth);

        if (max < 0) return fn(values);
        if (matchMode == MatchMode.Strict && min != max)
            throw new InvalidOperationException($"Strict matching requires equal list lengths (got {min} and {max}).");

        int count = min == 0 || matchMode == MatchMode.Shortest ? min : max;
        ExpansionBudget.Reserve(count);
        if (count == 0) return Array.Empty<object>();
        CheckDepth(depth + 1);

        var output = new object[count];
        for (int i = 0; i < count; i++)
        {
            var row = new object[values.Length];
            bool hasNested = false;
            for (int j = 0; j < row.Length; j++)
            {
                object item = values[j] is object[] items
                    ? items[matchMode == MatchMode.Cycle ? i % items.Length : Math.Min(i, items.Length - 1)]
                    : values[j];
                row[j] = item;
                if (item is object[] or Tree) hasNested = true;
            }
            output[i] = hasNested ? Match(fn, row, matchMode, depth + 1) : fn(row);
        }
        return output;
    }

    private static object MatchUnary(Func<object[], object> fn, object value, MatchMode matchMode, int depth, object[]? originalArgs = null)
    {
        CheckDepth(depth);
        if (value is Tree tree)
        {
            int branchCount = tree.Count;
            ExpansionBudget.Reserve(branchCount);
            if (branchCount == 0) return Tree.Empty;

            var srcValues = tree.Values;
            var dstValues = new object[branchCount][];
            long remaining = ExpansionBudget.Limit - 1;
            for (int b = 0; b < branchCount; b++)
            {
                var result = MatchUnary(fn, srcValues[b], matchMode, depth + 1);
                var arr = result as object[] ?? [result];
                Tree.Inspect(arr, ref remaining);
                dstValues[b] = arr;
            }
            return Tree.FromPrevalidated(tree.Paths, dstValues, remaining >= 0);
        }

        if (value is not object[] list)
            return fn(originalArgs ?? [value]);

        int count = list.Length;
        ExpansionBudget.Reserve(count);
        if (count == 0) return Array.Empty<object>();
        CheckDepth(depth + 1);

        var output = new object[count];
        for (int i = 0; i < count; i++)
        {
            var item = list[i];
            if (item is object[] or Tree)
                output[i] = MatchUnary(fn, item, matchMode, depth + 1);
            else
                output[i] = fn([item]);
        }
        return output;
    }

    private static object MatchBinary(Func<object[], object> fn, object left, object right, MatchMode matchMode, int depth, object[]? originalArgs = null)
    {
        CheckDepth(depth);
        var leftTree = left as Tree;
        var rightTree = right as Tree;
        if (leftTree is not null || rightTree is not null)
        {
            Tree first;
            if (leftTree is not null && rightTree is not null)
            {
                if (!ReferenceEquals(leftTree, rightTree)) RequireSamePaths(leftTree, rightTree);
                first = leftTree;
            }
            else
            {
                first = leftTree ?? rightTree!;
            }

            int branchCount = first.Count;
            ExpansionBudget.Reserve(branchCount);
            if (branchCount == 0) return Tree.Empty;

            var dstValues = new object[branchCount][];
            long remaining = ExpansionBudget.Limit - 1;
            for (int b = 0; b < branchCount; b++)
            {
                var l = leftTree is not null ? leftTree.Values[b] : left;
                var r = rightTree is not null ? rightTree.Values[b] : right;
                var result = MatchBinary(fn, l, r, matchMode, depth + 1);
                var arr = result as object[] ?? [result];
                Tree.Inspect(arr, ref remaining);
                dstValues[b] = arr;
            }
            return Tree.FromPrevalidated(first.Paths, dstValues, remaining >= 0);
        }

        var leftList = left as object[];
        var rightList = right as object[];
        if (leftList is null && rightList is null)
            return fn(originalArgs ?? [left, right]);

        if (leftList is not null && rightList is null)
        {
            int count = leftList.Length;
            ExpansionBudget.Reserve(count);
            if (count == 0) return Array.Empty<object>();
            CheckDepth(depth + 1);

            var output = new object[count];
            for (int i = 0; i < count; i++)
            {
                var lv = leftList[i];
                if (lv is object[] or Tree)
                    output[i] = MatchBinary(fn, lv, right, matchMode, depth + 1);
                else
                    output[i] = fn([lv, right]);
            }
            return output;
        }

        if (leftList is null && rightList is not null)
        {
            int count = rightList.Length;
            ExpansionBudget.Reserve(count);
            if (count == 0) return Array.Empty<object>();
            CheckDepth(depth + 1);

            var output = new object[count];
            for (int i = 0; i < count; i++)
            {
                var rv = rightList[i];
                if (rv is object[] or Tree)
                    output[i] = MatchBinary(fn, left, rv, matchMode, depth + 1);
                else
                    output[i] = fn([left, rv]);
            }
            return output;
        }

        int leftLen = leftList!.Length;
        int rightLen = rightList!.Length;
        int min = leftLen < rightLen ? leftLen : rightLen;
        int max = leftLen > rightLen ? leftLen : rightLen;
        if (matchMode == MatchMode.Strict && min != max)
            throw new InvalidOperationException($"Strict matching requires equal list lengths (got {min} and {max}).");

        int total = min == 0 || matchMode == MatchMode.Shortest ? min : max;
        ExpansionBudget.Reserve(total);
        if (total == 0) return Array.Empty<object>();
        CheckDepth(depth + 1);

        var combined = new object[total];
        if (leftLen == rightLen || matchMode == MatchMode.Shortest)
        {
            for (int i = 0; i < total; i++)
            {
                var lv = leftList[i];
                var rv = rightList[i];
                combined[i] = lv is object[] or Tree || rv is object[] or Tree
                    ? MatchBinary(fn, lv, rv, matchMode, depth + 1)
                    : fn([lv, rv]);
            }
        }
        else if (matchMode == MatchMode.Cycle)
        {
            int li = 0, ri = 0;
            for (int i = 0; i < total; i++)
            {
                var lv = leftList[li];
                var rv = rightList[ri];
                combined[i] = lv is object[] or Tree || rv is object[] or Tree
                    ? MatchBinary(fn, lv, rv, matchMode, depth + 1)
                    : fn([lv, rv]);
                if (++li == leftLen) li = 0;
                if (++ri == rightLen) ri = 0;
            }
        }
        else
        {
            int lastLeft = leftLen - 1;
            int lastRight = rightLen - 1;
            for (int i = 0; i < total; i++)
            {
                var lv = leftList[i < leftLen ? i : lastLeft];
                var rv = rightList[i < rightLen ? i : lastRight];
                combined[i] = lv is object[] or Tree || rv is object[] or Tree
                    ? MatchBinary(fn, lv, rv, matchMode, depth + 1)
                    : fn([lv, rv]);
            }
        }
        return combined;
    }

    internal static void RequireSamePaths(Tree a, Tree b)
    {
        if (ReferenceEquals(a.Paths, b.Paths)) return;
        var ak = a.Paths.Keys;
        var bk = b.Paths.Keys;
        if (ak.Length == bk.Length)
        {
            int i = 0;
            while (i < ak.Length && string.Equals(ak[i], bk[i], StringComparison.Ordinal)) i++;
            if (i == ak.Length) return;
        }
        ThrowPathMismatch(ak, bk);
    }

    private static void ThrowPathMismatch(string[] ak, string[] bk)
    {
        int i = 0, j = 0;
        string? firstOnlyInB = null;
        while (i < ak.Length && j < bk.Length)
        {
            int cmp = TreePaths.ComparePaths(ak[i], bk[j]);
            if (cmp == 0) { i++; j++; }
            else if (cmp < 0) throw new InvalidOperationException($"Tree path mismatch. One tree has no branch {{{ak[i]}}}.");
            else
            {
                firstOnlyInB ??= bk[j];
                j++;
            }
        }
        if (i < ak.Length) throw new InvalidOperationException($"Tree path mismatch. One tree has no branch {{{ak[i]}}}.");
        throw new InvalidOperationException($"Tree path mismatch. One tree has no branch {{{firstOnlyInB ?? bk[j]}}}.");
    }

    // Finish each branch, including all its nested rows, before the next path.
    // Synthesizing addresses here could interleave or collide with real children.
    internal static object[] Flatten(object value)
    {
        // Count before allocating so a shared sublist cannot bypass the budget.
        int count = Walk(value, null);
        ExpansionBudget.Reserve(count);
        if (count == 0) return Array.Empty<object>();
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
                    var vals = tree.Values;
                    for (int i = 0; i < vals.Length; i++) Visit(vals[i], depth + 1);
                }
                else if (item is object[] items)
                {
                    CheckDepth(depth);
                    for (int i = 0; i < items.Length; i++) Visit(items[i], depth + 1);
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
        if (value is Tree { IsFlat: true } flatTree)
        {
            ExpansionBudget.Reserve(flatTree.Count);
            return flatTree;
        }
        if (value is not (Tree or object[]))
        {
            ExpansionBudget.Reserve(1);
            return Tree.FromPrevalidated(TreePaths.Zero, [[value]], isFlat: true);
        }
        if (value is object[] flatList)
        {
            bool hasNested = false;
            for (int i = 0; i < flatList.Length; i++)
            {
                if (flatList[i] is object[] or Tree) { hasNested = true; break; }
            }
            if (!hasNested)
            {
                if (flatList.Length + 1L > ExpansionBudget.Limit)
                    throw new InvalidOperationException("Tree output too large.");
                ExpansionBudget.Reserve(1);
                return Tree.FromPrevalidated(TreePaths.Zero, [flatList], isFlat: flatList.Length + 1L <= ExpansionBudget.Limit - 1);
            }
        }

        var branches = new List<KeyValuePair<string, object[]>>();
        long itemsRemaining = ExpansionBudget.Limit;
        Visit(value, null, 0);
        return new Tree(branches, validatePaths: false);

        void Visit(object item, string? parent, int depth)
        {
            CheckDepth(depth);
            itemsRemaining -= item is object[] array ? array.Length + 1L : 1;
            if (itemsRemaining < 0) throw new InvalidOperationException("Tree output too large.");
            if (item is Tree tree)
            {
                var keys = tree.Paths.Keys;
                var vals = tree.Values;
                for (int i = 0; i < keys.Length; i++)
                    Visit(vals[i], Append(parent, keys[i]), depth + 1);
            }
            else if (item is object[] list && ContainsNested(list))
            {
                for (int i = 0; i < list.Length; i++)
                    Visit(list[i], Append(parent, IndexString(i)), depth + 1);
            }
            else
            {
                // The Tree constructor charges the generated branches. Also cap
                // the staging list before allocating its next entry.
                ExpansionBudget.Check(branches.Count + 1L);
                branches.Add(new(parent ?? "0", item as object[] ?? [item]));
            }
        }

        static bool ContainsNested(object[] list)
        {
            for (int i = 0; i < list.Length; i++)
                if (list[i] is object[] or Tree) return true;
            return false;
        }
    }

    private static string Append(string? prefix, string path) => prefix is null ? path : $"{prefix};{path}";

    internal static void CheckDepth(int depth)
    {
        if (depth > 128) throw new InvalidOperationException("Collection nesting exceeds 128 levels.");
    }
}
