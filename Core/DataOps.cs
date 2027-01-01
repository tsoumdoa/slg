using System.Globalization;

namespace Slg;

public static class DataOps
{
    // Native functions participate in normal recursive scalar matching.
    // Raw collection functions consume one whole branch per call.
    // Stateless ops are shared across all evaluations to avoid per-solve closure churn.
    private static readonly KeyValuePair<string, object>[] StaticOps =
    [
        Collect("first", 1, (b, _) => b.Length == 0 ? b : b[0]),
        Collect("last", 1, (b, _) => b.Length == 0 ? b : b[^1]),
        Collect("drop", 2, (b, a) =>
        {
            int skip = Math.Min(b.Length, Count(Single(a[1]), int.MaxValue));
            ExpansionBudget.Reserve(b.Length - skip);
            return b[skip..];
        }),
        Collect("all", 1, (b, _) => b.Select(Flag).Aggregate(true, (x, y) => x && y)),
        Collect("any", 1, (b, _) => b.Select(Flag).Aggregate(false, (x, y) => x || y)),
        Collect("dispatch", 2, (b, a) => Partition(b, a[1], null, false)),
        Collect("mask", 2, (b, a) => Partition(b, a[1], null, true)),

        Scalar("text", 1, a => Format(a[0])),
        Scalar("number", 1, a => double.TryParse(Text(a[0]), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
            ? Finite(n) : throw new ArgumentException("Expected text containing a number.")),
        Scalar("upper", 1, a => Text(a[0]).ToUpperInvariant()),
        Scalar("lower", 1, a => Text(a[0]).ToLowerInvariant()),
        Scalar("split", 2, a =>
        {
            string text = Text(a[0]), sep = Text(a[1]);
            if (sep.Length == 0) throw new ArgumentException("Expected a nonempty separator.");
            ExpansionBudget.Reserve(1L + text.AsSpan().Count(sep.AsSpan()));
            return text.Split(sep, StringSplitOptions.None).Cast<object>().ToArray();
        }),
        Collect("join", 2, (b, a) => string.Join(Text(Single(a[1])), b.Select(Format))),
    ];

    internal static Instance Register(Dictionary<string, object> globals, Func<object, object[], object> invoke)
    {
        foreach (var (name, op) in StaticOps) globals.TryAdd(name, op);
        var state = new Instance(invoke);
        globals.TryAdd("series", (Native)state.SeriesOp);
        globals.TryAdd("range", (Native)state.RangeOp);
        globals.TryAdd("indices", (Raw)state.IndicesOp);
        globals.TryAdd("partition", (Raw)state.PartitionOp);
        globals.TryAdd("min_by", (Raw)state.MinByOp);
        globals.TryAdd("max_by", (Raw)state.MaxByOp);
        globals.TryAdd("sum_by", (Raw)state.SumByOp);
        globals.TryAdd("tabulate", (Raw)state.TabulateOp);
        globals.TryAdd("grid", (Raw)state.GridOp);
        globals.TryAdd("filter_map", (Raw)state.FilterMapOp);
        return state;
    }

    private static KeyValuePair<string, object> Scalar(string name, int count, Native f) =>
        new(name, (Native)(a => a.Length == count ? f(a) : throw Arity(count)));

    private static KeyValuePair<string, object> Collect(string name, int count, Func<object[], object[], object> f) =>
        new(name, (Raw)(a => a.Length == count ? Across(a, f) : throw Arity(count)));

    internal sealed class Instance(Func<object, object[], object> invoke)
    {
        // Keep nested list lifting from allocating millions of sequences before
        // the runtime's scalar invocation budget has a chance to stop evaluation.
        internal const int Limit = 1_000_000;
        internal int Remaining { get; private set; } = Limit;
        internal void Charge(int count)
        {
            if (count > Remaining) throw new InvalidOperationException("Sequence budget exceeded.");
            Remaining -= count;
        }

        private void ReserveSequence(long count)
        {
            if (count > Remaining) throw new InvalidOperationException("Sequence budget exceeded.");
            ExpansionBudget.Reserve(count);
            Charge((int)count);
        }

        private object[] BuildSeries(double start, double step, int count)
        {
            ReserveSequence(count);
            var result = new object[count];
            for (int i = 0; i < count; i++) result[i] = Finite(start + i * step);
            return result;
        }

        internal object SeriesOp(object[] a) => a.Length == 3
            ? BuildSeries(Num(a[0]), Num(a[1]), Count(a[2], 100_000))
            : throw Arity(3);

        internal object RangeOp(object[] a)
        {
            if (a.Length is < 1 or > 3) throw new ArgumentException("Expected range(stop) or range(start, stop[, step]).");
            double start = a.Length == 1 ? 0 : Num(a[0]);
            double stop = Num(a.Length == 1 ? a[0] : a[1]);
            double step = a.Length == 3 ? Num(a[2]) : 1;
            if (step == 0) throw new ArgumentException("Step must not be zero.");
            double steps = (stop - start) / step;
            double n = Math.Max(0, Math.Ceiling(steps));
            // Unit conversion and division can put a whole step count just above
            // an integer even when the reconstructed endpoint falls just short.
            // Allow two representable increments, never snapping a short range to zero.
            if (n > 1 && steps <= Math.BitIncrement(Math.BitIncrement(n - 1))) n--;
            else if (n > 0 && (step > 0 ? start + (n - 1) * step >= stop : start + (n - 1) * step <= stop)) n--;
            return BuildSeries(start, step, Count(n, 100_000));
        }

        internal object IndicesOp(object[] a)
        {
            if (a.Length != 2) throw Arity(2);
            return Across(a, (b, row) =>
            {
                ExpansionBudget.Reserve(b.Length);
                var flags = Each.Call(row[1], b, invoke, Flag);
                return Enumerable.Range(0, b.Length).Where(i => flags[i]).Select(i => (object)(double)i).ToArray();
            });
        }

        internal object PartitionOp(object[] a)
        {
            if (a.Length != 2) throw Arity(2);
            return Across(a, (b, row) => Partition(b, row[1], invoke, false));
        }

        internal object MinByOp(object[] a)
        {
            if (a.Length != 2) throw Arity("min_by", 2, a.Length);
            return PerBranch(a[0], a[1], items => ExtremumBy(items, a[1], invoke, findMax: false, "min_by"));
        }

        internal object MaxByOp(object[] a)
        {
            if (a.Length != 2) throw Arity("max_by", 2, a.Length);
            return PerBranch(a[0], a[1], items => ExtremumBy(items, a[1], invoke, findMax: true, "max_by"));
        }

        internal object SumByOp(object[] a)
        {
            if (a.Length != 2) throw Arity("sum_by", 2, a.Length);
            return PerBranch(a[0], a[1], items => SumBy(items, a[1], invoke));
        }

        internal object TabulateOp(object[] a)
        {
            if (a.Length != 2) throw Arity("tabulate", 2, a.Length);
            RequireCallable(a[1]);
            object Make(object countValue)
            {
                int count = Count(countValue, 100_000);
                ReserveSequence(count);
                return Each.Call<object>(a[1], count, Source.Index, null, invoke);
            }
            return a[0] is object[] or Tree ? Shapes.Lift(row => Make(row[0]), [a[0]]) : Make(a[0]);
        }

        internal object GridOp(object[] a)
        {
            if (a.Length != 3) throw Arity("grid", 3, a.Length);
            RequireCallable(a[2]);
            object Make(object rowCount, object colCount)
            {
                int rows = Count(rowCount, 100_000);
                int cols = Count(colCount, 100_000);
                long slots = rows + (long)rows * cols;
                ReserveSequence(slots);
                if (rows == 0) return Array.Empty<object>();
                var result = new object[rows];
                if (cols == 0)
                {
                    Array.Fill(result, Array.Empty<object>());
                    return result;
                }
                var cells = Each.Call<object>(a[2], rows * cols, new Source(divide: cols), new Source(modulo: cols), invoke);
                for (int i = 0; i < rows; i++) result[i] = cells[(i * cols)..((i + 1) * cols)];
                return result;
            }
            return a[0] is object[] or Tree || a[1] is object[] or Tree
                ? Shapes.Lift(row => Make(row[0], row[1]), [a[0], a[1]])
                : Make(a[0], a[1]);
        }

        internal object FilterMapOp(object[] a)
        {
            if (a.Length != 3) throw Arity("filter_map", 3, a.Length);
            RequireCallable(a[1]);
            RequireCallable(a[2]);
            object[] Apply(object[] items)
            {
                ExpansionBudget.Reserve(items.Length);
                if (items.Length == 0) return [];
                if (Each.TryCall<bool>(a[1], items) is { } flags) return Each.Call<object>(a[2], Each.Keep(items, flags), invoke);
                // Alternate, so that an error in either function comes at its item.
                var results = new List<object>();
                foreach (var item in items)
                {
                    if (invoke(a[1], [item]) is not bool keep) throw new ArgumentException("filter_map expects a boolean predicate.");
                    if (keep) results.Add(invoke(a[2], [item]));
                }
                return results.ToArray();
            }
            return a[0] is Tree tree
                ? tree.MapBranches((_, items) => Apply(items))
                : Apply(a[0] as object[] ?? [a[0]]);
        }
    }

    private static object Across(object[] args, Func<object[], object[], object> operation)
    {
        object Apply(object[] row) => operation(row[0] as object[] ?? [row[0]], row);
        var trees = args.OfType<Tree>().ToArray();
        if (trees.Length == 0) return Apply(args);
        foreach (var other in trees.Skip(1)) Shapes.RequireSamePaths(trees[0], other);
        var row = new object[args.Length];
        return trees[0].MapBranches((path, items) =>
        {
            for (int i = 0; i < args.Length; i++)
                row[i] = ReferenceEquals(args[i], trees[0]) ? items :
                    args[i] is Tree t ? t.Branches[path] : args[i];
            var result = Apply(row);
            return result as object[] ?? [result];
        });
    }

    private static object PerBranch(object input, object callback, Func<object[], object> operation)
    {
        RequireCallable(callback);
        if (input is not Tree tree) return operation(input as object[] ?? [input]);
        return tree.MapBranches((_, items) =>
        {
            var result = operation(items);
            return result as object[] ?? [result];
        });
    }

    private static object ExtremumBy(object[] items, object keyFn, Func<object, object[], object> invoke, bool findMax, string name)
    {
        if (items.Length == 0) return Array.Empty<object>();
        bool text = false, first = true;
        var keys = Each.Call(keyFn, items, invoke, key =>
        {
            if (first) (text, first) = (key is string, false);
            return text && key is string ? key : !text && TryFiniteNum(key, out double n) ? n
                : throw new ArgumentException($"{name} keys must be all Number or all Text.");
        });
        int best = 0;
        for (int i = 1; i < items.Length; i++)
        {
            int order = text ? string.CompareOrdinal((string)keys[i], (string)keys[best]) : ((double)keys[i]).CompareTo((double)keys[best]);
            if (findMax ? order > 0 : order < 0) best = i;
        }
        return items[best];
    }

    private static double SumBy(object[] items, object selector, Func<object, object[], object> invoke)
    {
        double total = 0d;
        foreach (double n in Each.Call(selector, items, invoke, Num, static n => Finite(n))) total += n;
        return Finite(total);
    }

    private static void RequireCallable(object value)
    {
        if (value is not (Native or Raw)) throw new ArgumentException("Expected a function.");
    }

    private static bool TryFiniteNum(object value, out double number)
    {
        if (value is double d)
        {
            number = Finite(d);
            return true;
        }
        if (value is float or long or int)
        {
            number = Finite(Convert.ToDouble(value));
            return true;
        }
        number = 0;
        return false;
    }

    private static object[] Partition(object[] items, object selector, Func<object, object[], object>? invoke, bool onlyTrue)
    {
        var flags = selector as object[] ?? [selector];
        int count = invoke != null ? items.Length : items.Length == 0 || flags.Length == 0
            ? 0 : Math.Max(items.Length, flags.Length);
        ExpansionBudget.Reserve(count);
        var chosen = invoke != null ? Each.Call(selector, items, invoke, Flag) : null;
        var yes = new List<object>();
        var no = new List<object>();
        for (int i = 0; i < count; i++)
        {
            var item = items[Math.Min(i, items.Length - 1)];
            bool keep = chosen != null ? chosen[i] : Flag(flags[Math.Min(i, flags.Length - 1)]);
            if (keep) yes.Add(item);
            else if (!onlyTrue) no.Add(item);
        }
        return onlyTrue ? yes.ToArray() : [yes.ToArray(), no.ToArray()];
    }

    private static object Single(object value) => value is object[] { Length: 1 } branch ? branch[0] : value;
    private static bool Flag(object value) => value is bool flag ? flag : throw new ArgumentException("Expected a boolean.");
    private static string Text(object value) => value as string ?? throw new ArgumentException("Expected text.");
    private static string Format(object value) => value switch
    {
        bool b => b ? "true" : "false",
        string s => s,
        _ => Num(value).ToString("R", CultureInfo.InvariantCulture)
    };

    private static double Num(object value) => value is double d ? Finite(d)
        : value is float or long or int ? Finite(Convert.ToDouble(value))
        : throw new ArgumentException("Expected a number.");
    private static double Finite(double n) => double.IsFinite(n) ? n
        : throw new ArgumentException("Expected a finite real number. Check the argument domain.");
    private static int Count(object value, int maximum)
    {
        double n = Num(value);
        if (n < 0 || n > maximum || Math.Truncate(n) != n)
            throw new ArgumentException($"Expected an integer between 0 and {maximum}.");
        return (int)n;
    }
    private static ArgumentException Arity(int count) => new($"Expected {count} argument(s).");
    private static ArgumentException Arity(string name, int expected, int actual) =>
        new($"{name} expects {expected} arguments, received {actual}.");
}
