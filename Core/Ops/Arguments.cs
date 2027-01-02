using System.Reflection;
using System.Runtime.CompilerServices;

namespace Slg;

/// <summary>One try at calling an operation. The first takes exact types only, the second also converts and
/// the last even makes a tree from a list.</summary>
internal struct Attempt(Units units, bool converts, bool trees = false)
{
    // Made for this call only, such as a Rhino curve for a circle.
    private List<IDisposable>? temporaries;

    internal readonly Units Units => units;
    internal readonly bool Converts => converts;
    internal readonly bool Trees => trees;

    internal void Keep(object made)
    {
        if (made is IDisposable temporary) (temporaries ??= []).Add(temporary);
    }

    internal void Release()
    {
        if (temporaries == null) return;
        foreach (var made in temporaries) made.Dispose();
        temporaries = null;
    }
}

/// <summary>Reads arguments of one type.</summary>
internal static class Arg<T>
{
    internal static readonly Reader<T> Reader = (Reader<T>)Slg.Reader.For(typeof(T));
    internal static Func<object, object?>? From { get; set; }
    internal static bool Shared { get; set; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Read(object value, ref Attempt attempt, out T result)
    {
        // Usually the value already has this type. Only a number needs another look.
        if (default(T) != null && value is T exact && (typeof(T) != typeof(double) || double.IsFinite((double)(object)exact)))
        {
            result = exact;
            return true;
        }
        return Reader.Read(value, ref attempt, out result);
    }

    /// <summary>Reads a value that is kept, such as the numbers a type is made from. Only the garbage collector
    /// knows when something converted for it ends.</summary>
    internal static bool Keep(object value, out T result)
    {
        var attempt = new Attempt(default, converts: true, trees: true);
        return Read(value, ref attempt, out result);
    }
}

/// <summary>Reads language values as one type of parameter.</summary>
internal abstract class Reader
{
    /// <summary>False when the value cannot fit. Looks no further than the first item of a list, so ruling
    /// out an overload costs little.</summary>
    internal abstract bool Suits(object value, bool converts);

    /// <summary>The boxed value as this type, or null when it does not fit. For compiled code, which keeps it
    /// for a whole loop. A list is read once per evaluation. Nothing disposes of what this converts.</summary>
    internal abstract object? Once(object value, bool converts);

    internal static object For(Type type)
    {
        if (type == typeof(double)) return new NumberReader();
        if (type == typeof(int)) return new WholeReader();
        if (type == typeof(object)) return new AnyReader();
        if (type == typeof(object[])) return new ItemsReader();
        if (type == typeof(Tree)) return new TreeReader();
        if (type == typeof(Value)) return new ValueReader();
        if (type.IsArray) return Make(typeof(ListReader<>), type.GetElementType()!);
        if (Nullable.GetUnderlyingType(type) is Type inner) return Make(typeof(OptionalReader<>), inner);
        if (typeof(Delegate).IsAssignableFrom(type)) return Make(typeof(FunctionReader<>), type);
        return Make(typeof(ItemReader<>), type);

        static object Make(Type reader, Type argument) => Activator.CreateInstance(reader.MakeGenericType(argument))!;
    }

    internal static Reader Of(Type type) => (Reader)typeof(Arg<>).MakeGenericType(type)
        .GetField(nameof(Arg<int>.Reader), BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
}

internal abstract class Reader<T> : Reader
{
    // A converted list must not pass for an exact one later.
    private sealed class Converted;

    internal abstract bool Read(object value, ref Attempt attempt, out T result);

    internal sealed override object? Once(object value, bool converts)
    {
        return value is object[] && !Arg<T>.Shared
            ? Derived.Of(value, converts ? typeof(Converted) : typeof(Reader<T>), Make) : Make(value);

        object? Make(object source)
        {
            var attempt = new Attempt(default, converts);
            return Read(source, ref attempt, out var result) ? result : null;
        }
    }
}

internal sealed class NumberReader : Reader<double>
{
    internal override bool Suits(object value, bool converts) => value is double or int or float or long;

