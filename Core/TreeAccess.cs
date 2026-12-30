using System.Globalization;

namespace Slg;

/// <summary>Branch addresses are numeric lists in SLG. Keep the original paths until explicitly remapped.</summary>
public static class TreeAccess
{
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
                return filter
                    ? items.Where((item, i) => Predicate(invoke(args[1], [item, (double)i]), "filter_index")).ToArray()
                    : items.Select((item, i) => invoke(args[1], [item, (double)i])).ToArray();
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
            return result.ToArray();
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
        Add("filter_branches", 2, args => new Tree(Branches(args[0]).Where(b =>
            Predicate(invoke(args[1], [b.Value, Address(b.Key)]), "filter_branches"))));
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
            return new Tree(paths.Select((path, i) => KeyValuePair.Create(OutputPath(path), Items(values[i]))));
        });
        Add("repath", 2, args => new Tree(Branches(args[0]).Select(b =>
            KeyValuePair.Create(OutputPath(invoke(args[1], [Address(b.Key)])), b.Value))));
        Add("simplify", 1, args => Simplify(AsTree(args[0])));
    }

    // Binary list operations broadcast a plain list to every branch, but
    // two trees must agree on all addresses, including empty branches.
    private static object Combine(object[] args, bool zip)
    {
        object[] Join(object[] left, object[] right, string path = "")
        {
            if (!zip)
            {
                ExpansionBudget.Reserve((long)left.Length + right.Length);
                return [.. left, .. right];
            }
            if (left.Length != right.Length)
                throw new ArgumentException($"zip requires equal lengths{path}, received {left.Length} and {right.Length}. Use shortest or longest to match uneven lists.");
            ExpansionBudget.Reserve(3L * left.Length);
            var result = new object[left.Length];
            for (int i = 0; i < result.Length; i++) result[i] = new object[] { left[i], right[i] };
            return result;
        }

        var a = args[0] as Tree;
        var b = args[1] as Tree;
        if (a == null && b == null) return Join(Items(args[0]), Items(args[1]));
        if (a != null && b != null)
        {
            foreach (var path in a.Branches.Keys)
                if (!b.Branches.ContainsKey(path)) throw new ArgumentException($"Missing right branch {{{path}}}.");
            foreach (var path in b.Branches.Keys)
                if (!a.Branches.ContainsKey(path)) throw new ArgumentException($"Missing left branch {{{path}}}.");
        }
        return (a ?? b!).MapBranches((path, _) =>
            Join(a?.Branches[path] ?? Items(args[0]), b?.Branches[path] ?? Items(args[1]), $" at {{{path}}}"));
    }

    private static object[] Items(object value) => value as object[] ?? [value];

    // Existing addresses are authoritative. A list stored as an item (e.g. a
    // zipped pair) becomes a child path only on explicit tree() conversion or
    // host output. Plain lists still acquire addresses by normal conversion.
    internal static Tree AsTree(object value) => value as Tree ?? Shapes.ToTree(value);

    private static IReadOnlyDictionary<string, object[]> Branches(object value) => AsTree(value).Branches;

    internal static (string Path, object[] Items) ExactBranch(object value, object path)
    {
        var key = PathKey(path);
        if (!Branches(value).TryGetValue(key, out var items))
            throw new ArgumentException($"Missing branch {{{key}}}.");
        return (key, items);
    }

    private static bool Predicate(object value, string function) => value is bool b ? b
        : throw new ArgumentException($"{function} expects a boolean predicate.");

    private static int Index(object value)
    {
        if (value is int or long or double or float)
        {
            double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (number is >= 0 and <= int.MaxValue && number == Math.Truncate(number)) return (int)number;
        }
        throw new ArgumentException("Expected a nonnegative integer index.");
    }

    private static string OutputPath(object value)
    {
        ExpansionBudget.Reserve(value is object[] parts ? parts.Length : 1);
        return PathKey(value);
    }

    internal static string PathKey(object value)
    {
        var parts = Items(value);
        if (parts.Length == 0) throw new ArgumentException("Expected a nonempty path such as [0, 2].");
        return string.Join(";", parts.Select(x => Index(x).ToString(CultureInfo.InvariantCulture)));
    }

    internal static object[] Address(string key)
    {
        ExpansionBudget.Reserve(1L + key.AsSpan().Count(';'));
        return key.Split(';').Select(x => (object)double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
    }

    private static Tree Simplify(Tree tree)
    {
        // Only strip through a shared separator. A path must keep at least its last component.
        if (tree.Branches.Count == 0) return tree;
        string first = tree.Branches.Keys.First();
        int length = first.Length;
        foreach (string path in tree.Branches.Keys)
        {
            int i = 0;
            while (i < length && i < path.Length && first[i] == path[i]) i++;
            length = i;
            if (length == 0) return tree;
        }
        int start = first.AsSpan(0, length).LastIndexOf(';') + 1;
        return start == 0 ? tree :
            new Tree(tree.Branches.Select(b => KeyValuePair.Create(b.Key[start..], b.Value)));
    }
}
