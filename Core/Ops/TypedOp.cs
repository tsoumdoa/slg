using System.Globalization;

namespace Slg;

/// <summary>Calls typed functions with language values, matching lists, rows and trees around them.</summary>
internal sealed class TypedOp
{
    private readonly Units units;
    private readonly Delegate? fallback;
    private readonly OpSignature[] overloads;

    private Lambda? one, two;

    internal Op Op { get; }
    internal Units Units => units;
    internal TypedFunction[] Functions { get; }
    /// <summary>Native when every parameter takes one item, so the runtime's own matching applies.</summary>
    internal Delegate Callable { get; }
    /// <summary>Some argument can be a function of the language.</summary>
    internal bool TakesFunctions { get; }

    internal TypedOp(Op op, Units units, Delegate? fallback = null)
    {
        Op = op;
        this.units = units;
        this.fallback = fallback;
        Functions = op.Typed;
        overloads = Array.ConvertAll(Functions, f => f.Signature);
        TakesFunctions = fallback is Raw || overloads.Any(o => o.Parameters.Any(p => p.IsCallback));
        bool items = fallback is not Raw && overloads.All(o => o.Parameters.All(p => p.Rank == 0 && !p.IsWhole && !p.IsCallback));
        Callable = items ? (Native)Invoke : (Raw)Match;
    }

    /// <summary>The operation as a lambda, so passing its bare name to map compiles like calling it.</summary>
    internal Runtime.Closure? AsClosure(int count) => Runtime.Active is not { } runtime ? null : new(runtime, count == 1
        ? one ??= new(["a"], new Call(new OpExpr(this), [new Name("a")]))
        : two ??= new(["a", "b"], new Call(new OpExpr(this), [new Name("a"), new Name("b")])), Runtime.Scope.Empty);

    private object Invoke(object[] args) => TryInvoke(args) ?? throw Mismatch(args);

    private object Match(object[] args) => Spread(args, null, 0);

    // Exact types win over converted ones, across all overloads.
    private object? TryInvoke(object[] args)
    {
        var exact = new Attempt(units, converts: false);
        foreach (var f in Functions)
            if (f.Takes(args.Length) && f.Invoke(args, ref exact) is { } result) return result;
        return TryConvert(args, trees: false);
    }

    /// <summary>A point works as a plane or a vector, but it has only its own properties: points.length is a slip.</summary>
    internal bool HasOwn(string type) => Op.Name[0] == '.' && type == "Point";

    /// <summary>A property that such a point does not have.</summary>
    internal static bool Borrows(TypedFunction f) => f.Signature.Parameters[0].Type is "Vector" or "Plane";

    private object? TryConvert(object[] args, bool trees)
    {
        var attempt = new Attempt(units, converts: true, trees);
        bool own = HasOwn(Op.Name[0] == '.' ? Conversions.KindOf(args[0]) : "");
        try
        {
            foreach (var f in Functions)
                if (!(own && Borrows(f)) && f.Invoke(args, ref attempt) is { } result) return result;
        }
        finally { attempt.Release(); }
        return fallback is Native native && !Array.Exists(args, a => a is object[] or Tree) ? native(args) : null;
    }

    // When no overload takes the arguments as they are, match lists and trees around the closest one, a level
    // at a time. The levels below keep that overload while their types suit it, so the number of values in a
    // branch never decides what runs.
    // Looking at a long list takes time, so what is known about one that stays whole goes along to the next level.
    private object Spread(object[] args, TypedFunction? chosen, int depth, ArgumentKind?[]? known = null)
    {
        Shapes.CheckDepth(depth);
        var exact = new Attempt(units, converts: false);
        if (chosen?.Invoke(args, ref exact) is { } same) return same;
        bool single = !Array.Exists(args, a => a is object[] or Tree);
        if ((single || chosen == null) && TryInvoke(args) is { } direct) return direct;
        if (single) return TryConvert(args, trees: true) ?? (fallback is Raw older ? older(args) : throw Mismatch(args));

