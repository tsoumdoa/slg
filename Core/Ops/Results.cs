using System.Reflection;

namespace Slg;

/// <summary>Turns a typed result into a language value. Numbers must be finite and arrays become lists.</summary>
internal static class Result<T>
{
    internal static Func<T, bool>? Valid { get; set; }
    internal static Func<T, object>? To { get; set; }
    internal static Func<T, long>? Size { get; set; }
    private static readonly Func<T, object>? List = !typeof(T).IsArray ? null
        : typeof(T) == typeof(object[]) ? (Func<T, object>)(object)(Func<object[], object>)Result.Items
        : typeof(T) == typeof(object[][]) ? (Func<T, object>)(object)(Func<object[][], object>)Result.Rows
        : typeof(Result).GetMethod(nameof(Result.List), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typeof(T).GetElementType()!).CreateDelegate<Func<T, object>>();

    internal static object Box(T value)
    {
        // The compiler keeps only the line for the type at hand.
        if (typeof(T) == typeof(double))
            return double.IsFinite((double)(object)value!) ? value! : throw new ArgumentException("The result is not a finite number. Check the values.");
        if (typeof(T) == typeof(int)) return (double)(int)(object)value!;
        if (typeof(T) == typeof(Value)) return ((Value)(object)value!).Inner;
        if (value is null) throw new ArgumentException("No result for these values.");
        if (List is { } list) return list(value);
        if (!IsValid(value)) throw new ArgumentException("The result is not valid. Check the values.");
        if (Size is { } size) ExpansionBudget.Reserve(size(value));
        return To is { } to ? to(value) : value;
    }

    /// <summary>Boxing would give the same value. Compiled code then keeps it as it is.</summary>
    internal static bool IsValid(T value) => typeof(T) == typeof(double) ? double.IsFinite((double)(object)value!)
        : value is not null && (Valid is not { } valid || valid(value));
}

internal static class Result
{
    // Every list an operation returns counts toward the limit, whatever it holds.
    internal static object Items(object[] items)
    {
        ExpansionBudget.Reserve(items.Length);
        return items;
    }

    internal static object Rows(object[][] rows)
    {
        long count = rows.Length;
        foreach (var row in rows) count += row.Length;
        ExpansionBudget.Reserve(count);
        var output = new object[rows.Length];
        for (int i = 0; i < rows.Length; i++) output[i] = rows[i];
        return output;
    }

    internal static object List<T>(T[] items)
    {
        ExpansionBudget.Reserve(items.Length);
        var output = new object[items.Length];
        for (int i = 0; i < items.Length; i++) output[i] = Result<T>.Box(items[i]);
        return output;
    }
}
