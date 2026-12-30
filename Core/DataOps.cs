using System.Globalization;

namespace Slg;

public static class DataOps
{
    internal static void Register(Dictionary<string, object> globals, Func<object, object[], object> invoke)
    {
        // Native functions participate in normal recursive scalar matching.
        // Raw collection functions consume one whole branch per call.
        void Scalar(string name, int count, Native f) =>
            globals.TryAdd(name, (Native)(a => a.Length == count ? f(a) : throw Arity(count)));
        void Unary(string name, Func<double, double> f) =>
            Scalar(name, 1, a => Finite(f(Num(a[0]))));
        void Collect(string name, int count, Func<object[], object[], object> f) =>
            globals.TryAdd(name, (Raw)(a => a.Length == count ? Across(a, f) : throw Arity(count)));

        Unary("abs", Math.Abs);
        Unary("sqrt", Math.Sqrt);
        Unary("floor", Math.Floor);
        Unary("ceil", Math.Ceiling);
        Unary("sin", Math.Sin);
        Unary("cos", Math.Cos);
        Unary("tan", Math.Tan);
        Unary("asin", Math.Asin);
        Unary("acos", Math.Acos);
        Unary("atan", Math.Atan);
        Unary("radians", n => n * (Math.PI / 180));
        Unary("degrees", n => n * (180 / Math.PI));
        Scalar("atan2", 2, a => Math.Atan2(Num(a[0]), Num(a[1])));
        Scalar("pow", 2, a => Finite(Math.Pow(Num(a[0]), Num(a[1]))));
        Scalar("clamp", 3, a => Math.Clamp(Num(a[0]), Num(a[1]), Num(a[2])));
        globals.TryAdd("round", (Native)(a => a.Length is 1 or 2
            ? Math.Round(Num(a[0]), a.Length == 1 ? 0 : Count(a[1], 15), MidpointRounding.AwayFromZero)
            : throw new ArgumentException("Expected round(n[, digits]).")));
        foreach (string name in new[] { "min", "max" })
        {
            Native binary = name == "min"
                ? a => Math.Min(Num(a[0]), Num(a[1]))
                : a => Math.Max(Num(a[0]), Num(a[1]));
            globals.TryAdd(name, (Raw)(a => a.Length switch
            {
                1 => Across(a, (items, _) => items.Length == 0 ? Array.Empty<object>()
                    : name == "min" ? items.Min(Num) : items.Max(Num)),
                2 => invoke(binary, a),
                _ => throw new ArgumentException($"Expected {name}(items) or {name}(a, b).")
            }));
        }

        // Keep nested list lifting from allocating millions of sequences before
        // the runtime's scalar invocation budget has a chance to stop evaluation.
        int remaining = 1_000_000;
        object[] Series(double start, double step, int count)
        {
            if ((remaining -= count) < 0) throw new InvalidOperationException("Sequence budget exceeded.");
            ExpansionBudget.Reserve(count);
            var result = new object[count];
            for (int i = 0; i < count; i++) result[i] = Finite(start + i * step);
            return result;
        }
        Scalar("series", 3, a => Series(Num(a[0]), Num(a[1]), Count(a[2], 100_000)));
        globals.TryAdd("range", (Native)(a =>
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
            return Series(start, step, Count(n, 100_000));
        }));

        Collect("first", 1, (b, _) => b.Length == 0 ? b : b[0]);
        Collect("last", 1, (b, _) => b.Length == 0 ? b : b[^1]);
        Collect("drop", 2, (b, a) =>
        {
            int skip = Math.Min(b.Length, Count(Single(a[1]), int.MaxValue));
            ExpansionBudget.Reserve(b.Length - skip);
            return b[skip..];
        });
        Collect("distinct", 1, (b, _) =>
        {
            ExpansionBudget.Reserve(b.Length);
            return b.Distinct(ItemEquality.Instance).ToArray();
        });
        Collect("all", 1, (b, _) => b.Select(Flag).Aggregate(true, (x, y) => x && y));
        Collect("any", 1, (b, _) => b.Select(Flag).Aggregate(false, (x, y) => x || y));
        Collect("indices", 2, (b, a) =>
        {
            ExpansionBudget.Reserve(b.Length);
            return Enumerable.Range(0, b.Length)
                .Where(i => Flag(invoke(a[1], [b[i]]))).Select(i => (object)(double)i).ToArray();
        });
        Collect("partition", 2, (b, a) => Partition(b, a[1], invoke, false));
        Collect("dispatch", 2, (b, a) => Partition(b, a[1], null, false));
        Collect("mask", 2, (b, a) => Partition(b, a[1], null, true));

        Scalar("text", 1, a => Format(a[0]));
        Scalar("number", 1, a => double.TryParse(Text(a[0]), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
            ? Finite(n) : throw new ArgumentException("Expected text containing a number."));
        Scalar("upper", 1, a => Text(a[0]).ToUpperInvariant());
        Scalar("lower", 1, a => Text(a[0]).ToLowerInvariant());
        Scalar("contains", 2, a => Text(a[0]).Contains(Text(a[1]), StringComparison.Ordinal));
        Scalar("split", 2, a =>
        {
            string text = Text(a[0]), sep = Text(a[1]);
            if (sep.Length == 0) throw new ArgumentException("Expected a nonempty separator.");
            ExpansionBudget.Reserve(1L + text.AsSpan().Count(sep.AsSpan()));
            return text.Split(sep, StringSplitOptions.None).Cast<object>().ToArray();
        });
        Collect("join", 2, (b, a) => string.Join(Text(Single(a[1])), b.Select(Format)));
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

    private static double Num(object value) => value is double or float or long or int
        ? Finite(Convert.ToDouble(value)) : throw new ArgumentException("Expected a number.");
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
}
