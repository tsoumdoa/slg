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

        private static Func<object, T> Build()
        {
            var invoke = typeof(T).GetMethod("Invoke")!;
            var function = Expression.Parameter(typeof(object), "function");
            var parameters = invoke.GetParameters().Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
            var call = Expression.Call(
                typeof(Callback).GetMethod(nameof(Call), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(invoke.ReturnType),
                function, Expression.NewArrayInit(typeof(object), parameters.Select(p => Expression.Convert(p, typeof(object)))));
            return Expression.Lambda<Func<object, T>>(Expression.Lambda<T>(call, parameters), function).Compile();
        }
    }

    private static T Call<T>(object function, object[] args)
    {
        var value = Invoke(function, args);
        return Arg<T>.Read(value, true, out var result) ? result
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
