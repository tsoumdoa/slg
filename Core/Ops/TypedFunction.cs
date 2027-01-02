using System.Globalization;
using System.Reflection;

namespace Slg;

/// <summary>One overload of an operation.</summary>
internal sealed class TypedFunction(string name, Delegate function)
{
    private Reader[]? readers;
    private Adapter? adapter;
    private OpSignature? signature;

    internal Delegate Function => function;
    /// <summary>Parameters the caller supplies, without Units.</summary>
    internal ParameterInfo[] Parameters { get; } = function.Method.GetParameters().Where(p => p.ParameterType != typeof(Units)).ToArray();
    // Asking a parameter for its default is slow.
    private readonly int required = function.Method.GetParameters().Count(p => p.ParameterType != typeof(Units) && !p.HasDefaultValue);

    internal OpSignature Signature => signature ??= new(name,
        Array.ConvertAll(Parameters, p => new OpSignature.Parameter(Snake(p.Name!), Conversions.NameOf(p.ParameterType), p.HasDefaultValue, Written(p.DefaultValue))),
        Conversions.NameOf(function.Method.ReturnType));

    internal bool Takes(int count) => count >= required && count <= Parameters.Length;

    /// <summary>The boxed result, or null when the arguments have other types.</summary>
    internal object? Invoke(object[] args, ref Attempt attempt)
    {
        if (!Takes(args.Length)) return null;
        if (adapter == null)
        {
            // Most overloads of an operator are never used, so rule them out before building an adapter.
            readers ??= Array.ConvertAll(Parameters, p => Reader.Of(p.ParameterType));
            for (int i = 0; i < args.Length; i++)
                if (!readers[i].Suits(args[i], attempt.Converts)) return null;
            adapter = Adapter.For(function);
        }
        return adapter.Invoke(args, ref attempt);
    }

    private static string Snake(string name) =>
        string.Concat(name.Select((c, i) => char.IsUpper(c) ? (i > 0 ? "_" : "") + char.ToLowerInvariant(c) : c.ToString()));

    private static string Written(object? value) => value switch
    {
        bool flag => flag ? "true" : "false",
        string text => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t") + "\"",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => ""
    };
}
