namespace Slg;

// A disconnected socket may be in a branch that is never taken. Defer the
// error until the expression actually reads the input.
public sealed record MissingInput(string Id);
public sealed record InvalidInput(string Message);

public abstract record Expr;
public sealed record Text(string Value) : Expr;
public sealed record Number(double Value, string Unit = "") : Expr
{
    internal const string Units = "mm cm m km in ft yd deg rad turn pi tau";

    /// <summary>What to multiply the value by, where a meter has this many model units. Null for an unknown unit.</summary>
    internal static double? Scale(string unit, double meter) => unit switch
    {
        "" or "rad" => 1,
        "mm" => meter / 1000, "cm" => meter / 100, "m" => meter, "km" => meter * 1000,
        "in" => meter * 0.0254, "ft" => meter * 0.3048, "yd" => meter * 0.9144,
        "deg" => Math.PI / 180, "turn" or "tau" => Math.Tau, "pi" => Math.PI,
        _ => null
    };
}
public sealed record Name(string Id) : Expr
{
    public int Line { get; init; }
    public int Column { get; init; }
    internal bool InModule { get; init; }
    /// <summary>False for operators and members, which a script cannot define.</summary>
    internal bool IsIdentifier => Id.Length > 0 && (char.IsAsciiLetter(Id[0]) || Id[0] is '_' or '$' && Id.Length > 1);
    internal string Location => $"{(InModule ? "lib: " : "")}Line {Line}, column {Column}";
}
public sealed record Items(Expr[] Values) : Expr
{
    /// <summary>Some value is a call to "...", which adds the items of a list instead of the list.</summary>
    internal bool Spreads { get; init; }
}
public sealed record Let(string Id, Expr Value, Expr Body) : Expr
{
    /// <summary>The value is a function that may call itself by this name.</summary>
    internal bool Recursive { get; init; }
}
public sealed record Lambda(string[] Parameters, Expr Body) : Expr
{
    public string?[] Types { get; init; } = new string?[Parameters.Length];
    public Expr?[] Defaults { get; init; } = new Expr?[Parameters.Length];
    /// <summary>Its compiled code, which a slider drag reuses.</summary>
    internal LambdaProfile? Profile { get; set; }

    // Typed supplied parameters take precedence over generic ones. Among
    // equally specific signatures, prefer the one requiring fewer defaults.
    internal int Match(string[] types)
    {
        if (types.Length > Parameters.Length ||
            types.Length < Parameters.Length && Defaults[types.Length] == null) return -1;
        int exact = 0;
        bool unknown = false;
        for (int i = 0; i < types.Length; i++)
        {
            if (Types[i] == null) continue;
            if (types[i] is "" or "?") unknown = true;
            else
            {
                int score = SlgTypes.Score(types[i], Types[i]!);
                if (score < 0) return -1;
                exact += score;
            }
        }
        // The parser admits at most 16,384 tokens.
        return unknown ? -2 : (exact + 1) * 16384 - (Parameters.Length - types.Length);
    }

    internal string Signature => "(" + string.Join(", ", Parameters.Select((name, i) =>
        name + (Types[i] == null ? "" : ": " + Types[i]) + (Defaults[i] == null ? "" : " = ..."))) + ")";
}
public sealed record Call(Expr Target, Expr[] Args) : Expr
{
    internal Name? Site { get; init; } = Target as Name;
    internal bool IsCallback(int i) => Target is Name op
        // Without a seed the function moves up.
        && (Args.Length == 2 && op.Id is "fold" or "scan" ? i == 1 : IsCallback(op.Id, i));
    public static bool IsCallback(string operation, int i) => operation switch
    {
        "min_by" or "max_by" or "sum_by" or "tabulate" => i == 1,
        "grid" => i == 2,
        "filter_map" => i is 1 or 2,
        "map" or "flat_map" or "group_by" or "pairwise" or "filter" or "sort_by" or "partition" or "indices" or "branches" or "map_index" or "filter_index"
            or "map_branches" or "filter_branches" or "repath" => i == 1,
        "longest" or "shortest" or "cycle" or "strict" or "match_parent" or "fold" or "scan" => i == 2,
        _ => Catalog.IsCallback(operation, i)
    };
    /// <summary>How the runtime evaluates this call, unless the script defines a function with the same name.</summary>
    internal Operation Operation { get; } = Target is not Name op ? Operation.Function : op.Id switch
    {
        "if" or "and" or "or" => Operation.Logic,
        "+" or "-" or "*" or "/" or "%" or "^" or "==" or "!=" or "<" or ">" or "<=" or ">=" when Args.Length == 2 => Operation.Binary,
        "-u" or "not" or "len" or "sum" or "average" or "reverse" when Args.Length == 1 => Operation.Unary,
        "map" or "filter" or "sort_by" when Args.Length == 2 => Operation.Callback,
        "at" when Args.Length == 2 => Operation.At,
        "try" => Operation.Try,
        _ => Runtime.Forms.Contains(op.Id) ? Operation.Form : Operation.Function
    };
    internal bool IsPipe { get; init; }
    internal bool IsCache { get; init; }
}

internal enum Operation : byte { Function, Binary, Unary, Logic, Callback, At, Try, Form }

public sealed record OutputRename(Name Site, string From)
{
    public string Id => Site.Id;
    internal int Start { get; init; }
    internal int End { get; init; }
}

internal sealed record Outputs(string[] Labels, Expr[] Values) : Expr
{
    internal IReadOnlyList<OutputRename> Renames { get; init; } = [];
    internal PipeOutput[] Pipes { get; init; } = [];
}

// Native functions operate on single items. Raw functions consume entire shapes.
public delegate object Native(object[] args);
public delegate object Raw(object[] args);