    internal override bool Read(object value, ref Attempt attempt, out double result)
    {
        result = value switch { double d => d, int i => i, float f => f, long l => l, _ => double.NaN };
        if (double.IsFinite(result)) return true;
        return value is double or float ? throw new ArgumentException("Expected a finite number.") : false;
    }
}

internal sealed class WholeReader : Reader<int>
{
    internal override bool Suits(object value, bool converts) => Arg<double>.Reader.Suits(value, converts);

    internal override bool Read(object value, ref Attempt attempt, out int result)
    {
        bool whole = Arg<double>.Read(value, ref attempt, out double n) && n == Math.Truncate(n) && n is >= int.MinValue and <= int.MaxValue;
        result = whole ? (int)n : 0;
        return whole;
    }
}

/// <summary>One item of any type.</summary>
internal sealed class AnyReader : Reader<object>
{
    internal override bool Suits(object value, bool converts) => value is not (object[] or Tree);

    internal override bool Read(object value, ref Attempt attempt, out object result)
    {
        result = value;
        return Suits(value, false);
    }
}

/// <summary>A list of anything, as it is.</summary>
internal sealed class ItemsReader : Reader<object[]>
{
    internal override bool Suits(object value, bool converts) => value is object[] || converts && value is not Tree;

    internal override bool Read(object value, ref Attempt attempt, out object[] result)
    {
        result = value as object[] ?? [value];
        return Suits(value, attempt.Converts);
    }
}

internal sealed class ListReader<T> : Reader<T[]>
{
    internal override bool Suits(object value, bool converts) => value is object[] items
        ? items.Length == 0 || Arg<T>.Reader.Suits(items[0], converts)
        : converts && Arg<T>.Reader.Suits(value, converts);

    internal override bool Read(object value, ref Attempt attempt, out T[] result)
    {
        result = [];
        var items = value as object[];
        if (items == null)
        {
            // Grasshopper sends a list of one as a single item.
            if (!attempt.Converts) return false;
            items = [value];
        }
        if (items.Length == 0) return true;
        // Most lists of another type show it in their first item, before anything is copied.
        if (!Arg<T>.Read(items[0], ref attempt, out var first)) return false;
        var read = new T[items.Length];
        read[0] = first;
        for (int i = 1; i < read.Length; i++)
            if (!Arg<T>.Read(items[i], ref attempt, out read[i])) return false;
        result = read;
        return true;
    }
}

internal sealed class TreeReader : Reader<Tree>
{
    internal override bool Suits(object value, bool converts) => converts || value is Tree;

    internal override bool Read(object value, ref Attempt attempt, out Tree result)
    {
        bool fits = value is Tree || attempt.Trees;
        // The items of a tree can be lists. Only a plain list turns its rows into branches.
        result = fits ? TreeAccess.AsTree(value) : Tree.Empty;
        return fits;
    }
}

internal sealed class ValueReader : Reader<Value>
{
    internal override bool Suits(object value, bool converts) => true;

    internal override bool Read(object value, ref Attempt attempt, out Value result)
    {
        result = new(value);
        return true;
    }
}

internal sealed class OptionalReader<T> : Reader<T?> where T : struct
{
    internal override bool Suits(object value, bool converts) => Arg<T>.Reader.Suits(value, converts);

    internal override bool Read(object value, ref Attempt attempt, out T? result)
    {
        bool found = Arg<T>.Read(value, ref attempt, out var inner);
        result = found ? inner : null;
        return found;
    }
}

internal sealed class FunctionReader<T> : Reader<T> where T : Delegate
{
    internal override bool Suits(object value, bool converts) => value is Native or Raw;

    internal override bool Read(object value, ref Attempt attempt, out T result)
    {
        bool fits = Suits(value, false);
        result = fits ? Callback.Create<T>(value) : null!;
        return fits;
    }
}

internal sealed class ItemReader<T> : Reader<T>
{
    internal override bool Suits(object value, bool converts) => value is T || converts && Arg<T>.From != null;

    internal override bool Read(object value, ref Attempt attempt, out T result)
    {
        if (value is T exact) { result = exact; return true; }
        result = default!;
        if (!attempt.Converts || Arg<T>.From is not { } from
            || (Arg<T>.Shared ? Derived.Of(value, typeof(T), from) : from(value)) is not T made) return false;
        if (!Arg<T>.Shared) attempt.Keep(made);
        result = made;
        return true;
    }
}
