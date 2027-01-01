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

    internal sealed class Store() : ConcurrentDictionary<Key, object>(1, 31);

    [ThreadStatic] private static Store? current;

    // Outside an evaluation nothing would end the life of a store.
    internal static Store? Current => current ??= ExpansionBudget.Active ? new Store() : null;

    /// <summary>Make a T from this source, or return the one made earlier. Null is not remembered.</summary>
    public static T? Of<T>(object source, Func<object, T?> make) where T : class => (T?)Of(source, typeof(T), make);

    internal static object? Of(object source, Type type, Func<object, object?> make)
    {
        if (Current is not { } store) return make(source);
        var key = new Key(source, type);
        if (store.TryGetValue(key, out var value)) return value;
        // Several threads can ask for the same tree at once. Build it once.
        lock (store)
        {
            if (store.TryGetValue(key, out value)) return value;
            value = make(source);
            if (value != null) store[key] = value;
            return value;
        }
    }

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