        var kinds = new ArgumentKind[args.Length];
        for (int i = 0; i < kinds.Length; i++) kinds[i] = known?[i] ?? ArgumentKind.Of(args[i]);
        known = Array.ConvertAll(kinds, k => (ArgumentKind?)k);
        // An empty list calls nothing. The types next to it still tell overloads apart, but need not fit any.
        var loose = Array.Exists(kinds, k => k.Type.Length == 0) ? Array.ConvertAll(kinds, k => k with { Type = "" }) : kinds;
        if (chosen == null || !chosen.Signature.Suits(loose))
        {
            if ((OpSignature.Choose(overloads, kinds, out _) ?? (fallback == null ? OpSignature.Choose(overloads, loose, out _) : null)) is not { } closest)
                return fallback != null ? Callback.Invoke(fallback, args) : throw Mismatch(args);
            chosen = Functions[Array.IndexOf(overloads, closest)];
        }
        if (Around(args, chosen, kinds, depth, known) is { } matched) return matched;
        if (TryInvoke(args) is { } result) return result;
        // The first item suited a whole list but a later one did not, such as a circle after points.
        return (OpSignature.Choose(overloads, kinds, out _, apart: true) is { } other
            ? Around(args, Functions[Array.IndexOf(overloads, other)], kinds, depth, known) : null)
            ?? TryConvert(args, trees: true) ?? throw Mismatch(args);
    }

    // Calls the function for every item or branch, or returns null when it takes the arguments whole.
    private object? Around(object[] args, TypedFunction chosen, ArgumentKind[] kinds, int depth, ArgumentKind?[] known)
    {
        var parameters = chosen.Signature.Parameters;
        Tree? tree = null;
        var lists = new object[]?[args.Length];
        int shortest = int.MaxValue, longest = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (!parameters[i].IsDeeper(kinds[i])) continue;
            known[i] = null;
            if (args[i] is Tree branches)
            {
                if (tree != null) Shapes.RequireSamePaths(tree, branches);
                tree ??= branches;
                continue;
            }
            var items = lists[i] = (object[])args[i];
            shortest = Math.Min(shortest, items.Length);
            longest = Math.Max(longest, items.Length);
        }
        if (tree != null) return EachBranch(tree, args, chosen, kinds, depth, known);
        if (shortest == int.MaxValue) return null;
        if (shortest == 0) return Array.Empty<object>();

        ExpansionBudget.Reserve(longest);
        var output = new object[longest];
        var row = new object[args.Length];
        for (int k = 0; k < output.Length; k++)
        {
            // The last item of a shorter list repeats.
            for (int i = 0; i < row.Length; i++) row[i] = lists[i] is { } items ? items[Math.Min(k, items.Length - 1)] : args[i];
            output[k] = Spread(row, chosen, depth + 1, known);
        }
        return output;
    }

    private Tree EachBranch(Tree tree, object[] args, TypedFunction chosen, ArgumentKind[] kinds, int depth, ArgumentKind?[] known) => tree.MapBranches((path, _) =>
    {
        var row = new object[args.Length];
        var parameters = chosen.Signature.Parameters;
        for (int i = 0; i < row.Length; i++)
            row[i] = args[i] is Tree t && parameters[i].IsDeeper(kinds[i]) ? Supply(t.Branches[path], parameters[i]) : args[i];
        try
        {
            var result = Spread(row, chosen, depth + 1, known);
            return result as object[] ?? [result];
        }
        catch (ArgumentException e) { throw new ArgumentException($"Branch {{{path}}}: {e.Message}", e); }
    });

    // A branch of one supplies that value, such as its own count for every branch.
    private static object Supply(object[] branch, OpSignature.Parameter parameter) =>
        parameter.Rank == 0 && branch is [not object[]] ? branch[0] : branch;

    private ArgumentException Mismatch(object[] args)
    {
        foreach (var f in Functions)
            for (int i = 0; i < args.Length && i < f.Parameters.Length; i++)
                if (f.Parameters[i].ParameterType == typeof(int) && args[i] is double n)
                {
                    string name = f.Signature.Parameters[i].Name, received = n.ToString(CultureInfo.InvariantCulture);
                    if (n != Math.Truncate(n)) return new($"{name} must be a whole number, received {received}.");
                    if (n is < int.MinValue or > int.MaxValue) return new($"{name} is too large, received {received}.");
                }
        string expected = string.Join(" or ", Op.Signatures.Select(s => s.Call));
        return new($"Expected {expected}. Received {(args.Length == 0 ? "no arguments" : string.Join(", ", args.Select(Conversions.KindOf)))}.");
    }
}
