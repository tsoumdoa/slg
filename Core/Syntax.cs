namespace Slg;

public abstract record Expr;
public sealed record Number(double Value, string Unit = "") : Expr;
public sealed record Name(string Id) : Expr
{
    internal int Line { get; init; }
    internal int Column { get; init; }
    internal bool InModule { get; init; }
    internal string Location => $"{(InModule ? "lib: " : "")}Line {Line}, column {Column}";
}
public sealed record Items(Expr[] Values) : Expr;
public sealed record Let(string Id, Expr Value, Expr Body) : Expr;
public sealed record Lambda(string[] Parameters, Expr Body) : Expr;
public sealed record Call(Expr Target, Expr[] Args) : Expr
{
    internal Name? Site { get; init; } = Target as Name;
    internal bool IsPipe { get; init; }
}

internal sealed record Outputs(string[] Labels, Expr[] Values) : Expr;

// Native functions operate on single items. Raw functions consume entire shapes.
public delegate object Native(object[] args);
public delegate object Raw(object[] args);
