using System.Collections.Concurrent;

namespace Slg;

/// <summary>Spreads independent work over the processor's cores.</summary>
public static class Work
{
    // With fewer simple steps, starting the threads costs more than it saves.
    private const long Worthwhile = 50_000;

    /// <summary>Call body(from, to) until every index below count is done. The body only writes to the slots
    /// of its own range, so the number of threads never changes a result.</summary>
    /// <param name="cost">Rough number of simple steps for one index, such as 10 for a distance.</param>
    /// <param name="callbacks">Language functions the body calls. One that needs the interpreter keeps all
    /// of the work on the calling thread.</param>
    /// <remarks>Call ExpansionBudget.Reserve before this. The budget does not follow to other threads.</remarks>
    public static void For(int count, int cost, Action<int, int> body, params Delegate[] callbacks)
    {
        if (count <= 0) return;
        if (count == 1 || (long)count * cost < Worthwhile || Environment.ProcessorCount == 1
            || !Array.TrueForAll(callbacks, Callback.IsCompiled))
        {
            body(0, count);
            return;
        }
        int size = Math.Max(1, count / (8 * Environment.ProcessorCount));
        var known = Derived.Current;
        try { Parallel.ForEach(Partitioner.Create(0, count, size), r => Derived.With(known, body, r.Item1, r.Item2)); }
        catch (AggregateException)
        {
            // Repeat in order, so the first failing index reports its error whatever the timing was.
            body(0, count);
            throw;
        }
    }
}
