using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Slg;

/// <summary>Branch addresses are numeric lists in SLG. Keep the original paths until explicitly remapped.</summary>
public static class TreeAccess
{
    private static readonly object[] SmallDoubles = BuildSmallDoubles();

    private static object[] BuildSmallDoubles()
    {
        var values = new object[256];
        for (int i = 0; i < values.Length; i++)
            values[i] = (double)i;
        return values;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object BoxIndex(int index) =>
        (uint)index < (uint)SmallDoubles.Length ? SmallDoubles[index] : (double)index;

    public static void Register(Dictionary<string, object> globals, Func<object, object[], object> invoke)
    {
        void Add(string name, int arity, Raw function) =>
            globals.TryAdd(name, (Raw)(args => args.Length == arity ? function(args)
                : throw new ArgumentException($"{name} expects {arity} arguments, received {args.Length}.")));

        object Indexed(object[] args, bool filter)
        {
            object[] Apply(object[] items)
            {
                ExpansionBudget.Reserve(items.Length);
                if (items.Length == 0) return Array.Empty<object>();
                if (!filter)
                {
                    var mapped = new object[items.Length];
                    for (int i = 0; i < items.Length; i++)
                        mapped[i] = invoke(args[1], [items[i], BoxIndex(i)]);
                    return mapped;
                }
                var kept = new List<object>();
                for (int i = 0; i < items.Length; i++)
                {
                    if (Predicate(invoke(args[1], [items[i], BoxIndex(i)]), "filter_index"))
                        kept.Add(items[i]);
                }
                return kept.Count == 0 ? Array.Empty<object>() : kept.ToArray();
            }

            return args[0] is Tree tree
                ? tree.MapBranches((_, items) => Apply(items))
                : Apply(Items(args[0]));
        }

        // Accumulators belong to one branch. An explicit seed makes an empty
        // branch well-defined and lets scan describe a complete path from its origin.
        object Accumulate(object[] args, bool scan)
        {
            object Apply(object[] items)
            {
                object state = args[1];
                if (scan) ExpansionBudget.Reserve(items.Length + 1L);
                object[]? states = scan ? new object[items.Length + 1] : null;
                if (states != null) states[0] = state;
                for (int i = 0; i < items.Length; i++)
                {
                    state = invoke(args[2], [state, items[i]]);
                    if (states != null) states[i + 1] = state;
                }
                return states ?? state;
            }
            if (args[0] is not Tree tree) return Apply(Items(args[0]));
            return tree.MapBranches((_, items) => scan ? (object[])Apply(items) : [Apply(items)]);
        }

        object PerBranch(object value, Func<object[], object[]> apply) => value is Tree tree
            ? tree.MapBranches((_, items) => apply(items)) : apply(Items(value));

        Add("fold", 3, args => Accumulate(args, false));
        Add("scan", 3, args => Accumulate(args, true));
        Add("pairwise", 2, args => PerBranch(args[0], items =>
        {
            int count = Math.Max(0, items.Length - 1);
            ExpansionBudget.Reserve(count);
            if (count == 0) return Array.Empty<object>();
            var pairs = new object[count];
            for (int i = 0; i < count; i++) pairs[i] = invoke(args[1], [items[i], items[i + 1]]);
            return pairs;
        }));
        Add("flat_map", 2, args => PerBranch(args[0], items =>
        {
            var result = new List<object>();
            for (int i = 0; i < items.Length; i++)
            {
                if (invoke(args[1], [items[i]]) is not object[] group)
                    throw new ArgumentException($"flat_map expects a List from the callback at item {i}. Use map for a single value.");
                ExpansionBudget.Reserve(group.Length);
                result.AddRange(group);
            }
            return result.Count == 0 ? Array.Empty<object>() : result.ToArray();
        }));
        Add("group_by", 2, args => PerBranch(args[0], items =>
        {
            ExpansionBudget.Reserve(items.Length);
            return items.GroupBy(item => invoke(args[1], [item]), ItemEquality.Instance)
                .Select(group => { ExpansionBudget.Reserve(1); return (object)group.ToArray(); }).ToArray();
        }));
        Add("concat", 2, args => Combine(args, false));
        Add("zip", 2, args => Combine(args, true));
        Add("map_index", 2, args => Indexed(args, false));
        Add("filter_index", 2, args => Indexed(args, true));
        Add("map_branches", 2, args => AsTree(args[0]).MapBranches(
            (path, items) => Items(invoke(args[1], [items, Address(path)]))));
        Add("filter_branches", 2, args => FilterBranches(AsTree(args[0]), args[1], invoke));
        Add("item_at", 3, args =>
        {
            var (key, items) = ExactBranch(args[0], args[1]);
            int index = Index(args[2]);
            return index < items.Length ? items[index] :
                throw new ArgumentException($"Index {index} outside branch {{{key}}} of length {items.Length}.");
        });
        Add("with_paths", 2, args =>
        {
            if (args is not [object[] paths, object[] values])
                throw new ArgumentException("Expected with_paths([[0, 2], [0, 5]], [[1, 2], []]).");
            if (paths.Length != values.Length)
                throw new ArgumentException($"Expected one path per branch. Received {paths.Length} paths and {values.Length} branches.");
            return BuildWithPaths(paths, values);
        });
        Add("repath", 2, args => Repath(AsTree(args[0]), args[1], invoke));
        Add("simplify", 1, args => Simplify(AsTree(args[0])));
    }

