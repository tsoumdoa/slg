using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;

namespace Slg;

/// <summary>One overload of an operation, with a compiled adapter to the boxed calling convention.</summary>
internal sealed class TypedFunction
{
    private delegate object? Adapter(object[] args, Units units, bool convert);
    private Adapter? adapter;
    private readonly int[] ranks;

    internal Delegate Function { get; }
    /// <summary>Parameters the caller supplies, without Units.</summary>
    internal ParameterInfo[] Parameters { get; }
    internal int Required { get; }
    internal bool TakesTree { get; }
    /// <summary>Some parameter consumes a list, a tree or a function.</summary>
    internal bool Collects { get; }

    internal TypedFunction(Delegate function)
    {
        Function = function;
        Parameters = function.Method.GetParameters().Where(p => p.ParameterType != typeof(Units)).ToArray();
        Required = Parameters.Count(p => !p.HasDefaultValue);
        ranks = Array.ConvertAll(Parameters, p => RankOf(p.ParameterType));
        TakesTree = Parameters.Any(p => p.ParameterType == typeof(Tree));
        Collects = ranks.Any(r => r != 0);
    }

    // Number of list levels a parameter consumes. -1 takes the value whole.
    private static int RankOf(Type type)
    {
        if (type == typeof(Tree) || typeof(Delegate).IsAssignableFrom(type)) return -1;
        // A host type can also hold a whole list. Its name says so.
        string name = Conversions.NameOf(type);
        int rank = 0;
        while (name.EndsWith("[]", StringComparison.Ordinal)) { rank++; name = name[..^2]; }
        while (type.IsArray) type = type.GetElementType()!;
        return rank > 0 && type == typeof(object) ? -1 : rank;
    }

    internal bool Accepts(int count) => count >= Required && count <= Parameters.Length;

    /// <summary>The value has more list levels than the parameter consumes.</summary>
    internal bool IsDeeper(int index, object value)
    {
        return ranks[index] >= 0 && Depth(value, ranks[index] + 1) > ranks[index];

        static int Depth(object value, int limit)
        {
            if (value is not object[] items) return 0;
            int depth = 0;
            for (int i = 0; i < items.Length && depth + 1 < limit; i++) depth = Math.Max(depth, Depth(items[i], limit - 1));
            return depth + 1;
        }
    }

    /// <summary>A single item in a branch of a tree stands for itself here.</summary>
    internal bool TakesItem(int index) => index < ranks.Length && ranks[index] == 0;

    /// <summary>Every parameter can read the items inside its argument, however deep they are.</summary>
    internal bool Suits(object[] args)
    {
        for (int i = 0; i < args.Length; i++)
            if (!Suits(i, args[i])) return false;
        return true;
    }

    private bool Suits(int index, object value)
    {
        while (value is object[] items)
        {
            if (items.Length == 0) return true;
            value = items[0];
        }
        if (ranks[index] < 0) return true;
        string expected = Conversions.NameOf(Parameters[index].ParameterType).Replace("[]", "");
        return !Editing.IsType(expected) || Conversions.Score(Conversions.KindOf(value), expected) >= 0;
    }

    internal string Label(int index) => Snake(Parameters[index].Name!);

    internal string Describe()
    {
        var text = new StringBuilder("(");
        for (int i = 0; i < Parameters.Length; i++)
        {
            var p = Parameters[i];
            if (i > 0) text.Append(", ");
            if (p.HasDefaultValue) text.Append('[');
            text.Append(Label(i));
            string type = Conversions.NameOf(p.ParameterType);
            if (type != "Number") text.Append(": ").Append(type);
            if (!p.HasDefaultValue) continue;
            text.Append(p.DefaultValue switch
            {
                bool flag => flag ? " = true" : " = false",
                string words => $" = \"{words}\"",
                IFormattable number => " = " + number.ToString(null, CultureInfo.InvariantCulture),
                _ => ""
            }).Append(']');
        }
        return text.Append(") → ").Append(Conversions.NameOf(Function.Method.ReturnType)).ToString();
    }

    private static string Snake(string name) =>
        string.Concat(name.Select((c, i) => char.IsUpper(c) ? (i > 0 ? "_" : "") + char.ToLowerInvariant(c) : c.ToString()));

    /// <summary>The boxed result, or null when the arguments have other types.</summary>
    internal object? Invoke(object[] args, Units units, bool convert) => (adapter ??= Build())(args, units, convert);

    // Read every argument into a typed local, call the function directly and wrap its result.
    private Adapter Build()
    {
        var args = Expression.Parameter(typeof(object[]), "args");
        var units = Expression.Parameter(typeof(Units), "units");
        var convert = Expression.Parameter(typeof(bool), "convert");
        var done = Expression.Label(typeof(object));
        var locals = new List<ParameterExpression>();
        var body = new List<Expression>();
        var release = new List<Expression>();
        var passed = new List<Expression>();
        foreach (var p in Function.Method.GetParameters())
        {
            var type = p.ParameterType;
            if (type == typeof(Units)) { passed.Add(units); continue; }
            var local = Expression.Variable(type, p.Name);
            var value = Expression.ArrayIndex(args, Expression.Constant(locals.Count));
            var given = Expression.GreaterThan(Expression.ArrayLength(args), Expression.Constant(locals.Count));
            Expression read = Expression.IfThen(
                Expression.Not(Expression.Invoke(Static(typeof(Arg<>), type, "Read"), value, convert, local)),
                Expression.Return(done, Expression.Constant(null)));
            // The usual case needs no reader: the value already has this type.
            if (type.IsValueType && Nullable.GetUnderlyingType(type) == null && type != typeof(double))
                read = Expression.IfThenElse(Expression.TypeEqual(value, type), Expression.Assign(local, Expression.Unbox(value, type)), read);
            if (p.HasDefaultValue)
                read = Expression.IfThenElse(given, read, Expression.Assign(local, p.DefaultValue == null
                    ? Expression.Default(type) : Expression.Constant(p.DefaultValue, type)));
            body.Add(read);
            var item = type.IsArray ? type.GetElementType()! : type;
            if (typeof(IDisposable).IsAssignableFrom(item) && Static(typeof(Arg<>), item, "Shared") is ConstantExpression { Value: false })
                release.Add(Expression.IfThen(given, Expression.Call(
                    typeof(Arg).GetMethod("Release", BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type), local, value)));
            locals.Add(local);
            passed.Add(local);
        }
        Expression call = Expression.Invoke(Static(typeof(Result<>), Function.Method.ReturnType, "Box"), Function.Target == null
            ? Expression.Call(Function.Method, passed)
            : Expression.Call(Expression.Constant(Function.Target), Function.Method, passed));
        if (release.Count > 0) call = Expression.TryFinally(call, Expression.Block(release));
        body.Add(Expression.Label(done, call));
        return Expression.Lambda<Adapter>(Expression.Block(typeof(object), locals, body), args, units, convert).Compile();

        static Expression Static(Type generic, Type argument, string field) => Expression.Constant(
            generic.MakeGenericType(argument).GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!);
    }
}
