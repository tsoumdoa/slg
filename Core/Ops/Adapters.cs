using System.Reflection;

namespace Slg;

/// <summary>One argument of a typed function: its place in the call and its default.</summary>
internal sealed class Slot<T>(int index, T fallback)
{
    internal bool Read(object[] args, ref Attempt attempt, out T value)
    {
        if (typeof(T) == typeof(Units)) value = (T)(object)attempt.Units;
        else if (index >= args.Length) value = fallback;
        else return Arg<T>.Read(args[index], ref attempt, out value);
        return true;
    }
}

/// <summary>Calls a typed function with boxed arguments. There is one class per number of parameters, so
/// functions with the same types share their machine code and nothing is generated at run time.</summary>
internal abstract class Adapter
{
    private static readonly Type[] ByCount =
    [
        typeof(Adapter<,>), typeof(Adapter<,,>), typeof(Adapter<,,,>), typeof(Adapter<,,,,>),
        typeof(Adapter<,,,,,>), typeof(Adapter<,,,,,,>), typeof(Adapter<,,,,,,,>), typeof(Adapter<,,,,,,,,>)
    ];

    /// <summary>The boxed result, or null when an argument does not fit.</summary>
    internal abstract object? Invoke(object[] args, ref Attempt attempt);

    internal static Adapter For(Delegate function)
    {
        var method = function.Method;
        var parameters = method.GetParameters();
        if (parameters.Length > ByCount.Length) throw new NotSupportedException($"An operation can have at most {ByCount.Length} parameters.");
        var create = ByCount[parameters.Length - 1].MakeGenericType([.. parameters.Select(p => p.ParameterType), method.ReturnType]).GetConstructors()[0];
        int given = 0;
        return (Adapter)create.Invoke([method.CreateDelegate(create.GetParameters()[0].ParameterType, function.Target), .. parameters.Select(Slot)]);

        object Slot(ParameterInfo p) => typeof(Slot<>).MakeGenericType(p.ParameterType).GetConstructors()[0]
            .Invoke([p.ParameterType == typeof(Units) ? 0 : given++, p.HasDefaultValue ? p.DefaultValue : null]);
    }
}

internal sealed class Adapter<A, R>(Func<A, R> call, Slot<A> a) : Adapter
{
    internal override object? Invoke(object[] args, ref Attempt attempt) =>
        a.Read(args, ref attempt, out var x1) ? Result<R>.Box(call(x1)) : null;
}

internal sealed class Adapter<A, B, R>(Func<A, B, R> call, Slot<A> a, Slot<B> b) : Adapter
{
    internal override object? Invoke(object[] args, ref Attempt attempt) =>
        a.Read(args, ref attempt, out var x1) && b.Read(args, ref attempt, out var x2) ? Result<R>.Box(call(x1, x2)) : null;
}

internal sealed class Adapter<A, B, C, R>(Func<A, B, C, R> call, Slot<A> a, Slot<B> b, Slot<C> c) : Adapter
{
    internal override object? Invoke(object[] args, ref Attempt attempt) =>
        a.Read(args, ref attempt, out var x1) && b.Read(args, ref attempt, out var x2) && c.Read(args, ref attempt, out var x3)
            ? Result<R>.Box(call(x1, x2, x3)) : null;
}

internal sealed class Adapter<A, B, C, D, R>(Func<A, B, C, D, R> call, Slot<A> a, Slot<B> b, Slot<C> c, Slot<D> d) : Adapter
{
    internal override object? Invoke(object[] args, ref Attempt attempt) =>
        a.Read(args, ref attempt, out var x1) && b.Read(args, ref attempt, out var x2) && c.Read(args, ref attempt, out var x3)
        && d.Read(args, ref attempt, out var x4) ? Result<R>.Box(call(x1, x2, x3, x4)) : null;
}

internal sealed class Adapter<A, B, C, D, E, R>(Func<A, B, C, D, E, R> call, Slot<A> a, Slot<B> b, Slot<C> c, Slot<D> d, Slot<E> e) : Adapter
{
    internal override object? Invoke(object[] args, ref Attempt attempt) =>
        a.Read(args, ref attempt, out var x1) && b.Read(args, ref attempt, out var x2) && c.Read(args, ref attempt, out var x3)
        && d.Read(args, ref attempt, out var x4) && e.Read(args, ref attempt, out var x5)
            ? Result<R>.Box(call(x1, x2, x3, x4, x5)) : null;
}

internal sealed class Adapter<A, B, C, D, E, F, R>(Func<A, B, C, D, E, F, R> call,
    Slot<A> a, Slot<B> b, Slot<C> c, Slot<D> d, Slot<E> e, Slot<F> f) : Adapter
{
    internal override object? Invoke(object[] args, ref Attempt attempt) =>
        a.Read(args, ref attempt, out var x1) && b.Read(args, ref attempt, out var x2) && c.Read(args, ref attempt, out var x3)
        && d.Read(args, ref attempt, out var x4) && e.Read(args, ref attempt, out var x5) && f.Read(args, ref attempt, out var x6)
            ? Result<R>.Box(call(x1, x2, x3, x4, x5, x6)) : null;
}

internal sealed class Adapter<A, B, C, D, E, F, G, R>(Func<A, B, C, D, E, F, G, R> call,
    Slot<A> a, Slot<B> b, Slot<C> c, Slot<D> d, Slot<E> e, Slot<F> f, Slot<G> g) : Adapter
{
    internal override object? Invoke(object[] args, ref Attempt attempt) =>
        a.Read(args, ref attempt, out var x1) && b.Read(args, ref attempt, out var x2) && c.Read(args, ref attempt, out var x3)
        && d.Read(args, ref attempt, out var x4) && e.Read(args, ref attempt, out var x5) && f.Read(args, ref attempt, out var x6)
        && g.Read(args, ref attempt, out var x7) ? Result<R>.Box(call(x1, x2, x3, x4, x5, x6, x7)) : null;
}

internal sealed class Adapter<A, B, C, D, E, F, G, H, R>(Func<A, B, C, D, E, F, G, H, R> call,
    Slot<A> a, Slot<B> b, Slot<C> c, Slot<D> d, Slot<E> e, Slot<F> f, Slot<G> g, Slot<H> h) : Adapter
{
    internal override object? Invoke(object[] args, ref Attempt attempt) =>
        a.Read(args, ref attempt, out var x1) && b.Read(args, ref attempt, out var x2) && c.Read(args, ref attempt, out var x3)
        && d.Read(args, ref attempt, out var x4) && e.Read(args, ref attempt, out var x5) && f.Read(args, ref attempt, out var x6)
        && g.Read(args, ref attempt, out var x7) && h.Read(args, ref attempt, out var x8)
            ? Result<R>.Box(call(x1, x2, x3, x4, x5, x6, x7, x8)) : null;
}