    private static Tree FilterBranches(Tree source, object predicate, Func<object, object[], object> invoke)
    {
        int count = source.Count;
        if (count == 0) return Tree.Empty;

        var srcKeys = source.Paths.Keys;
        var srcValues = source.Values;
        string[]? keptKeys = null;
        object[][]? keptValues = null;
        int kept = 0;
        long remaining = ExpansionBudget.Limit - 1;

        for (int i = 0; i < count; i++)
        {
            if (!Predicate(invoke(predicate, [srcValues[i], Address(srcKeys[i])]), "filter_branches"))
            {
                if (keptKeys is null)
                {
                    keptKeys = new string[count - 1];
                    keptValues = new object[count - 1][];
                    if (kept > 0)
                    {
                        Array.Copy(srcKeys, keptKeys, kept);
                        Array.Copy(srcValues, keptValues, kept);
                    }
                }
                continue;
            }
            ExpansionBudget.Reserve(1);
            Tree.Inspect(srcValues[i], ref remaining);
            if (keptKeys is not null)
            {
                keptKeys[kept] = srcKeys[i];
                keptValues![kept] = srcValues[i];
            }
            kept++;
        }

        if (kept == 0) return Tree.Empty;
        if (kept == count) return source;
        if (kept != keptKeys!.Length)
        {
            Array.Resize(ref keptKeys, kept);
            Array.Resize(ref keptValues, kept);
        }
        return Tree.FromSortedValid(keptKeys, keptValues!, remaining >= 0);
    }

    private static Tree BuildWithPaths(object[] paths, object[] values)
    {
        if (paths.Length == 0) return Tree.Empty;
        return new Tree(Enumerate(paths, values), validatePaths: false);

        static IEnumerable<KeyValuePair<string, object[]>> Enumerate(object[] paths, object[] values)
        {
            for (int i = 0; i < paths.Length; i++)
                yield return KeyValuePair.Create(OutputPath(paths[i]), Items(values[i]));
        }
    }

    private static Tree Repath(Tree source, object fn, Func<object, object[], object> invoke)
    {
        if (source.Count == 0) return Tree.Empty;
        return new Tree(Enumerate(source, fn, invoke), validatePaths: false);

        static IEnumerable<KeyValuePair<string, object[]>> Enumerate(Tree source, object fn, Func<object, object[], object> invoke)
        {
            var keys = source.Paths.Keys;
            var vals = source.Values;
            for (int i = 0; i < keys.Length; i++)
                yield return KeyValuePair.Create(OutputPath(invoke(fn, [Address(keys[i])])), vals[i]);
        }
    }

    // Binary list operations broadcast a plain list to every branch, but
    // two trees must agree on all addresses, including empty branches.
    private static object Combine(object[] args, bool zip)
    {
        static object[] Join(object[] left, object[] right, string? path, bool zip)
        {
            if (!zip)
            {
                ExpansionBudget.Reserve((long)left.Length + right.Length);
                if (left.Length == 0 && right.Length == 0) return Array.Empty<object>();
                var combined = new object[left.Length + right.Length];
                Array.Copy(left, 0, combined, 0, left.Length);
                Array.Copy(right, 0, combined, left.Length, right.Length);
                return combined;
            }
            if (left.Length != right.Length)
            {
                string where = path is null ? "" : $" at {{{path}}}";
                throw new ArgumentException($"zip requires equal lengths{where}, received {left.Length} and {right.Length}. Use shortest or longest to match uneven lists.");
            }
            ExpansionBudget.Reserve(3L * left.Length);
            if (left.Length == 0) return Array.Empty<object>();
            var result = new object[left.Length];
            for (int i = 0; i < result.Length; i++) result[i] = new object[] { left[i], right[i] };
            return result;
        }

