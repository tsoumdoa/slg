namespace Slg;

public static partial class Editing
{
    /// <summary>A call to insert for one displayed signature, or null for an older function. It takes
    /// its values from the operation's own examples, by parameter name and type.</summary>
    public static string? Snippet(string signature)
    {
        var shown = OpSignature.Parse(signature);
        if (!Catalog.Current.ByName.TryGetValue(shown.Name, out var op)) return null;
        var values = new Dictionary<(string Name, string Type), string>();
        foreach (var declared in Catalog.Current.Declared.Where(d => d.Name == op.Name))
        {
            var given = Arguments(declared.Example, op.Name, out bool piped);
            var overload = declared.Signatures.FirstOrDefault(s => given.Count + (piped ? 1 : 0) is var n && n >= s.Required && n <= s.Parameters.Length);
            for (int i = 0; overload != null && i < given.Count; i++)
            {
                var parameter = overload.Parameters[i + (piped ? 1 : 0)];
                values.TryAdd((parameter.Name, parameter.Type), given[i]);
            }
        }
        return $"{shown.Name}({string.Join(", ", shown.Parameters.Where(p => !p.Optional).Select(p => values.GetValueOrDefault((p.Name, p.Type)) ?? Sample(p)))})";
    }

    // The source text of each argument in the first call of a function.
    private static List<string> Arguments(string example, string name, out bool piped)
    {
        var found = new List<string>();
        int at = example.StartsWith(name + "(", StringComparison.Ordinal) ? 0 : example.IndexOf(" " + name + "(", StringComparison.Ordinal) + 1;
        piped = example[..at].TrimEnd().EndsWith("|>", StringComparison.Ordinal);
        int depth = 0, start = at + name.Length + 1;
        bool quoted = false;
        for (int i = start; i < example.Length; i++)
        {
            char c = example[i];
            if (c == '"') quoted = !quoted;
            if (quoted) continue;
            if (c is ',' or ')' && depth == 0)
            {
                if (example[start..i].Trim() is { Length: > 0 } text) found.Add(text);
                start = i + 1;
                if (c == ')') break;
            }
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
        }
        return found;
    }

    private static string Sample(OpSignature.Parameter parameter)
    {
        if (parameter.IsCallback)
        {
            var (from, to) = OpSignature.Callback(parameter.Type);
            string names = string.Join(", ", from.Select((_, i) => (char)('a' + i)));
            return (from.Length == 1 ? names : $"({names})") + " -> " + (IsType(to.Replace("[]", "")) ? Value(to) : "a");
        }
        return Value(parameter.Type);

        static string Value(string type)
        {
            int rank = OpSignature.RankOf(type);
            string value = type.Replace("[]", "").Split('|')[0].Trim() switch
            {
                "Point" or "Plane" or "Geometry" => "origin", "Vector" => ":Z", "Line" => "line(origin, point(1m, 0))",
                "Curve" or "Circle" => "circle(1m)", "Rectangle" => "rec(3m, 2m)", "Box" or "Brep" => "box(1m, 1m, 1m)",
                "Mesh" => "mesh(rec(2, 3).corners, [[0, 1, 2, 3]])", "Surface" => "extrude(circle(1m), :Z * 1m)",
                "Text" => "\"a\"", "Boolean" => "true", "Interval" => "interval(0, 1)", "Color" => "rgb(180, 90, 40)",
                "Transform" => "translation(:Z)", "Tree" => "tree([[1, 2], [3]])", "Function" => "a -> a", _ => "1"
            };
            return new string('[', rank) + value + new string(']', rank);
        }
    }
}
