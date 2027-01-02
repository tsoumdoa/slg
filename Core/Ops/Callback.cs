using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Slg;

/// <summary>Turns a language function into the typed delegate an operation asks for.</summary>
internal static class Callback
{
    internal static T Create<T>(object function) where T : Delegate => Typed<T>.Compile(function) ?? Typed<T>.Interpret(function);

    /// <summary>The delegate needs no interpreter, so any thread can call it.</summary>
    internal static bool IsCompiled(Delegate function) => function.Target is Compiled { Threads: true };

    private static class Typed<T> where T : Delegate
    {
        private static readonly MethodInfo Signature = typeof(T).GetMethod("Invoke")!;
        private static readonly Type[] Parameters = Array.ConvertAll(Signature.GetParameters(), p => p.ParameterType);
        private static readonly bool CanCompile = Parameters.Length is 1 or 2
            && !Array.Exists(Parameters, p => p == typeof(object) || p.IsArray || p.IsByRef || p == typeof(Tree) || typeof(Delegate).IsAssignableFrom(p));

        internal static readonly Func<object, T> Interpret = Build();

        internal static T? Compile(object function) => CanCompile
            && Find(function, 1, Parameters[0], Parameters.ElementAtOrDefault(1), Signature.ReturnType, always: true) is { } code
            ? (T)Delegate.CreateDelegate(typeof(T), code, "Invoke") : null;

        // The function sees language values, so arguments are wrapped as if they were results.
        private static Func<object, T> Build()
        {
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
            var function = Expression.Parameter(typeof(object), "function");
            var parameters = Parameters.Select(p => Expression.Parameter(p)).ToArray();
            var call = Expression.Call(
                typeof(Callback).GetMethod(nameof(Call), hidden)!.MakeGenericMethod(Signature.ReturnType), function,
                Expression.NewArrayInit(typeof(object), parameters.Select(p =>
                    Expression.Call(typeof(Result<>).MakeGenericType(p.Type).GetMethod(nameof(Result<int>.Box), hidden)!, p))));
            return Expression.Lambda<Func<object, T>>(Expression.Lambda<T>(call, parameters), function).Compile();
        }
    }

    /// <summary>Compiled code for a function and the types of its arguments, or null when interpreting is the
    /// only way or takes less time.</summary>
    internal static Compiled? Find(object function, long count, Type a, Type? b, Type? wanted = null, bool always = false)
    {
        // Operations can count with int, while an int in a list stays one.
        if (!Supports(a) || b != null && !Supports(b)) return null;
        var closure = ((function as Delegate)?.Target ?? function) switch
        {
            Runtime.Closure c => c,
            Runtime.OverloadSet set => set.Select(a, b),
            TypedOp op => op.AsClosure(b == null ? 1 : 2),
            _ => null
        };
        return closure?.Find(count, a, b, wanted, always) is { IsTooDeep: false } code ? code : null;

        bool Supports(Type type) => (always || type != typeof(int)) && type != typeof(object[]) && type != typeof(Tree) && type != typeof(float)
            && type != typeof(long) && !typeof(Delegate).IsAssignableFrom(type);
    }

    private static T Call<T>(object function, object[] args) => Read<T>(Invoke(function, args));

    /// <summary>A result as the type the operation expects.</summary>
    internal static T Read<T>(object value)
    {
        // Nothing is matched around a result, so a list can be one too.
        if (typeof(T) == typeof(object)) return (T)value;
        // The operation keeps what this converts to, so only the garbage collector knows when it ends.
        var attempt = new Attempt(default, converts: true);
        return Arg<T>.Read(value, ref attempt, out var result) ? result
            : throw new ArgumentException($"The function must return {Conversions.NameOf(typeof(T))}, received {Conversions.KindOf(value)}.");
    }

    /// <summary>Call a Native or Raw value, matching lists around a Native one.</summary>
    internal static object Invoke(object function, object[] args)
    {
        if (function is Raw raw) return raw(args);
        var native = (Native)function;
        return Array.Exists(args, static a => a is object[] or Tree) ? Shapes.Lift(row => native(row), args) : native(args);
    }
}