        var a = args[0] as Tree;
        var b = args[1] as Tree;
        if (a == null && b == null) return Join(Items(args[0]), Items(args[1]), null, zip);

        if (a != null && b != null)
        {
            RequireSamePathsForCombine(a, b);
            int count = a.Count;
            ExpansionBudget.Reserve(count);
            if (count == 0) return Tree.Empty;

            var keys = a.Paths.Keys;
            var aValues = a.Values;
            var bValues = b.Values;
            var dstValues = new object[count][];
            long remaining = ExpansionBudget.Limit - 1;
            for (int i = 0; i < count; i++)
            {
                var joined = Join(aValues[i], bValues[i], keys[i], zip);
                Tree.Inspect(joined, ref remaining);
                dstValues[i] = joined;
            }
            return Tree.FromPrevalidated(a.Paths, dstValues, remaining >= 0);
        }

        Tree tree = a ?? b!;
        int branchCount = tree.Count;
        ExpansionBudget.Reserve(branchCount);
        if (branchCount == 0) return Tree.Empty;

        var other = Items(a == null ? args[0] : args[1]);
        var treeKeys = tree.Paths.Keys;
        var treeValues = tree.Values;
        var output = new object[branchCount][];
        long flatRemaining = ExpansionBudget.Limit - 1;
        if (a != null)
        {
            for (int i = 0; i < branchCount; i++)
            {
                var joined = Join(treeValues[i], other, treeKeys[i], zip);
                Tree.Inspect(joined, ref flatRemaining);
                output[i] = joined;
            }
        }
        else
        {
            for (int i = 0; i < branchCount; i++)
            {
                var joined = Join(other, treeValues[i], treeKeys[i], zip);
                Tree.Inspect(joined, ref flatRemaining);
                output[i] = joined;
            }
        }
        return Tree.FromPrevalidated(tree.Paths, output, flatRemaining >= 0);
    }

    private static void RequireSamePathsForCombine(Tree a, Tree b)
    {
        if (ReferenceEquals(a.Paths, b.Paths)) return;
        var ak = a.Paths.Keys;
        var bk = b.Paths.Keys;
        if (ak.Length == bk.Length)
        {
            int k = 0;
            while (k < ak.Length && string.Equals(ak[k], bk[k], StringComparison.Ordinal)) k++;
            if (k == ak.Length) return;
        }

        // Preserve exact error order: first key in a missing from b, else first key in b missing from a.
        int i = 0, j = 0;
        string? missingLeft = null;
        while (i < ak.Length && j < bk.Length)
        {
            int cmp = TreePaths.ComparePaths(ak[i], bk[j]);
            if (cmp == 0) { i++; j++; }
            else if (cmp < 0) throw new ArgumentException($"Missing right branch {{{ak[i]}}}.");
            else
            {
                missingLeft ??= bk[j];
                j++;
            }
        }
        if (i < ak.Length) throw new ArgumentException($"Missing right branch {{{ak[i]}}}.");
        throw new ArgumentException($"Missing left branch {{{missingLeft ?? bk[j]}}}.");
    }

    private static object[] Items(object value) => value as object[] ?? [value];

    // Existing addresses are authoritative. A list stored as an item (e.g. a
    // zipped pair) becomes a child path only on explicit tree() conversion or
    // host output. Plain lists still acquire addresses by normal conversion.
    internal static Tree AsTree(object value) => value as Tree ?? Shapes.ToTree(value);

    internal static (string Path, object[] Items) ExactBranch(object value, object path)
    {
        var tree = AsTree(value);
        Span<char> buffer = stackalloc char[128];
        if (TryFormatPathKey(path, buffer, out int written, out string? overflow))
        {
            var span = buffer[..written];
            if (tree.Paths.TryGetIndex(span, out int idx))
                return (tree.Paths.Keys[idx], tree.Values[idx]);
            throw new ArgumentException($"Missing branch {{{new string(span)}}}.");
        }
        if (tree.Paths.TryGetIndex(overflow!, out int index))
            return (tree.Paths.Keys[index], tree.Values[index]);
        throw new ArgumentException($"Missing branch {{{overflow}}}.");
    }

