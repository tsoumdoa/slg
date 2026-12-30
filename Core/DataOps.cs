using System.Buffers;
using System.Globalization;

namespace Slg;

public static class DataOps
{
    private static readonly Native MinBinary = a => Math.Min(Num(a[0]), Num(a[1]));
    private static readonly Native MaxBinary = a => Math.Max(Num(a[0]), Num(a[1]));

    // Native functions participate in normal recursive scalar matching.
    // Raw collection functions consume one whole branch per call.
    // Stateless ops are shared across all evaluations to avoid per-solve closure churn.
    private static readonly KeyValuePair<string, object>[] StaticOps =
    [
        Unary("abs", Math.Abs),
        Unary("sqrt", Math.Sqrt),
        Unary("floor", Math.Floor),
        Unary("ceil", Math.Ceiling),
        Unary("sin", Math.Sin),
        Unary("cos", Math.Cos),
        Unary("tan", Math.Tan),
        Unary("asin", Math.Asin),
        Unary("acos", Math.Acos),
        Unary("atan", Math.Atan),
        Unary("radians", n => n * (Math.PI / 180)),
        Unary("degrees", n => n * (180 / Math.PI)),
        Scalar("atan2", 2, a => Math.Atan2(Num(a[0]), Num(a[1]))),
        Scalar("pow", 2, a => Finite(Math.Pow(Num(a[0]), Num(a[1])))),
        Scalar("clamp", 3, a => Math.Clamp(Num(a[0]), Num(a[1]), Num(a[2]))),
        new("round", (Native)(a => a.Length is 1 or 2
            ? Math.Round(Num(a[0]), a.Length == 1 ? 0 : Count(a[1], 15), MidpointRounding.AwayFromZero)
            : throw new ArgumentException("Expected round(n[, digits])."))),

        Collect("first", 1, (b, _) => b.Length == 0 ? b : b[0]),
        Collect("last", 1, (b, _) => b.Length == 0 ? b : b[^1]),
        Collect("drop", 2, (b, a) =>
        {
            int skip = Math.Min(b.Length, Count(Single(a[1]), int.MaxValue));
            ExpansionBudget.Reserve(b.Length - skip);
            return b[skip..];
        }),
        Collect("distinct", 1, (b, _) =>
        {
            ExpansionBudget.Reserve(b.Length);
            return b.Distinct(ItemEquality.Instance).ToArray();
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
        Scalar("contains", 2, a => Text(a[0]).Contains(Text(a[1]), StringComparison.Ordinal)),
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
        globals.TryAdd("min", (Raw)state.Min);
        globals.TryAdd("max", (Raw)state.Max);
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

    private static KeyValuePair<string, object> Unary(string name, Func<double, double> f) =>
        Scalar(name, 1, a => Finite(f(Num(a[0]))));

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

        internal object Min(object[] a) => a.Length switch
        {
            1 => Across(a, static (items, _) => items.Length == 0 ? Array.Empty<object>() : items.Min(Num)),
            2 => invoke(MinBinary, a),
            _ => throw new ArgumentException("Expected min(items) or min(a, b).")
        };

        internal object Max(object[] a) => a.Length switch
        {
            1 => Across(a, static (items, _) => items.Length == 0 ? Array.Empty<object>() : items.Max(Num)),
            2 => invoke(MaxBinary, a),
            _ => throw new ArgumentException("Expected max(items) or max(a, b).")
        };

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
                return Enumerable.Range(0, b.Length)
                    .Where(i => Flag(invoke(row[1], [b[i]]))).Select(i => (object)(double)i).ToArray();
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
            var closure = a[1] is Raw { Target: Runtime.Closure c } ? c : null;
            object Make(object countValue)
            {
                int count = Count(countValue, 100_000);
                ReserveSequence(count);
                if (count == 0) return Array.Empty<object>();
                var result = new object[count];
                if (closure != null)
                {
                    for (int i = 0; i < count; i++) result[i] = closure.CallOne((double)i);
                }
                else
                {
                    for (int i = 0; i < count; i++) result[i] = invoke(a[1], [(double)i]);
                }
                return result;
            }
            return a[0] is object[] or Tree ? Shapes.Lift(row => Make(row[0]), [a[0]]) : Make(a[0]);
        }

        internal object GridOp(object[] a)
        {
            if (a.Length != 3) throw Arity("grid", 3, a.Length);
            RequireCallable(a[2]);
            var closure = a[2] is Raw { Target: Runtime.Closure c } ? c : null;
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
                object[]? colBoxes = rows > 1 ? new object[cols] : null;
                if (closure != null)
                {
                    var callArgs = new object[2];
                    for (int i = 0; i < rows; i++)
                    {
                        var row = new object[cols];
                        callArgs[0] = (double)i;
                        if (colBoxes == null || i == 0)
                        {
                            for (int j = 0; j < cols; j++)
                            {
                                object colBox = (double)j;
                                if (colBoxes != null) colBoxes[j] = colBox;
                                callArgs[1] = colBox;
                                row[j] = closure.Call(callArgs);
                            }
                        }
                        else
                        {
                            for (int j = 0; j < cols; j++)
                            {
                                callArgs[1] = colBoxes[j];
                                row[j] = closure.Call(callArgs);
                            }
                        }
                        result[i] = row;
                    }
                }
                else
                {
                    for (int i = 0; i < rows; i++)
                    {
                        var row = new object[cols];
                        object rowBox = (double)i;
                        if (colBoxes == null || i == 0)
                        {
                            for (int j = 0; j < cols; j++)
                            {
                                object colBox = (double)j;
                                if (colBoxes != null) colBoxes[j] = colBox;
                                row[j] = invoke(a[2], [rowBox, colBox]);
                            }
                        }
                        else
                        {
                            for (int j = 0; j < cols; j++)
                                row[j] = invoke(a[2], [rowBox, colBoxes[j]]);
                        }
                        result[i] = row;
                    }
                }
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
            var predClosure = a[1] is Raw { Target: Runtime.Closure pc } ? pc : null;
            var mapClosure = a[2] is Raw { Target: Runtime.Closure mc } ? mc : null;
            object[] Apply(object[] items)
            {
                ExpansionBudget.Reserve(items.Length);
                if (items.Length == 0) return Array.Empty<object>();
                object[] buffer = ArrayPool<object>.Shared.Rent(items.Length);
                int count = 0;
                try
                {
                    if (predClosure != null && mapClosure != null)
                    {
                        for (int i = 0; i < items.Length; i++)
                        {
                            var item = items[i];
                            if (predClosure.CallOne(item) is not bool keep)
                                throw new ArgumentException("filter_map expects a boolean predicate.");
                            if (keep) buffer[count++] = mapClosure.CallOne(item);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < items.Length; i++)
                        {
                            var item = items[i];
                            var ok = predClosure != null ? predClosure.CallOne(item) : invoke(a[1], [item]);
                            if (ok is not bool keep)
                                throw new ArgumentException("filter_map expects a boolean predicate.");
                            if (keep)
                                buffer[count++] = mapClosure != null ? mapClosure.CallOne(item) : invoke(a[2], [item]);
                        }
                    }
                    if (count == 0) return Array.Empty<object>();
                    var result = new object[count];
                    Array.Copy(buffer, result, count);
                    return result;
                }
                finally
                {
                    if (count > 0) Array.Clear(buffer, 0, count);
                    ArrayPool<object>.Shared.Return(buffer, clearArray: false);
                }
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
        var closure = keyFn is Raw { Target: Runtime.Closure c } ? c : null;
        object Eval(object item) => closure != null ? closure.CallOne(item) : invoke(keyFn, [item]);
        var firstKey = Eval(items[0]);
        if (firstKey is string bestText)
        {
            var bestItem = items[0];
            for (int i = 1; i < items.Length; i++)
            {
                if (Eval(items[i]) is not string keyText)
                    throw new ArgumentException($"{name} keys must be all Number or all Text.");
                int cmp = string.CompareOrdinal(keyText, bestText);
                if (findMax ? cmp > 0 : cmp < 0)
                {
                    bestText = keyText;
                    bestItem = items[i];
                }
            }
            return bestItem;
        }
        if (!TryFiniteNum(firstKey, out double bestNum))
            throw new ArgumentException($"{name} keys must be all Number or all Text.");
        var best = items[0];
        for (int i = 1; i < items.Length; i++)
        {
            var key = Eval(items[i]);
            if (!TryFiniteNum(key, out double keyNum))
                throw new ArgumentException($"{name} keys must be all Number or all Text.");
            if (findMax ? keyNum > bestNum : keyNum < bestNum)
            {
                bestNum = keyNum;
                best = items[i];
            }
        }
        return best;
    }

    private static double SumBy(object[] items, object selector, Func<object, object[], object> invoke)
    {
        if (items.Length == 0) return 0d;
        double total = 0d;
        if (selector is Raw { Target: Runtime.Closure closure })
        {
            for (int i = 0; i < items.Length; i++)
                total += Num(closure.CallOne(items[i]));
        }
        else
        {
            for (int i = 0; i < items.Length; i++)
                total += Num(invoke(selector, [items[i]]));
        }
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
        var yes = new List<object>();
        var no = new List<object>();
        for (int i = 0; i < count; i++)
        {
            var item = items[Math.Min(i, items.Length - 1)];
            bool keep = Flag(invoke == null ? flags[Math.Min(i, flags.Length - 1)] : invoke(selector, [item]));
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
