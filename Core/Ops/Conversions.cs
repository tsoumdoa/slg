using System.Collections.Concurrent;

namespace Slg;

/// <summary>Names the types that operations declare and says which of them convert into each other.</summary>
public static class Conversions
{
    private static readonly ConcurrentDictionary<Type, string> Names = new()
    {
        [typeof(double)] = "Number", [typeof(float)] = "Number", [typeof(long)] = "Number", [typeof(int)] = "Number",
        [typeof(bool)] = "Boolean", [typeof(string)] = "Text", [typeof(Tree)] = "Tree", [typeof(System.Drawing.Color)] = "Color"
    };

    // Other types each name accepts.
    private static readonly ConcurrentDictionary<string, string[]> Converted = new(StringComparer.Ordinal);

    /// <summary>Name a host type and describe how values become and leave it.</summary>
    /// <param name="name">Its SLG type.</param>
    /// <param name="also">Other SLG types that users expect to work in its place, such as a Line where a
    /// Curve is needed. An exact type always wins over a converted one.</param>
    /// <param name="from">Converts those types and returns null for everything else. Compiled callbacks and the
    /// editor only know the names, so list every type that it takes.</param>
    /// <param name="shared">Convert each value once per evaluation and keep the result, instead of disposing of
    /// it after the call. A type named "Point[]" receives the whole list, so it can hold a search tree.</param>
    /// <param name="to">The language value of a result, when it differs from the typed one.</param>
    /// <param name="valid">Rejects results such as a point at infinity.</param>
    /// <param name="size">How many items a result holds, such as the corners of a polyline. They count toward the
    /// evaluation budget like the items of a list.</param>
    public static void Register<T>(string name, string also = "", Func<object, object?>? from = null, bool shared = false,
        Func<T, object>? to = null, Func<T, bool>? valid = null, Func<T, long>? size = null)
    {
        Names[typeof(T)] = name;
        if (also.Length > 0) Accept(name, also.Split(' '));
        Arg<T>.From = from;
        Arg<T>.Shared = shared;
        Result<T>.To = to;
        Result<T>.Valid = valid;
        Result<T>.Size = size;
    }

    private static readonly ConcurrentDictionary<(Type, Type), Delegate> Direct = new();

    /// <summary>Let a value type work in place of another, such as a Point where a Vector is needed. Compiled
    /// callbacks convert without boxing. Register both types first.</summary>
    public static void Convert<TFrom, T>(Func<TFrom, T> convert) where TFrom : struct where T : struct
    {
        Direct[(typeof(TFrom), typeof(T))] = convert;
        var others = Arg<T>.From;
        Arg<T>.From = v => v is TFrom value ? convert(value) : others?.Invoke(v);
        string name = NameOf(typeof(T));
        Accept(name, [.. Converted.GetValueOrDefault(name, []), NameOf(typeof(TFrom))]);
    }

    /// <summary>The function given to Convert for these types.</summary>
    internal static Delegate? Between(Type from, Type to) => Direct.GetValueOrDefault((from, to));

    internal static void Accept(string name, string[] others) => Converted[name] = others;

    /// <summary>The types each SLG type accepts in its place, in a fixed order.</summary>
    internal static IEnumerable<KeyValuePair<string, string[]>> All => Converted.Where(c => Editing.IsType(c.Key)).OrderBy(c => c.Key, StringComparer.Ordinal);

    /// <summary>2 for the same type, 1 when it converts, otherwise -1.</summary>
    internal static int Score(string actual, string expected) => actual == expected ? 2
        : Converted.TryGetValue(expected, out var others) && Array.IndexOf(others, actual) >= 0 ? 1 : -1;

    /// <summary>Whether a parameter of this type takes values of that SLG type. Its name can list several, such
    /// as "Point|Plane".</summary>
    internal static bool Takes(Type parameter, string actual) => Array.Exists(NameOf(parameter).Split('|'), leaf => Score(actual, leaf) > 0);

    /// <summary>The SLG name of a type: "Point", "Number[]" or "Point -> Number".</summary>
    internal static string NameOf(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is Type inner) return NameOf(inner);
        if (type.IsArray) return NameOf(type.GetElementType()!) + "[]";
        if (typeof(Delegate).IsAssignableFrom(type))
        {
            var call = type.GetMethod("Invoke")!;
            var from = call.GetParameters().Select(p => NameOf(p.ParameterType)).ToArray();
            return (from.Length == 1 ? from[0] : $"({string.Join(", ", from)})") + " -> " + NameOf(call.ReturnType);
        }
        for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            if (Names.TryGetValue(t, out var name)) return name;
        // An unnamed type is a type variable. Object, the usual one, reads as Item.
        return type == typeof(object) ? "Item" : type.Name;
    }

    internal static string KindOf(object value) => value switch
    {
        object[] => "List",
        Native or Raw => "Function",
        _ => NameOf(value.GetType())
    };
}

/// <summary>What matching needs to know about an argument: the type of its first item, its list levels,
/// whether a tree holds them and how many lists hold a tree. Each branch of a tree is a list. An empty type is
/// unknown.</summary>
internal readonly record struct ArgumentKind(string Type, int Rank = 0, bool IsTree = false, int Outside = 0)
{
    internal static ArgumentKind Of(object value)
    {
        string type = "";
        int outside = -1, rank = Levels(value, 0);
        return new(type, rank, value is Tree, Math.Max(0, outside));

        int Levels(object item, int depth)
        {
            if (item is object[] items) return 1 + Deepest(items, depth);
            if (item is Tree tree)
            {
                if (outside < 0) outside = depth;
                int deepest = 0;
                foreach (var branch in tree.Values) deepest = Math.Max(deepest, Deepest(branch, depth));
                return 1 + deepest;
            }
            if (type.Length == 0) type = Conversions.KindOf(item);
            return 0;
        }

        int Deepest(object[] items, int depth)
        {
            Shapes.CheckDepth(depth);
            int deepest = 0;
            foreach (var item in items)
                if (type.Length == 0 || item is object[] or Tree) deepest = Math.Max(deepest, Levels(item, depth + 1));
            return deepest;
        }
    }
}
