namespace Slg;

/// <summary>The model scale. An operation that needs a length or a tolerance declares a
/// parameter of this type. SLG supplies it and leaves it out of the signature.</summary>
public readonly record struct Units(double Meter)
{
    public double Tolerance => Meter * 0.00001;
}

/// <summary>Any value, taken whole: a list or a tree stays together, such as the state that a function
/// passes on to its next call. A parameter of type object takes one item instead.</summary>
public readonly record struct Value(object Inner);

/// <summary>
/// One operation of the language, declared once as ordinary typed functions. Argument
/// conversion, list and tree matching, completion, signature help, type inference, the F1
/// reference and compiled callbacks are all derived from this declaration.
/// </summary>
/// <remarks>
/// <para>A parameter of type T takes one item, so lists of T are matched item by item.
/// T[] consumes a list and T[][] consumes rows. object[] consumes any list as a whole.
/// A delegate such as Func&lt;double, double&gt; receives a language function.</para>
/// <para>Throw ArgumentException with a helpful message for values outside the domain. Results
/// that are not finite are rejected for you. Never modify or return an argument: lists and
/// geometry still belong to the wire they came from.</para>
/// </remarks>
public sealed class Op
{
    private readonly Delegate[] functions;
    private OpSignature[]? signatures;
    private TypedFunction[]? typed;

    /// <param name="name">Name in the language. Start with a dot to declare a property.</param>
    /// <param name="help">One sentence for the reference.</param>
    /// <param name="example">A complete script that calls the first overload. The tests run it and the editor
    /// inserts it as a template.</param>
    /// <param name="functions">One typed function per overload, or a single Native or Raw.</param>
    public Op(string name, string help, string example, params Delegate[] functions)
    {
        if (functions.Length == 0) throw new ArgumentException($"{name} needs a function.");
        Name = name;
        Help = help;
        Example = example;
        this.functions = functions;
        Parts = [this];
    }

    public string Name { get; }
    public string Help { get; }
    public string Example { get; }

    /// <summary>Parameters and result to show instead of the derived ones, in the order of the functions, for
    /// example "(items: Item[], size) → Item[][]". Required for Native and Raw functions. Functions that differ
    /// only in speed repeat the same text, which then appears once.</summary>
    public string[]? Shows { get; init; }

    /// <summary>The example calls the Rhino kernel, so headless tests only compile it.</summary>
    public bool NeedsRhino { get; init; }

    /// <summary>Only known from its description, because the host that runs it is not loaded.</summary>
    internal bool IsDescribed { get; init; }

    /// <summary>The declarations that share this name.</summary>
    internal Op[] Parts { get; private init; }

    internal bool IsTyped => functions[0] is not (Native or Raw);
    internal TypedFunction[] Typed => typed ??= Parts is [var single] ? Array.ConvertAll(functions, f => new TypedFunction(Name, f))
        : [.. Parts.Where(p => p.IsTyped).SelectMany(p => p.Typed)];

    // Derived on first use, after the host has named its types.
    internal OpSignature[] Signatures => signatures ??= Parts.Length > 1 ? Distinct(Parts.SelectMany(p => p.Signatures))
        : Shows != null ? Distinct(Shows.Select(text => OpSignature.Parse(Name + text)))
        : IsTyped ? Distinct(Typed.Select(f => f.Signature))
        : throw new InvalidOperationException($"{Name} needs Shows to describe its parameters.");

    private static OpSignature[] Distinct(IEnumerable<OpSignature> all) => all.DistinctBy(s => s.Text).ToArray();

    /// <summary>Some overload takes a function here.</summary>
    internal bool IsCallback(int index)
    {
        foreach (var signature in Signatures)
            if (index < signature.Parameters.Length && signature.Parameters[index].IsCallback) return true;
        return false;
    }

    /// <summary>The value the runtime calls: Native for item-by-item operations, otherwise Raw.</summary>
    /// <param name="fallback">An older function of this name, tried when no overload fits.</param>
    public Delegate Bind(Units units, Delegate? fallback = null) =>
        IsTyped ? new TypedOp(this, units, fallback).Callable : functions[0];

    internal static Op Combine(IEnumerable<Op> declarations)
    {
        var parts = declarations.ToArray();
        var first = parts[0];
        if (parts.Length == 1) return first;
        if (!parts.All(p => p.IsTyped || p.IsDescribed))
            throw new InvalidOperationException($"{first.Name} has a Raw declaration, so it cannot gain overloads.");
        // One line of help for each thing the name does.
        return new(first.Name, string.Join('\n', parts.Select(p => p.Help).Distinct()), first.Example, parts.Where(p => p.IsTyped).SelectMany(p => p.functions).ToArray())
            { Parts = parts, NeedsRhino = first.NeedsRhino };
    }
}
