using System.Linq.Expressions;
using System.Reflection;

namespace Slg;

/// <summary>Turns a language function into the typed delegate an operation asks for.</summary>
internal static class Callback
{
    internal static T Create<T>(object function) where T : Delegate => Factory<T>.Create(function);

    /// <summary>The delegate needs no interpreter, so any thread can call it.</summary>
    internal static bool IsCompiled(Delegate function) => false;

    private static class Factory<T> where T : Delegate
    {
        internal static readonly Func<object, T> Create = Build();

        // The function sees language values, so arguments are wrapped as if they were results.
        private static Func<object, T> Build()
        {
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
            var invoke = typeof(T).GetMethod("Invoke")!;
            var function = Expression.Parameter(typeof(object), "function");
            var parameters = invoke.GetParameters().Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
            var call = Expression.Call(
                typeof(Callback).GetMethod(nameof(Call), hidden)!.MakeGenericMethod(invoke.ReturnType), function,
                Expression.NewArrayInit(typeof(object), parameters.Select(p =>
                    Expression.Call(typeof(Result<>).MakeGenericType(p.Type).GetMethod(nameof(Result<int>.Box), hidden)!, p))));
            return Expression.Lambda<Func<object, T>>(Expression.Lambda<T>(call, parameters), function).Compile();
        }
    }

    private static T Call<T>(object function, object[] args)
    {
        var value = Invoke(function, args);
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
