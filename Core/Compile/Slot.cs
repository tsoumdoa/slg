using System.Linq.Expressions;

namespace Slg;

/// <summary>A value that compiled code needs from around its lambda. It is looked up once per closure and
/// arrives in an array, so the same code serves every position of a slider.</summary>
internal abstract record Slot
{
    internal int Index { get; init; }

    /// <summary>Holds the called closure in whose scope to look. Null is the compiled lambda itself.</summary>
    internal Slot? Home { get; init; }

    /// <summary>The value for this closure, or null when the code does not fit it.</summary>
    internal abstract object? Find(Runtime.Closure closure, object?[] values);

    protected Runtime.Scope Scope(Runtime.Closure closure, object?[] values) =>
        Home == null ? closure.Env : ((Runtime.Closure)values[Home.Index]!).Env;

    /// <summary>A captured name whose value has this type.</summary>
    internal sealed record Captured(string Name, Type Type) : Slot
    {
        internal override object? Find(Runtime.Closure closure, object?[] values) =>
            Runtime.Captured(Scope(closure, values), Name) is { } value && Kind.Of(value) == Type ? value : null;
    }

    /// <summary>A captured function. The code has its body inline, so it must be the same one.</summary>
    internal sealed record Callee(string Name, int Case, object Body) : Slot
    {
        internal override object? Find(Runtime.Closure closure, object?[] values) =>
            Runtime.Captured(Scope(closure, values), Name) is Delegate f ? Open(f) : null;

        private object? Open(Delegate function) => function.Target switch
        {
            Runtime.Closure c when ReferenceEquals(c.Definition, Body) => c,
            Runtime.OverloadSet set when Case < set.Cases.Length && ReferenceEquals(set.Cases[Case].Definition, Body) => set.Cases[Case],
            TypedOp op when ReferenceEquals(op, Body) => op,
            _ => null
        };
    }

    /// <summary>An expression without parameters, evaluated once instead of for every item.</summary>
    internal sealed record Constant(Expr Expression, Type Type) : Slot
    {
        internal override object? Find(Runtime.Closure closure, object?[] values) =>
            closure.Owner.Eval(Expression, Scope(closure, values)) is var value and not Delegate && Kind.Of(value) == Type ? value : null;
    }

    /// <summary>A constant of the language such as origin.</summary>
    internal sealed record Global(object Value) : Slot
    {
        internal override object? Find(Runtime.Closure closure, object?[] values) => Value;
    }

    /// <summary>Another slot as the type an operation asks for, such as a Point3d[] or a search tree.</summary>
    internal sealed record Converted(Slot Source, Type Type, bool Convert) : Slot
    {
        internal override object? Find(Runtime.Closure closure, object?[] values) =>
            Arg.TryRead(Type, values[Source.Index]!, Convert, out var result) ? result : null;
    }

    /// <summary>The value as a local of the compiled code.</summary>
    internal BinaryExpression Load(ParameterExpression local, Expression values)
    {
        var item = Expression.ArrayIndex(values, Expression.Constant(Index));
        return Expression.Assign(local, local.Type == typeof(object) ? item
            : local.Type.IsValueType ? Expression.Unbox(item, local.Type) : Expression.Convert(item, local.Type));
    }
}
