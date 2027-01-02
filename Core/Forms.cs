using System.Collections.Frozen;
using System.Globalization;

namespace Slg;

// Evaluation of the operators that the parser writes for ranges, indices and other forms.
internal sealed partial class Runtime
{
    /// <summary>Operators beyond arithmetic. Their errors speak for themselves, so they are not named.</summary>
    internal static readonly FrozenSet<string> Forms = new[] { "..", "...", "[]", "[=]", "$", "#" }.ToFrozenSet(StringComparer.Ordinal);

    private static object Choose(object[] args) => Boolean(args[0], "if") ? args[1] : args[2];
    private static object Both(object[] args) => Boolean(args[0], "and") & Boolean(args[1], "and") ? BoxedTrue : BoxedFalse;
    private static object Either(object[] args) => Boolean(args[0], "or") | Boolean(args[1], "or") ? BoxedTrue : BoxedFalse;

    private object EvaluateForm(string id, Expr[] args, Scope env)
    {
        switch (id)
        {
            case "..":
                TryGlobal("range", out var range);
                return Invoke(range!, EvalItems(args, env));
            case "[]":
                Tick();
                var source = Eval(args[0], env);
                return args.Length == 2 ? Pick(source, Eval(args[1], env))
                    : Slice(source, Eval(args[1], env), Eval(args[2], env), args.Length == 4 ? Eval(args[3], env) : null);
            case "[=]":
                Tick();
                var value = Eval(args[0], env);
                int count = value is object[] items ? items.Length : value is Tree ? -1 : 1, names = (int)((Number)args[1]).Value;
                if (count == names) return value is object[] ? value : new[] { value };
                throw new InvalidOperationException($"{names} name{(names == 1 ? " needs" : "s need")} a list of {names} item{(names == 1 ? "" : "s")}, received "
                    + (count < 0 ? "a tree." : $"{count}."));
            case "$":
                Tick();
                return Interpolate(args, env);
            case "#":
                int Channel(int i) => (int)((Number)args[i]).Value;
                return System.Drawing.Color.FromArgb(Channel(3), Channel(0), Channel(1), Channel(2));
            default: throw new InvalidOperationException($"Unknown operator '{id}'.");
        }
    }

    private object Interpolate(Expr[] parts, Scope env)
    {
        // A text, and then for each value the value, its format and the text after it.
        var values = new object[parts.Length / 3];
        bool lift = false;
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = Eval(parts[i * 3 + 1], env);
            lift |= values[i] is object[] or Tree;
        }
        return lift ? Lift(Join, values) : Join(values);

