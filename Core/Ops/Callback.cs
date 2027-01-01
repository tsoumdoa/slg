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

        private static Func<object, T> Build()
        {
            var function = Expression.Parameter(typeof(object), "function");
            var parameters = Parameters.Select(p => Expression.Parameter(p)).ToArray();
            var call = Expression.Call(
                typeof(Callback).GetMethod(nameof(Call), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(Signature.ReturnType),
                function, Expression.NewArrayInit(typeof(object), parameters.Select(Box)));
            return Expression.Lambda<Func<object, T>>(Expression.Lambda<T>(call, parameters), function).Compile();
        }

        private static Expression Box(ParameterExpression p) => p.Type == typeof(int)
            ? Expression.Convert(Expression.Convert(p, typeof(double)), typeof(object))
            : p.Type.IsArray && p.Type != typeof(object[])
                ? Expression.Invoke(Expression.Constant(Conversions.Rules(p.Type).Box), p)
            : Expression.Convert(p, typeof(object));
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
    internal static T Read<T>(object value) => Arg<T>.Read(value, true, out var result) ? result
        : throw new ArgumentException($"The function must return {Conversions.NameOf(typeof(T))}, received {Conversions.KindOf(value)}.");

    /// <summary>Call a Native or Raw value, matching lists around a Native one.</summary>
    internal static object Invoke(object function, object[] args)
    {
        if (function is Raw raw) return raw(args);
        var native = (Native)function;
        return Array.Exists(args, static a => a is object[] or Tree) ? Shapes.Lift(row => native(row), args) : native(args);
    }
}