    private static bool Predicate(object value, string function) => value is bool b ? b
        : throw new ArgumentException($"{function} expects a boolean predicate.");

    private static int Index(object value)
    {
        if (value is double d)
        {
            if (d >= 0 && d <= int.MaxValue && d == Math.Truncate(d)) return (int)d;
        }
        else if (value is int i)
        {
            if (i >= 0) return i;
        }
        else if (value is long l)
        {
            if (l >= 0 && l <= int.MaxValue) return (int)l;
        }
        else if (value is float f)
        {
            if (f >= 0 && f <= int.MaxValue && f == MathF.Truncate(f)) return (int)f;
        }
        throw new ArgumentException("Expected a nonnegative integer index.");
    }

    private static string OutputPath(object value)
    {
        ExpansionBudget.Reserve(value is object[] parts ? parts.Length : 1);
        return PathKey(value);
    }

    internal static bool TryFormatPathKey(object value, Span<char> destination, out int written, out string? fallback)
    {
        if (value is not object[] parts)
        {
            int single = Index(value);
            if (single.TryFormat(destination, out written, provider: CultureInfo.InvariantCulture))
            {
                fallback = null;
                return true;
            }
            fallback = Shapes.IndexString(single);
            return false;
        }

        if (parts.Length == 0) throw new ArgumentException("Expected a nonempty path such as [0, 2].");

        int pos = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            int component = Index(parts[i]);
            if (i > 0)
            {
                if (pos >= destination.Length)
                {
                    fallback = FormatRemaining(destination[..pos], parts, i, component);
                    written = 0;
                    return false;
                }
                destination[pos++] = ';';
            }
            if (!component.TryFormat(destination[pos..], out int chars, provider: CultureInfo.InvariantCulture))
            {
                // Roll back trailing ';' if we already wrote it before calling FormatRemaining.
                int prefixLen = i > 0 ? pos - 1 : pos;
                fallback = FormatRemaining(destination[..prefixLen], parts, i, component);
                written = 0;
                return false;
            }
            pos += chars;
        }
        written = pos;
        fallback = null;
        return true;

        static string FormatRemaining(ReadOnlySpan<char> prefix, object[] parts, int startIndex, int startComponent)
        {
            var sb = new StringBuilder(prefix.Length + (parts.Length - startIndex) * 4);
            sb.Append(prefix);
            if (startIndex > 0) sb.Append(';');
            sb.Append(startComponent.ToString(CultureInfo.InvariantCulture));
            for (int j = startIndex + 1; j < parts.Length; j++)
            {
                sb.Append(';');
                sb.Append(Index(parts[j]).ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    internal static string PathKey(object value)
    {
        if (value is not object[] parts)
            return Shapes.IndexString(Index(value));

        if (parts.Length == 0) throw new ArgumentException("Expected a nonempty path such as [0, 2].");
        if (parts.Length == 1) return Shapes.IndexString(Index(parts[0]));

        Span<char> buffer = stackalloc char[128];
        if (TryFormatPathKey(parts, buffer, out int written, out string? fallback))
            return new string(buffer[..written]);
        return fallback!;
    }

    internal static object[] Address(string key)
    {
        var span = key.AsSpan();
        int count = 1 + span.Count(';');
        ExpansionBudget.Reserve(count);
        var result = new object[count];
        int idx = 0;
        while (true)
        {
            int sep = span.IndexOf(';');
            var part = sep < 0 ? span : span[..sep];
            int val = 0;
            for (int i = 0; i < part.Length; i++)
                val = val * 10 + (part[i] - '0');
            result[idx++] = BoxIndex(val);
            if (sep < 0) break;
            span = span[(sep + 1)..];
        }
        return result;
    }

    private static Tree Simplify(Tree tree)
    {
        // Only strip through a shared separator. A path must keep at least its last component.
        int count = tree.Count;
        if (count == 0) return tree;
        var keys = tree.Paths.Keys;
        string first = keys[0];
        string last = keys[count - 1];
        int limit = Math.Min(first.Length, last.Length);
        int common = 0;
        while (common < limit && first[common] == last[common]) common++;
        if (common == 0) return tree;
        int start = first.AsSpan(0, common).LastIndexOf(';') + 1;
        if (start == 0) return tree;

        ExpansionBudget.Reserve(count);
        var stripped = new string[count];
        for (int i = 0; i < count; i++) stripped[i] = keys[i][start..];
        return Tree.FromSortedValid(stripped, tree.Values, tree.IsFlat);
    }
}
