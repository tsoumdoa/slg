using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Slg;

/// <summary>Remembers what was made from a value until the evaluation ends, such as the search tree for a
/// list of points that a callback queries for every item. The host may edit its data between solves, so
/// nothing is kept longer.</summary>
public static class Derived
{
    internal readonly record struct Key(object Source, Type Type)
    {
        public bool Equals(Key other) => ReferenceEquals(Source, other.Source) && Type == other.Type;
        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Source), Type);
    }

    internal sealed class Store() : ConcurrentDictionary<Key, Lazy<object?>>(1, 31);

    [ThreadStatic] private static Store? current;

    // Outside an evaluation nothing would end the life of a store.
    internal static Store? Current => current ??= ExpansionBudget.Active ? new Store() : null;

    /// <summary>Make a T from this source, or return what was made earlier, even when that is null. Making it
    /// can ask for other values and use other threads.</summary>
    public static T? Of<T>(object source, Func<object, T?> make) where T : class => (T?)Of(source, typeof(T), make);

    // Each value has its own lock, so threads only wait for one that is already being made.
    internal static object? Of(object source, Type type, Func<object, object?> make) => Current is not { } store ? make(source)
        : store.GetOrAdd(new(source, type), static (key, make) => new(() => make(key.Source)), make).Value;

    /// <summary>Run part of an evaluation on another thread with what it already knows.</summary>
    internal static void With(Store? store, Action<int, int> body, int from, int to)
    {
        var previous = current;
        current = store;
        try { body(from, to); }
        finally { current = previous; }
    }

    internal static void Clear() => current = null;
}
