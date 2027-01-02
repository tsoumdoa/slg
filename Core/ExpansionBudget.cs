namespace Slg;

/// <summary>The script went over a limit that keeps Rhino responsive. try(...) never hides it, nor a stop with Esc.</summary>
internal sealed class LimitException(string message) : InvalidOperationException(message)
{
    internal static bool Caused(Exception? error)
    {
        for (; error != null; error = error.InnerException)
            if (error is LimitException or OperationCanceledException || error is AggregateException many && many.InnerExceptions.Any(Caused)) return true;
        return false;
    }
}

/// <summary>
/// Aggregate expansion limit for a synchronous evaluation, including host functions.
/// A re-entrant evaluation on the same thread shares its caller's allowance.
/// </summary>
public static class ExpansionBudget
{
    // Zero means outside evaluation. An exhausted allowance must stay active.
    [ThreadStatic] private static long remainingPlusOne;
    internal static long Remaining => remainingPlusOne - 1;
    internal static bool Active => remainingPlusOne != 0;
    internal const long Limit = 2_000_000;

    internal static Scope Enter()
    {
        if (remainingPlusOne != 0) return default;
        remainingPlusOne = Limit + 1;
        return new Scope(true);
    }

    internal readonly struct Scope(bool owner) : IDisposable
    {
        public void Dispose()
        {
            if (!owner) return;
            remainingPlusOne = 0;
            Derived.Clear();
        }
    }

    /// <summary>Count output slots before an operation expands a collection. The arrays that a typed operation
    /// returns are counted for it.</summary>
    public static void Reserve(long count)
    {
        if (remainingPlusOne == 0) return;
        Check(count);
        remainingPlusOne -= count;
    }

    internal static bool TryReserve(long count)
    {
        if (remainingPlusOne == 0) return true;
        if (count >= remainingPlusOne) return false;
        remainingPlusOne -= count;
        return true;
    }

    /// <summary>Run part of an evaluation on another thread and return what it reserved.</summary>
    internal static long Measure(long allowance, Action body)
    {
        long outer = remainingPlusOne;
        remainingPlusOne = allowance + 1;
        try
        {
            body();
            return allowance + 1 - remainingPlusOne;
        }
        finally { remainingPlusOne = outer; }
    }

    /// <summary>Refuse a count that no result can hold, before allocating for it.</summary>
    public static void Check(long count)
    {
        if (remainingPlusOne != 0 && (ulong)count >= (ulong)remainingPlusOne)
            throw new LimitException("Collection expansion budget exceeded (2,000,000 items per evaluation). Reduce list sizes or branch counts.");
    }
}
