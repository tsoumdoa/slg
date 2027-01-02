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
        foreach (var declared in op.Parts)
        {
            if (ExampleArguments(declared.Example, op.Name, out bool piped) is not { } given) continue;
            int first = piped ? 1 : 0, count = first + given.Length;
            var overload = declared.Signatures.FirstOrDefault(s => count >= s.Required && count <= s.Parameters.Length);
            for (int i = 0; overload != null && i < given.Length; i++)
            {
                var parameter = overload.Parameters[first + i];
                values.TryAdd((parameter.Name, parameter.Type), given[i]);
            }
        }
        return $"{shown.Name}({string.Join(", ", shown.Parameters.Where(p => !p.Optional).Select(p => values.GetValueOrDefault((p.Name, p.Type)) ?? Sample(p)))})";
    }

    /// <summary>The source text of each argument in the first call of a function, or null without one.</summary>
    /// <param name="piped">A pipe supplies the first argument.</param>
    internal static string[]? ExampleArguments(string example, string name, out bool piped)
    {
        var tokens = Parser.ParseForPorts(example).Tokens;
        int at = 0;
        while (at < tokens.Count && (tokens[at].Text != name || tokens[at + 1].Text != "(")) at++;
        piped = at > 0 && at < tokens.Count && tokens[at - 1].Text == "|>";
        return at == tokens.Count ? null : OpSignature.Split(example, tokens[at + 1].Position + 1, out _).ToArray();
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
