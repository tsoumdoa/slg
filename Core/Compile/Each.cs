namespace Slg;

/// <summary>The loops of map, filter, fold and the like. They run compiled code where it pays off and give the
/// same results, in the same order and with the same errors, as calling the function item by item.</summary>
internal static class Each
{
    /// <summary>Call a function for every item and read what it returns. An error of an earlier item always
    /// comes first, whether the function or the reader reports it.</summary>
    /// <param name="read">Checks a result. Not needed when R is object.</param>
    /// <param name="check">The part of read that still matters for a result that is an R already.</param>
    internal static R[] Call<R>(object function, int count, Source a, Source? b, Func<object, object[], object> invoke,
        Func<object, R>? read = null, Action<R>? check = null)
    {
        if (count == 0) return [];
        var results = new R[count];
        int i = Callback.Find(function, count, a.Type, b?.Type) is { } code && (code.Result == typeof(R) || typeof(R) == typeof(object))
            ? RunCompiled(code, function, a, b, invoke, read, check, results) : 0;
        // A recursion can pass through here at every level, so this frame stays small.
        for (; i < count; i++) results[i] = One(function, a, b, i, invoke, read);
        return results;
    }

    private static R One<R>(object function, Source a, Source? b, int i, Func<object, object[], object> invoke, Func<object, R>? read)
    {
        var value = (function as Raw)?.Target is Runtime.Closure closure
            ? b == null ? closure.InterpretOne(a.At(i)) : closure.Interpret([a.At(i), b.At(i)])
            : invoke(function, b == null ? [a.At(i)] : [a.At(i), b.At(i)]);
        return read != null ? read(value) : (R)value;
    }

    // Compiled code for most items and the interpreter for those that need it.
    private static int RunCompiled<R>(Compiled code, object function, Source a, Source? b, Func<object, object[], object> invoke,
        Func<object, R>? read, Action<R>? check, R[] results)
    {
        int i = 0, checkedTo = 0;
        bool threads = code.Threads;
        Runtime.Active?.Charge(results.Length, code.Steps);
        while (true)
        {
            i = Run(code, a, b, i, results.Length, results, threads);
            if (read != null && (typeof(R) == typeof(object) || code.Result != typeof(R)))
                for (; checkedTo < i; checkedTo++) results[checkedTo] = read(results[checkedTo]!);
            else if (check != null)
                for (; checkedTo < i; checkedTo++) check(results[checkedTo]);
            if (i == results.Length) return i;
            results[i] = One(function, a, b, i, invoke, read);
            checkedTo = ++i;
            threads = false;
            if (i == results.Length) return i;
        }
    }

    internal static R[] Call<R>(object function, object[] items, Func<object, object[], object> invoke,
        Func<object, R>? read = null, Action<R>? check = null)
    {
        var source = new Source(items);
        if (read != null || (function as Raw)?.Target is not Runtime.Closure closure) return Call(function, items.Length, source, null, invoke, read, check);
        // Most interpreted loops. A recursion can pass through here at every level, so there is no method in between.
        // For a few items even looking for code would show.
        var results = new object[items.Length];
        int i = !closure.IsShort(items.Length) && items.Length > 0 && Callback.Find(function, items.Length, source.Type, null) is { } code
            ? RunCompiled(code, function, source, null, invoke, null, null, results) : 0;
        for (; i < items.Length; i++) results[i] = closure.InterpretOne(items[i]);
        return (R[])(object)results;
    }

    /// <summary>The items whose flag is true.</summary>
    internal static object[] Keep(object[] items, bool[] flags)
    {
        int count = 0;
        foreach (bool flag in flags) if (flag) count++;
        if (count == 0) return [];
        var kept = new object[count];
        for (int i = 0, k = 0; i < flags.Length; i++) if (flags[i]) kept[k++] = items[i];
        return kept;
    }

    /// <summary>All results, or null as soon as one item needs the interpreter.</summary>
    internal static R[]? TryCall<R>(object function, object[] items)
    {
        var source = new Source(items);
        if (Callback.Find(function, items.Length, source.Type, null) is not { } code || code.Result != typeof(R)) return null;
        Runtime.Active?.Charge(items.Length, code.Steps);
        var results = new R[items.Length];
        return Run(code, source, null, 0, items.Length, results, code.Threads) == items.Length ? results : null;
    }

    // Rows of a grid and branches of a tree are often short, so they take the direct way.
    private static int Run(Compiled code, Source a, Source? b, int start, int count, Array results, bool threads) =>
        (long)(count - start) * code.Steps < Work.Worthwhile ? code.Run(a, b, start, count, results)
            : RunInPortions(code, a, b, start, count, results, threads);

    private static int RunInPortions(Compiled code, Source a, Source? b, int start, int count, Array results, bool threads)
    {
        int failed = count;
        Work.For(count - start, code.Steps, (from, to) =>
        {
            if (from + start > Volatile.Read(ref failed)) return;
            int end = code.Run(a, b, from + start, to + start, results);
            if (end == to + start) return;
            int known;
            while (end < (known = Volatile.Read(ref failed)) && Interlocked.CompareExchange(ref failed, end, known) != known) { }
        }, threads);
        return failed;
    }

    /// <summary>Pass the result for one item on to the next.</summary>
    /// <param name="states">Receives every state after the first, when given.</param>
    internal static object Fold(object function, object[] items, object state, object[]? states, Func<object, object[], object> invoke)
    {
        int i = 0;
        while (i < items.Length)
        {
            if (Callback.Find(function, items.Length - i, state.GetType(), items[i].GetType()) is { } code)
            {
                int start = i, end = i + Work.PortionOf(items.Length - i, code.Steps);
                i = code.Fold(ref state, items, i, end, states);
                Runtime.Active?.Charge(i - start, code.Steps);
                Runtime.Active?.Poll();
                if (i == end) continue;
            }
            state = (function as Raw)?.Target is Runtime.Closure closure ? closure.Interpret([state, items[i]]) : invoke(function, [state, items[i]]);
            if (states != null) states[i + 1] = state;
            i++;
        }
        return state;
    }
}
