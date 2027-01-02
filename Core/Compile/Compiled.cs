using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Slg;

/// <summary>A compiled body. It leaves done false when the interpreter has to take this item.</summary>
internal delegate R Code<A, R>(object?[] values, A a, ref bool done);
internal delegate R Code<A, B, R>(object?[] values, A a, B b, ref bool done);

/// <summary>The code for one combination of argument and capture types. It holds no data, so it stays on the
/// syntax node between solves.</summary>
/// <param name="Lists">Slots with lists that the body walks through for every item.</param>
/// <param name="Steps">Rough number of simple steps for one item.</param>
/// <param name="Depth">How deep the interpreter would nest the same body.</param>
/// <param name="Host">The library whose operations the code calls.</param>
/// <param name="Inputs">The names of the inputs, since one can hide a constant.</param>
internal sealed record LambdaCode(Delegate Function, Type[] Arguments, Type Result, Type? Wanted, Slot[] Slots, int[] Lists,
    int Steps, int Depth, bool Threads, object? Host, object Inputs)
{
    // Calling the constructor through reflection costs more than a short loop.
    private Func<LambdaCode, Runtime.Closure, object?[], Compiled>? create;

    internal bool Fits(Runtime runtime, Type a, Type? b, Type? wanted) => Arguments[0] == a && Arguments.ElementAtOrDefault(1) == b
        && Wanted == wanted && (Host == null || ReferenceEquals(Host, runtime.Host) && ReferenceEquals(Inputs, runtime.Inputs));

    /// <summary>The code with the values of this closure, or null when they have other types.</summary>
    internal Compiled? Bind(Runtime.Closure closure)
    {
        var values = Slots.Length == 0 ? [] : new object?[Slots.Length];
        for (int i = 0; i < values.Length; i++)
            if ((values[i] = Slots[i].Find(closure, values)) == null) return null;
        return With(closure, values);
    }

    internal Compiled With(Runtime.Closure closure, object?[] values)
    {
        create ??= (Arguments.Length == 1 ? typeof(Compiled<,>) : typeof(Compiled<,,>)).MakeGenericType([.. Arguments, Result])
            .GetMethod("Create", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .CreateDelegate<Func<LambdaCode, Runtime.Closure, object?[], Compiled>>();
        return create(this, closure, values);
    }
}

/// <summary>The compiled code of a lambda and when it is worth having.</summary>
internal sealed class LambdaProfile(Lambda lambda)
{
    // Compiling takes about as long as interpreting this many nodes.
    private const long Worthwhile = 10_000;
    private const int MaxVariants = 6;

    private readonly int size = Size(lambda);
    private LambdaCode[] variants = [];
    private long interpreted, next = Worthwhile;

    /// <summary>Tests compile everything on this thread, however short the loop.</summary>
    [ThreadStatic] internal static bool Eager;
    internal bool IsCompiled => variants.Length > 0;
    internal int Variants => variants.Length;

    internal static LambdaProfile Of(Lambda lambda) => lambda.Profile ??= new(lambda);

    private static int Size(Expr expr) => expr switch
    {
        Let let => 1 + Size(let.Value) + Size(let.Body),
        Lambda inner => 1 + Size(inner.Body),
        Call call => 2 + Size(call.Target) + call.Args.Sum(Size),
        Items items => 1 + items.Values.Sum(Size),
        _ => 1
    };

    /// <param name="always">An operation asks for a typed delegate, which it may call any number of times.</param>
    internal Compiled? Find(Runtime.Closure closure, long count, Type a, Type? b, Type? wanted, bool always)
    {
        // An operation that keeps asking for what cannot be compiled should not pay for it every time.
        interpreted += always ? Worthwhile / 4 : count * size;
        bool worthwhile = Eager || interpreted >= next || always && next == Worthwhile;
        var known = variants;
        if (known.Length == 0 && !worthwhile) return null;
        try
        {
            foreach (var variant in known)
                if (variant.Fits(closure.Owner, a, b, wanted) && variant.Bind(closure) is { } bound) return bound;
        }
        // A captured expression failed. The interpreter reports it if the lambda gets that far.
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
        if (!worthwhile) return null;
        interpreted = 0;
        if (LambdaCompiler.Compile(closure, b == null ? [a] : [a, b], wanted) is not var (code, values))
        {
            next *= 4;
            return null;
        }
        next = Worthwhile;
        variants = [code, .. known.Take(MaxVariants - 1)];
        return code.With(closure, values);
    }
}

/// <summary>Where the arguments of a loop come from: the items of a list or a count from zero.</summary>
internal sealed class Source
{
    private readonly object[]? items;
    private readonly int offset, divide = 1, modulo = int.MaxValue;
    private object[]? boxes;
    private object? last;

    internal Source(object[] items, int offset = 0) => (this.items, this.offset) = (items, offset);
    /// <summary>The index, or the row or column for an index into a grid.</summary>
    internal Source(int divide = 1, int modulo = int.MaxValue) => (this.divide, this.modulo) = (divide, modulo);

    internal static readonly Source Index = new();

    /// <summary>The type of the first argument. Items of other types are interpreted.</summary>
    internal Type Type => items == null ? typeof(double) : items[offset].GetType();

    private double Count(int i) => (divide == 1 ? i : i / divide) % modulo;

    internal object At(int i)
    {
        if (items != null) return items[i + offset];
        double n = Count(i);
        if (divide > 1) return last is double same && same == n ? last : last = n;
        if (modulo == int.MaxValue) return n;
        boxes ??= new object[modulo];
        return boxes[(int)n] ??= n;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Read<T>(int i, [MaybeNullWhen(false)] out T value)
    {
        if (items == null)
        {
            double n = Count(i);
            value = Unsafe.As<double, T>(ref n);
            return true;
        }
        if (items[i + offset] is T item && (typeof(T).IsValueType || item.GetType() == typeof(T)))
        {
            value = item;
            return true;
        }
        value = default;
        return false;
    }
}

/// <summary>A lambda as typed code together with the values that it captured.</summary>
internal abstract class Compiled(LambdaCode code, Runtime.Closure closure, object?[] values)
{
    private protected static readonly object True = true, False = false;
    private protected readonly object?[] Values = values;
    private protected Runtime Runtime => closure.Owner;

    internal Type Result => code.Result;
    /// <summary>Any thread may call it.</summary>
    internal bool Threads => code.Threads;
    /// <summary>Rough number of simple steps for one item.</summary>
    internal int Steps { get; } = Measure(code, values);

    private static int Measure(LambdaCode code, object?[] values)
    {
        long steps = 5 + code.Steps;
        foreach (int list in code.Lists) steps += ((object[])values[list]!).Length;
        return (int)Math.Min(steps, int.MaxValue);
    }

    internal bool Fits(Type a, Type? b, Type? wanted) => code.Fits(Runtime, a, b, wanted);

    /// <summary>Nested too deeply for the interpreter, which then reports it.</summary>
    internal bool IsTooDeep => !Runtime.Reaches(code.Depth);

    /// <summary>Call it for a range of items until one needs the interpreter.</summary>
    /// <param name="results">An array of the result type, or an object[].</param>
    /// <returns>The index of that item, or the end of the range.</returns>
    internal abstract int Run(Source a, Source? b, int from, int to, Array results);

    /// <summary>Call it with its own result as the next first argument.</summary>
    internal virtual int Fold(ref object state, object[] items, int from, int to, object[]? states) => from;

    internal abstract bool TryCall(object a, object? b, [NotNullWhen(true)] out object? result);

    private protected static object Box<R>(R value) => value is bool flag ? flag ? True : False : value!;

    // The interpreter only runs on the thread of the evaluation. Work.For repeats the work there.
    private protected R Interpret<R>(object[] args) => Work.OnWorker
        ? throw new InvalidOperationException("This item needs the interpreter.")
        : Callback.Read<R>(closure.Interpret(args));

    private protected void Count()
    {
        if (!Work.Count()) Runtime.Tick();
    }
}

internal sealed class Compiled<A, R>(LambdaCode code, Runtime.Closure closure, object?[] values) : Compiled(code, closure, values)
{
    private readonly Code<A, R> run = (Code<A, R>)code.Function;

    internal static Compiled Create(LambdaCode code, Runtime.Closure closure, object?[] values) => new Compiled<A, R>(code, closure, values);

    /// <summary>The typed delegate that operations receive.</summary>
    internal R Invoke(A a)
    {
        Count();
        bool done = false;
        try
        {
            // The interpreter refuses an argument such as a point at infinity.
            if (Result<A>.IsValid(a))
            {
                var result = run(Values, a, ref done);
                if (done) return result;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return Interpret<R>([Result<A>.Box(a)]);
    }

    internal override int Run(Source a, Source? b, int from, int to, Array results)
    {
        int i = from;
        var typed = results as R[];
        var boxed = typed == null ? (object[])results : [];
        try
        {
            for (; i < to; i++)
            {
                bool done = false;
                if (!a.Read<A>(i, out var x)) return i;
                var result = run(Values, x, ref done);
                if (!done) return i;
                if (typed != null) typed[i] = result;
                else boxed[i] = Box(result);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return i;
    }

    internal override bool TryCall(object a, object? b, [NotNullWhen(true)] out object? result)
    {
        bool done = false;
        result = null;
        if (a is not A x) return false;
        try
        {
            var value = run(Values, x, ref done);
            if (done) result = Box(value);
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return result != null;
    }
}

internal sealed class Compiled<A, B, R>(LambdaCode code, Runtime.Closure closure, object?[] values) : Compiled(code, closure, values)
{
    private readonly Code<A, B, R> run = (Code<A, B, R>)code.Function;

    internal static Compiled Create(LambdaCode code, Runtime.Closure closure, object?[] values) => new Compiled<A, B, R>(code, closure, values);

    internal R Invoke(A a, B b)
    {
        Count();
        bool done = false;
        try
        {
            if (Result<A>.IsValid(a) && Result<B>.IsValid(b))
            {
                var result = run(Values, a, b, ref done);
                if (done) return result;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return Interpret<R>([Result<A>.Box(a), Result<B>.Box(b)]);
    }

    internal override int Run(Source a, Source? b, int from, int to, Array results)
    {
        int i = from;
        var typed = results as R[];
        var boxed = typed == null ? (object[])results : [];
        try
        {
            for (; i < to; i++)
            {
                bool done = false;
                if (!a.Read<A>(i, out var x) || !b!.Read<B>(i, out var y)) return i;
                var result = run(Values, x, y, ref done);
                if (!done) return i;
                if (typed != null) typed[i] = result;
                else boxed[i] = Box(result);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return i;
    }

    internal override int Fold(ref object state, object[] items, int from, int to, object[]? states)
    {
        // A state that changes its type needs the interpreter, or other code.
        if (typeof(A) != typeof(R) || state is not A current) return from;
        var source = new Source(items);
        int i = from;
        try
        {
            for (; i < to; i++)
            {
                bool done = false;
                if (!source.Read<B>(i, out var item)) break;
                var next = run(Values, current, item, ref done);
                if (!done) break;
                current = Unsafe.As<R, A>(ref next);
                if (states != null) states[i + 1] = Box(current);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        if (i > from) state = states != null ? states[i] : Box(current);
        return i;
    }

    internal override bool TryCall(object a, object? b, [NotNullWhen(true)] out object? result)
    {
        bool done = false;
        result = null;
        if (a is not A x || b is not B y) return false;
        try
        {
            var value = run(Values, x, y, ref done);
            if (done) result = Box(value);
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return result != null;
    }
}
