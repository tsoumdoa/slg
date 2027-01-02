using System.Collections.Frozen;

namespace Slg;

/// <summary>What SLG writes instead of a word or a symbol from another language.</summary>
internal static class Foreign
{
    // Names from shaders, Python, JavaScript and Grasshopper. A target with a space is an expression.
    private static readonly FrozenDictionary<string, string[]> Names = new (string Names, string[] Targets)[]
    {
        ("mix interpolate_linear", ["lerp"]),
        ("normalize normalise unitize", ["unit"]),
        ("saturate", ["clamp"]),
        ("length magnitude norm size", [".length", "len"]),
        ("frac", ["fract"]),
        ("inside", ["contains"]),
        ("reduce", ["fold"]),
        ("ceiling", ["ceil"]),
        ("concatenate append", ["concat"]),
        ("duplicate", ["repeat"]),
        ("cull", ["filter"]),
        ("populate", ["scatter"]),
        ("domain", ["interval"]),
        ("cull_duplicates unique", ["distinct"]),
        ("step", ["if x < edge then 0 else 1"]),
        ("fbm", ["fractal_noise"]),
        ("worley voronoi_noise", ["cell_noise"]),
        ("arctan", ["atan"]), ("arcsin", ["asin"]), ("arccos", ["acos"]),
        ("tangent", ["tangent_at"]),
        ("centroid", [".center"]),
        ("flip", ["reverse"]),
        ("partition_list", ["chunk"]),
        ("cross_reference", ["all_pairs"]),
        ("extents bounding_box", ["bounds"]),
    }.SelectMany(entry => entry.Names.Split(' ').Select(name => (name, entry.Targets))).ToFrozenDictionary(p => p.name, p => p.Targets, StringComparer.Ordinal);

    /// <summary>"mix is called lerp in SLG." Null unless this catalogue has that name.</summary>
    internal static string? Name(string name, IEnumerable<string> available)
    {
        if (!Names.TryGetValue(name, out var targets)) return null;
        var known = targets.Where(target => target.Contains(' ') || available.Contains(target)).ToArray();
        return known.Length == 0 ? null : $"{name} is {(known[0].Contains(' ') ? "written" : "called")} {string.Join(" or ", known)} in SLG.";
    }

    /// <summary>Values that other languages write with a name, which would otherwise become an input.</summary>
    internal static string? Value(string name) => name switch
    {
        "null" or "None" or "nil" => $"SLG has no {name}. Use an empty list [], or remove items with filter.",
        "True" or "False" => $"{name} is written {name.ToLowerInvariant()} in SLG.",
        _ => null
    };

    /// <summary>A word that starts a statement elsewhere, with the token after it.</summary>
    internal static string? Statement(string word, string next) => word switch
    {
        "let" or "var" or "const" => $"A name needs no '{word}'. Write {next} = 3",
        "def" or "function" => $"A function is a value with a name. Write {(next == "(" ? "f" : next)} = x -> x * 2 instead of '{word}'",
        "for" or "while" => "SLG has no loops. Use map for every item of a list, 0..n to count, or fold to carry a value along",
        "return" => "The last line is the result. Remove 'return'",
        _ => null
    };

    internal static string? Symbol(ReadOnlySpan<char> rest) => rest[0] switch
    {
        '=' when rest.StartsWith("=>") => "Use '->' for a function, e.g. x -> x * 2, or '>=' to compare",
        '*' when rest.StartsWith("**") => "Use '^' for a power, e.g. x^2",
        '=' or '*' => null,
        '&' => "Use 'and' instead of '&&'",
        '|' => "Use 'or' instead of '||'",
        '!' => "Use 'not' instead of '!'",
        '?' => "Use if c then a else b instead of '? :'",
        '\'' => "Use double quotes for text, e.g. \"A\"",
        '"' or '}' or ':' => "Unterminated text literal. Close it with a double quote",
        '$' when rest.StartsWith("$\"") => "Unterminated text literal. Close it with a double quote",
        var c => $"Unexpected character '{c}'"
    };
}
