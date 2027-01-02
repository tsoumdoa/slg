using System.Runtime.ExceptionServices;

namespace Slg;

/// <summary>Spreads independent work over the processor's cores.</summary>
public static class Work
{
    // With fewer simple steps, about 0.2 ms, starting the threads costs more than it saves.
    internal const long Worthwhile = 200_000;
    // About a millisecond. Between such portions the evaluation can stop.
    private const int Portion = 1_000_000;

    // What one thread used while it helps an evaluation.
    private sealed class Worker { internal long Calls; }

    [ThreadStatic] private static Worker? worker;

    /// <summary>This thread only helps an evaluation, so it cannot use the interpreter.</summary>
    internal static bool OnWorker => worker != null;

    /// <summary>Count a call of a compiled function here, or return false on the thread of the evaluation.</summary>
    internal static bool Count()
    {
        if (worker is not { } w) return false;
        w.Calls++;
        return true;
    }

    /// <summary>Call body(from, to) until every index below count is done. The body only writes to the slots
    /// of its own range, so the number of threads never changes a result.</summary>
    /// <param name="cost">Rough number of simple steps for one index, such as 10 for a distance.</param>
    /// <param name="callbacks">Language functions the body calls. One that needs the interpreter keeps all
    /// of the work on the calling thread.</param>
    public static void For(int count, int cost, Action<int, int> body, params Delegate[] callbacks) =>
        For(count, cost, body, Array.TrueForAll(callbacks, Callback.IsCompiled));

    internal static void For(int count, int cost, Action<int, int> body, bool threads)
    {
        if (count <= 0) return;
        int portion = PortionOf(count, cost);
        // Two chunks for each core measured best. Long work has more of them, so that it can stop in between.
        if (threads && count > 1 && (long)count * cost >= Worthwhile && Environment.ProcessorCount > 1
            && Spread(count, Math.Min(count, Math.Max(2 * Environment.ProcessorCount, count / portion)), body)) return;
        for (int from = 0; from < count; from += portion)
        {
            body(from, Math.Min(count, from + portion));
            Runtime.Active?.Poll();
        }
    }

    /// <summary>How many indices take about a millisecond.</summary>
    internal static int PortionOf(int count, int cost) => Math.Clamp(Portion / Math.Max(1, cost), 1, count);

    // False when the work has to be repeated in order, so the first failing index reports its error whatever
    // the timing was.
    private static bool Spread(int count, int chunks, Action<int, int> body)
    {
        var known = Derived.Current;
        var evaluation = Runtime.Active;
        long allowance = ExpansionBudget.Remaining, calls = 0, reserved = 0;
        try
        {
            Parallel.For(0, chunks, chunk =>
            {
                var (outer, self) = (worker, new Worker());
                worker = self;
                try { Interlocked.Add(ref reserved, ExpansionBudget.Measure(allowance, () =>
                    Derived.With(known, body, Start(chunk), Start(chunk + 1)))); }
                finally { worker = outer; }
                Interlocked.Add(ref calls, self.Calls);
                if (evaluation != null && Runtime.Active == evaluation) evaluation.Poll();
            });
        }
        catch (AggregateException e)
        {
            if (e.Flatten().InnerExceptions.FirstOrDefault(x => x is OperationCanceledException) is { } stopped)
                ExceptionDispatchInfo.Throw(stopped);
            return false;
        }
        if (!ExpansionBudget.TryReserve(reserved)) return false;
        if (worker != null) worker.Calls += calls;
        else evaluation?.Charge(calls);
        return true;

        int Start(int chunk) => (int)((long)count * chunk / chunks);
    }
}
