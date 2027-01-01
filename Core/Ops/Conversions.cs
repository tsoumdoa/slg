using System.Collections.Concurrent;
using System.Reflection;

namespace Slg;

/// <summary>Reads language values as the types an operation declares, and wraps its results.</summary>
public static class Conversions
{
    private static readonly ConcurrentDictionary<Type, string> Names = new()
    {
        [typeof(double)] = "Number", [typeof(float)] = "Number", [typeof(long)] = "Number", [typeof(int)] = "Number",
        [typeof(bool)] = "Boolean", [typeof(string)] = "Text", [typeof(Tree)] = "Tree", [typeof(System.Drawing.Color)] = "Color"
    };

    // Other types each name accepts, for completion and inference.
    private static readonly ConcurrentDictionary<string, string[]> Converted = new(StringComparer.Ordinal);

    /// <summary>Name a host type and describe how values become and leave it.</summary>
    /// <param name="name">Its SLG type.</param>
    /// <param name="also">Other SLG types that users expect to work in its place, such as a Line where a
    /// Curve is needed. An exact type always wins over a converted one.</param>
    /// <param name="from">Converts those types and returns null for everything else.</param>
    /// <param name="shared">Convert each value once per evaluation and keep the result, instead of disposing of
    /// it after the call. A type named "Point[]" receives the whole list, so it can hold a search tree.</param>
    /// <param name="to">The language value of a result, when it differs from the typed one.</param>
    /// <param name="valid">Rejects results such as a point at infinity.</param>
    public static void Register<T>(string name, string also = "", Func<object, object?>? from = null, bool shared = false,
        Func<T, object>? to = null, Func<T, bool>? valid = null)
    {
        Names[typeof(T)] = name;
        if (also.Length > 0) Converted[name] = also.Split(' ');
        Arg<T>.From = from;
        Arg<T>.Shared = shared;
        Result<T>.To = to;
        Result<T>.Valid = valid;
    }

    private static readonly ConcurrentDictionary<(Type, Type), Delegate> Typed = new();

    /// <summary>Let a value type work in place of another, such as a Point where a Vector is needed. Compiled
    /// callbacks convert without boxing. Register both types first.</summary>
    public static void Convert<TFrom, T>(Func<TFrom, T> convert) where TFrom : struct where T : struct
    {
        Typed[(typeof(TFrom), typeof(T))] = convert;
        var others = Arg<T>.From;
        Arg<T>.From = v => v is TFrom value ? convert(value) : others?.Invoke(v);
        string name = NameOf(typeof(T)), from = NameOf(typeof(TFrom));
        Converted[name] = [.. Converted.GetValueOrDefault(name, []), from];
    }

    internal static Delegate? Direct(Type from, Type to) => Typed.GetValueOrDefault((from, to));

    /// <summary>Everything registered for a type, for code that only knows it at run time.</summary>
    internal sealed record Rule(Func<object, object?>? From, Delegate? To, Delegate? Valid, Delegate Box);

    internal static Rule Rules(Type type) =>
        (Rule)typeof(Conversions).GetMethod(nameof(RulesOf), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type).Invoke(null, null)!;

    private static Rule RulesOf<T>() => new(Arg<T>.From, Result<T>.To, Result<T>.Valid, Result<T>.Box);

    internal static bool CanConvert(Type from, Type to) => Rules(to).From != null && Score(NameOf(from), NameOf(to)) > 0;

    /// <summary>2 for the same type, 1 when it converts, otherwise -1.</summary>
    internal static int Score(string actual, string expected) => actual == expected ? 2
        : Converted.TryGetValue(expected, out var others) && Array.IndexOf(others, actual) >= 0 ? 1 : -1;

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

/// <summary>Reads one argument. The first pass asks for exact types, the second allows conversions.</summary>
internal static class Arg<T>
{
    internal delegate bool Reader(object value, bool convert, out T result);
    internal static readonly Reader Read = (Reader)Arg.Create(typeof(T), typeof(Reader));
    internal static Func<object, object?>? From { get; set; }
    internal static bool Shared;
}

internal static class Arg
{
    private delegate bool BoxedReader(object value, bool convert, out object? result);
    private static readonly ConcurrentDictionary<Type, BoxedReader> Readers = new();

