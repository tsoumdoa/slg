using System.Collections.Frozen;
using System.Globalization;

namespace Slg;

// Evaluation of the operators that the parser writes for ranges, indices and other forms.
internal sealed partial class Runtime
{
    /// <summary>Operators beyond arithmetic. Their errors speak for themselves, so they are not named.</summary>
    internal static readonly FrozenSet<string> Forms = new[] { "..", "...", "[]" }.ToFrozenSet(StringComparer.Ordinal);

    private static object Choose(object[] args) => Boolean(args[0], "if") ? args[1] : args[2];
    private static object Both(object[] args) => Boolean(args[0], "and") & Boolean(args[1], "and") ? BoxedTrue : BoxedFalse;
    private static object Either(object[] args) => Boolean(args[0], "or") | Boolean(args[1], "or") ? BoxedTrue : BoxedFalse;

    private object? EvaluateForm(string id, Expr[] args, Scope env)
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
            default: return null;
        }
    }

    private object[] EvalSpread(Expr[] values, Scope env)
    {
        var result = new List<object>();
        foreach (var value in values)
        {
            if (value is not Call { Target: Name { Id: "..." } site, Args: [var spread] }) { result.Add(Eval(value, env)); continue; }
            var items = Eval(spread, env);
            if (items is Tree) throw Located($"{site.Location}: A tree cannot be spread in a list. Use flatten(tree) first.");
            if (items is not object[] list) { result.Add(items); continue; }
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

    private static object Slice(object source, object from, object to, object? by)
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
