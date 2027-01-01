namespace Slg;

/// <summary>The model scale. An operation that needs a length or a tolerance declares a
/// parameter of this type. SLG supplies it and leaves it out of the signature.</summary>
public readonly record struct Units(double Meter)
{
    public double Tolerance => Meter * 0.00001;
}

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
    private Op[]? parts;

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
    }

    public string Name { get; }
    public string Help { get; }
    public string Example { get; }

    /// <summary>Parameters and result to show instead of the derived ones, for example
    /// "(items: Item[], size) → Item[][]". Required for Native and Raw functions.</summary>
    public string[]? Shows { get; init; }

    /// <summary>Types that lack this property although they convert to its parameter, such as "Line" for .area.
    /// The editor does not offer it there.</summary>
    public string Except { get; init; } = "";

    /// <summary>The example calls the Rhino kernel, so headless tests only compile it.</summary>
    public bool NeedsRhino { get; init; }

    /// <summary>Only known from its description, because the host that runs it is not loaded.</summary>
    internal bool IsDescribed { get; init; }

    internal bool IsTyped => functions[0] is not (Native or Raw);
    /// <summary>Lists are matched around its parameters.</summary>
    internal bool Matches => IsTyped || IsDescribed;
    internal TypedFunction[] Typed => typed ??= parts?.Where(p => p.IsTyped).SelectMany(p => p.Typed).ToArray()
        ?? Array.ConvertAll(functions, f => new TypedFunction(f));

    // Derived on first use, after the host has named its types.
    internal OpSignature[] Signatures => signatures ??= parts != null ? parts.SelectMany(p => p.Signatures).DistinctBy(s => s.Text).ToArray()
        : Shows != null
        ? Array.ConvertAll(Shows, text => OpSignature.Parse(Name + text))
        : IsTyped ? Typed.Select(f => OpSignature.Parse(Name + f.Describe())).DistinctBy(s => s.Text).ToArray()
        : throw new InvalidOperationException($"{Name} needs Shows to describe its parameters.");

    /// <summary>The value the runtime calls: Native for item-by-item operations, otherwise Raw.</summary>
    /// <param name="fallback">An older function of this name, tried when no overload fits.</param>
    public Delegate Bind(Units units, Delegate? fallback = null) =>
        IsTyped ? new TypedOp(this, units, fallback).Callable : functions[0];

    internal static Op Combine(IEnumerable<Op> declarations)
    {
        var parts = declarations.ToArray();
        if (parts.Length == 1) return parts[0];
        if (!parts.All(p => p.Matches)) throw new InvalidOperationException($"{parts[0].Name} has a Raw declaration, so it cannot gain overloads.");
        return new(parts[0].Name, parts[0].Help, parts[0].Example, parts.Where(p => p.IsTyped).SelectMany(p => p.functions).ToArray())
            { parts = parts, NeedsRhino = parts[0].NeedsRhino, Except = string.Join(' ', parts.Select(p => p.Except).Where(e => e.Length > 0)) };
    }
}