    /// <summary>Read a value as a type that is only known at run time. Lists are read once per evaluation.</summary>
    internal static bool TryRead(Type type, object value, bool convert, out object? result) => Readers.GetOrAdd(type, static t =>
        typeof(Arg).GetMethod(nameof(Boxed), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(t).CreateDelegate<BoxedReader>())
        (value, convert, out result);

    // A converted list must not pass for an exact one later.
    private sealed class Loose<T>;

    private static bool Boxed<T>(object value, bool convert, out object? result)
    {
        result = value is object[] && !Arg<T>.Shared
            ? Derived.Of(value, convert ? typeof(Loose<T>) : typeof(Arg<T>), v => Arg<T>.Read(v, convert, out var read) ? read : null)
            : Arg<T>.Read(value, convert, out var one) ? one : null;
        return result != null;
    }

    internal static Delegate Create(Type type, Type reader)
    {
        string method = type == typeof(double) ? nameof(Number)
            : type == typeof(int) ? nameof(Whole)
            : type == typeof(Tree) ? nameof(AsTree) : "";
        if (method.Length > 0) return Bind(method, null);
        if (type.IsArray) return Bind(nameof(List), type.GetElementType());
        if (Nullable.GetUnderlyingType(type) is Type inner) return Bind(nameof(Optional), inner);
        if (typeof(Delegate).IsAssignableFrom(type)) return Bind(nameof(Function), type);
        return Bind(nameof(Plain), type);

        Delegate Bind(string name, Type? argument)
        {
            var target = typeof(Arg).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
            return Delegate.CreateDelegate(reader, argument == null ? target : target.MakeGenericMethod(argument));
        }
    }

    private static bool Number(object value, bool convert, out double result)
    {
        result = value switch { double d => d, int i => i, float f => f, long l => l, _ => double.NaN };
        if (double.IsFinite(result)) return true;
        return value is double or float ? throw new ArgumentException("Expected a finite number.") : false;
    }

    private static bool Whole(object value, bool convert, out int result)
    {
        result = 0;
        if (!Number(value, convert, out double n) || n != Math.Truncate(n) || Math.Abs(n) > int.MaxValue) return false;
        result = (int)n;
        return true;
    }

    private static bool AsTree(object value, bool convert, out Tree result)
    {
        result = Shapes.ToTree(value);
        return true;
    }

    private static bool Optional<T>(object value, bool convert, out T? result) where T : struct
    {
        bool found = Arg<T>.Read(value, convert, out var inner);
        result = found ? inner : null;
        return found;
    }

    private static bool List<T>(object value, bool convert, out T[] result)
    {
        // Grasshopper sends a list of one as a single item.
        var items = value as object[] ?? [value];
        if (items is T[] whole && typeof(T) == typeof(object)) { result = whole; return true; }
        result = new T[items.Length];
        for (int i = 0; i < items.Length; i++)
            if (!Arg<T>.Read(items[i], convert, out result[i])) return false;
        return true;
    }

    private static bool Function<T>(object value, bool convert, out T result) where T : Delegate
    {
        result = value is Native or Raw ? Callback.Create<T>(value) : null!;
        return result != null;
    }

    private static bool Plain<T>(object value, bool convert, out T result)
    {
        if (value is T exact) { result = exact; return true; }
        if (convert && Arg<T>.From is { } from
            && (Arg<T>.Shared ? Derived.Of(value, typeof(T), from) : from(value)) is T converted)
        {
            result = converted;
            return true;
        }
        result = default!;
        return false;
    }

    // A conversion can materialize a temporary, such as a curve for a circle. Dispose it after the call.
    internal static void Release<T>(T value, object original)
    {
        if (value is IDisposable single) { if (!ReferenceEquals(single, original)) single.Dispose(); }
        else if (value is IDisposable[] many)
        {
            var items = original as object[];
            for (int i = 0; i < many.Length; i++)
                if (!ReferenceEquals(many[i], items != null ? items[i] : original)) many[i]?.Dispose();
        }
    }
}

/// <summary>Wraps a typed result: numbers must be finite, arrays become lists.</summary>
internal static class Result<T>
{
    internal static Func<T, bool>? Valid { get; set; }
    internal static Func<T, object>? To { get; set; }
    internal static readonly Func<T, object> Box = Create();

    private static Func<T, object> Create()
    {
        if (typeof(T) == typeof(double)) return (Func<T, object>)(object)(Func<double, object>)Result.Number;
        if (typeof(T) == typeof(int)) return (Func<T, object>)(object)(Func<int, object>)(n => (double)n);
        if (typeof(T).IsArray && typeof(T) != typeof(object[]))
            return typeof(Result).GetMethod(nameof(Result.List), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(typeof(T).GetElementType()!).CreateDelegate<Func<T, object>>();
        return static value => value is null ? throw new ArgumentException("No result for these values.")
            : Valid?.Invoke(value) == false ? throw new ArgumentException("The result is not valid. Check the values.")
            : To?.Invoke(value) ?? value;
    }
}

internal static class Result
{
    internal static object Number(double n) => double.IsFinite(n) ? n
        : throw new ArgumentException("The result is not a finite number. Check the values.");

    internal static object List<T>(T[] items)
    {
        ExpansionBudget.Reserve(items.Length);
        var output = new object[items.Length];
        for (int i = 0; i < items.Length; i++) output[i] = Result<T>.Box(items[i]);
        return output;
    }
}
