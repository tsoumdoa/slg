using System.Globalization;

namespace Slg;

/// <summary>Calls typed functions with language values, matching lists, rows and trees around them.</summary>
internal sealed class TypedOp
{
    private readonly Units units;
    private readonly Delegate? fallback;
    private readonly bool takesTree;

    private Lambda? one, two;

    internal Op Op { get; }
    internal Units Units => units;
    internal TypedFunction[] Functions { get; }
    /// <summary>Native when every parameter takes one item, so the runtime's own matching applies.</summary>
    internal Delegate Callable { get; }

    internal TypedOp(Op op, Units units, Delegate? fallback = null)
    {
        Op = op;
        this.units = units;
        this.fallback = fallback;
        Functions = op.Typed;
        takesTree = Functions.Any(f => f.TakesTree);
        Callable = Functions.Any(f => f.Collects) ? (Raw)InvokeLists : (Native)Invoke;
    }

    /// <summary>The operation as a lambda, so passing its bare name to map compiles like calling it.</summary>
    internal Runtime.Closure? AsClosure(int count) => Runtime.Active is not { } runtime ? null : new(runtime, count == 1
        ? one ??= new(["a"], new Call(new Operation(this), [new Name("a")]))
        : two ??= new(["a", "b"], new Call(new Operation(this), [new Name("a"), new Name("b")])), Runtime.Scope.Empty);

    private object Invoke(object[] args) => TryInvoke(args) ?? throw Mismatch(args);

    // Exact types win over converted ones, across all overloads.
    private object? TryInvoke(object[] args)
    {
        foreach (var f in Functions)
            if (f.Accepts(args.Length) && f.Invoke(args, units, false) is { } result) return result;
        foreach (var f in Functions)
            if (f.Accepts(args.Length) && f.Invoke(args, units, true) is { } result) return result;
        return fallback is Native native && !Array.Exists(args, a => a is object[] or Tree) ? native(args) : null;
    }

    private object InvokeLists(object[] args)
    {
        Tree? tree = null;
        if (!takesTree)
            foreach (var value in args)
            {
                if (value is not Tree t) continue;
                if (tree != null) Shapes.RequireSamePaths(tree, t);
                tree ??= t;
            }
        if (tree == null) return Spread(args, 0);
        return tree.MapBranches((path, items) =>
        {
            var row = new object[args.Length];
            for (int i = 0; i < row.Length; i++)
                row[i] = ReferenceEquals(args[i], tree) ? items : args[i] is Tree t ? t.Branches[path] : args[i];
            var result = Spread(row, 0);
            return result as object[] ?? [result];
        });
    }

    // Match lists nested deeper than a parameter asks for, repeating the last item of a shorter one.
    private object Spread(object[] args, int depth)
    {
        Shapes.CheckDepth(depth);
        if (TryInvoke(args) is { } direct) return direct;
        foreach (var f in Functions)
        {
            if (!f.Accepts(args.Length)) continue;
            int shortest = int.MaxValue, count = 0;
            var deeper = new object[]?[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                if (!f.IsDeeper(i, args[i])) continue;
                var items = deeper[i] = (object[])args[i];
                shortest = Math.Min(shortest, items.Length);
                count = Math.Max(count, items.Length);
            }
            if (shortest == int.MaxValue) continue;
            if (shortest == 0) return Array.Empty<object>();
            ExpansionBudget.Reserve(count);
            var output = new object[count];
            for (int k = 0; k < count; k++)
            {
                var row = new object[args.Length];
                for (int i = 0; i < row.Length; i++)
                    row[i] = deeper[i] is { } items ? items[Math.Min(k, items.Length - 1)] : args[i];
                output[k] = Spread(row, depth + 1);
            }
            return output;
        }
        throw Mismatch(args);
    }

    private ArgumentException Mismatch(object[] args)
    {
        foreach (var f in Functions)
        {
            if (!f.Accepts(args.Length)) continue;
            for (int i = 0; i < args.Length; i++)
                if (f.Parameters[i].ParameterType == typeof(int) && args[i] is double n && n != Math.Truncate(n))
                    return new($"{f.Label(i)} must be a whole number, received {n.ToString("0.######", CultureInfo.InvariantCulture)}.");
        }
        string expected = string.Join(" or ", Op.Signatures.Select(s => s.Call));
        return new($"Expected {expected}. Received {(args.Length == 0 ? "no arguments" : string.Join(", ", args.Select(Conversions.KindOf)))}.");
    }
}