        object Join(object[] items)
        {
            var text = new System.Text.StringBuilder(((Text)parts[0]).Value);
            for (int i = 0; i < items.Length; i++)
                text.Append(Write(items[i], ((Text)parts[i * 3 + 2]).Value)).Append(((Text)parts[i * 3 + 3]).Value);
            return text.ToString();
        }
    }

    internal static string Write(object value, string format)
    {
        switch (value)
        {
            case string or bool when format.Length > 0:
                throw new InvalidOperationException($"The format '{format}' needs a number, received {ValueKind(value)}.");
            case string text: return text;
            case bool flag: return flag ? "true" : "false";
            case Delegate: throw new InvalidOperationException("A function has no text. Call it first, for example f(2).");
            case System.Drawing.Color c: return $"#{c.R:x2}{c.G:x2}{c.B:x2}{(c.A == 255 ? "" : c.A.ToString("x2"))}";
        }
        try
        {
            if (!Numeric(value)) return value is IFormattable host
                ? host.ToString(format.Length > 0 ? format : "0.######", CultureInfo.InvariantCulture) : ValueKind(value);
            double n = Num(value);
            // Formats such as D3, which adds leading zeros, exist for whole numbers only.
            if (format.Length > 0 && format[0] is 'D' or 'd' or 'X' or 'x' && n == Math.Truncate(n) && Math.Abs(n) < 1e15)
                return ((long)n).ToString(format, CultureInfo.InvariantCulture);
            // Adding zero turns -0 into 0.
            return format.Length > 0 ? n.ToString(format, CultureInfo.InvariantCulture)
                : ((Math.Abs(n) < 1e9 ? Math.Round(n, 6) : n) + 0.0).ToString("0.######", CultureInfo.InvariantCulture);
        }
        catch (FormatException) { throw new InvalidOperationException($"Unknown number format '{format}'. Use 0.00 for two decimals or 000 for leading zeros."); }
    }

    private object[] EvalSpread(Expr[] values, Scope env)
    {
        var items = new object[values.Length];
        var spreads = new bool[values.Length];
        for (int i = 0; i < items.Length; i++)
        {
            var spread = values[i] is Call { Target: Name { Id: "..." } } call ? call : null;
            spreads[i] = spread != null;
            items[i] = Eval(spread?.Args[0] ?? values[i], env);
            if (spread != null && items[i] is Tree)
                throw Located($"{((Name)spread.Target).Location}: A tree cannot be spread in a list. Use flatten(tree) first.");
        }
        return Spread(items, spreads);
    }

    /// <summary>One list in which some of the values add their items.</summary>
    internal static object[] Spread(object[] values, bool[] spreads)
    {
        var result = new List<object>();
        for (int i = 0; i < values.Length; i++)
        {
            if (!spreads[i] || values[i] is not object[] list) { result.Add(values[i]); continue; }
            ExpansionBudget.Reserve(list.Length);
            result.AddRange(list);
        }
        return result.ToArray();
    }

    /// <summary>One item, or a list of items for a list of indices. Negative indices count from the end.</summary>
    internal static object Pick(object source, object index)
    {
        if (source is Tree)
            throw new InvalidOperationException("An index needs a list, received a tree. Use branch or item_at for trees.");
        if (index is object[] many)
        {
            ExpansionBudget.Reserve(many.Length);
            var picked = new object[many.Length];
            for (int i = 0; i < picked.Length; i++) picked[i] = Pick(source, many[i]);
            return picked;
        }
        double n = Whole(index);
        if (source is string text) return text[Position(n, text.Length, "a text of", "letter")].ToString();
        if (source is object[] list) return list[Position(n, list.Length, "a list of", "item")];
        // Grasshopper sends a list of one as the item itself.
        Position(n, 1, "a list of", "item");
        return source;
    }

    private static int Position(double n, int count, string kind, string unit)
    {
        double at = n < 0 ? n + count : n;
        if (at >= 0 && at < count) return (int)at;
        throw new InvalidOperationException($"Index {n.ToString(CultureInfo.InvariantCulture)} is outside {kind} {count} {unit}{(count == 1 ? "" : "s")}."
            + (count > 1 ? $" Use 0 to {count - 1}, or -1 for the last one." : ""));
    }

    internal static object Slice(object source, object from, object to, object? by)
    {
        if (source is Tree tree) return EachBranch(tree, branch => Slice(branch, from, to, by));
        var list = source as object[] ?? [source];
        var text = source as string;
        int count = text?.Length ?? list.Length;
        int start = Bound(from), stop = Bound(to);
        double step = by == null ? 1 : Whole(by);
        if (step < 1) throw new InvalidOperationException("The step of a slice must be at least 1. Use reverse for the other direction.");
        int length = (int)Math.Ceiling(Math.Max(0, stop - start) / step);
        if (text != null && step == 1) return text.Substring(start, length);
        if (text != null) return string.Concat(Enumerable.Range(0, length).Select(i => text[start + i * (int)step]));
        ExpansionBudget.Reserve(length);
        var result = new object[length];
        for (int i = 0; i < length; i++) result[i] = list[start + i * (int)step];
        return result;

        // Ends outside the list stop at it, like a slice in Python.
        int Bound(object value)
        {
            double n = Whole(value);
            return (int)Math.Clamp(n < 0 ? n + count : n, 0, count);
        }
    }

    private static double Whole(object index)
    {
        if (!Numeric(index)) throw new InvalidOperationException($"An index must be a number, received {ValueKind(index)}.");
        double n = Num(index);
        return n == Math.Truncate(n) ? n
            : throw new InvalidOperationException($"An index must be a whole number, received {n.ToString("0.######", CultureInfo.InvariantCulture)}.");
    }
}
