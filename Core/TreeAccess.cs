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

        Add("map_index", 2, args => Indexed(args, false));
        Add("filter_index", 2, args => Indexed(args, true));
        Add("map_branches", 2, args => (args[0] as Tree ?? Shapes.ToTree(args[0])).MapBranches(
            (path, items) => Items(invoke(args[1], [items, Address(path)]))));
        Add("filter_branches", 2, args => new Tree(Branches(args[0]).Where(b =>
            Predicate(invoke(args[1], [b.Value, Address(b.Key)]), "filter_branches"))));
        Add("item_at", 3, args =>
        {
            var branches = Branches(args[0]);
            var key = PathKey(args[1]);
            if (!branches.TryGetValue(key, out var items))
                throw new ArgumentException($"Missing branch {{{key}}}.");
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
        Add("simplify", 1, args => Simplify(args[0] as Tree ?? Shapes.ToTree(args[0])));
    }

    private static object[] Items(object value) => value as object[] ?? [value];

    private static IReadOnlyDictionary<string, object[]> Branches(object value) =>
        (value as Tree ?? Shapes.ToTree(value)).Branches;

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
