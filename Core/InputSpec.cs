namespace Slg;

public sealed record InputSpec(Name Site, string? Type, string? From)
{
    public string Id => Site.Id;
    /// <summary>The value to use when nothing is connected.</summary>
    internal Expr? Default { get; init; }
    internal int Start { get; init; }
    internal int End { get; init; }
}
internal sealed record InputBlock(InputSpec[] Ports, Expr Body) : Expr;

public static class SlgTypes
{
    internal const string Profiles = "Line Curve Arc Ellipse Rectangle Circle";
    public const string Geometry = Profiles + " Plane Point Surface Brep Mesh Box Sphere Cylinder";
    internal static readonly string[] Names = (Geometry + " Vector Number Boolean Text List Tree Function Interval Transform Color Geometry Geo").Split(' ');
    public static IReadOnlyList<string> GuardNames { get; } = Array.AsReadOnly(Names);

    private static readonly HashSet<string> Curves = new(Profiles.Split(' '));
    private static readonly HashSet<string> Shapes = new(Geometry.Split(' '));

    internal static string Canonical(string type) => type == "Geo" ? "Geometry" : type;

    // The score is shared by overload dispatch and the editor. Curve is
    // narrower than Geometry. Neither changes the original analytic value.
    internal static int Score(string actual, string expected)
    {
        if (actual == expected) return 3;
        if (expected == "Curve" && Curves.Contains(actual)) return 2;
        if (expected == "Geometry" && Shapes.Contains(actual)) return 1;
        return -1;
    }

    public static bool Is(string? actual, string expected)
    {
        if (actual == null) return false;
        // Operations ask this for every item, and nearly always with the exact name.
        if (Score(actual, Canonical(expected)) >= 0) return true;
        string? known = Names.FirstOrDefault(t => t.Equals(expected, StringComparison.OrdinalIgnoreCase));
        return known != null && Score(actual, Canonical(known)) >= 0;
    }
}
