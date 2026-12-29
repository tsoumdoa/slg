using System.Text.RegularExpressions;

namespace Slg;

public static class Editing
{
    // Moving a pipe to a new line is legal. Moving a call's opening parenthesis
    // across a newline is not. Preserve the other statement and comment boundaries.
    public static string Format(string source)
    {
        Parser.Parse(source);
        var rows = new List<string>();
        int depth = 0;
        foreach (var raw in source.ReplaceLineEndings("\n").Split('\n'))
        {
            int comment = raw.IndexOf("//", StringComparison.Ordinal);
            string code = (comment < 0 ? raw : raw[..comment]).Trim();
            string tail = comment < 0 ? "" : raw[comment..].TrimEnd();
            var parts = code.Split("|>");
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i].Trim();
                part = Regex.Replace(part, @"\s*(?<![=!<>])=(?!=)\s*", " = ");
                part = Regex.Replace(part, @"\s*->\s*", " -> ");
                part = Regex.Replace(part, @"\s*([,:])\s*", "$1 ");
                if (i == 0 && part == "" && parts.Length > 1) continue;
                int level = depth + (i > 0 ? 1 : 0);
                if (part.Length > 0 && ")]}".Contains(part[0])) level--;
                var line = new string(' ', Math.Clamp(level, 0, 128) * 2) + (i > 0 ? "|> " : "") + part;
                if (i == parts.Length - 1 && tail != "") line += (part == "" ? "" : "  ") + tail;
                rows.Add(line.TrimEnd());
                foreach (char ch in part)
                    depth += ch is '(' or '[' or '{' ? 1 : ch is ')' or ']' or '}' ? -1 : 0;
            }
        }
        var result = string.Join("\n", rows).TrimEnd();
        Parser.Parse(result);
        return result;
    }

    private static readonly string[] Signatures =
    [
        "point(x, y, [z]) → Point", "vector(x, y, [z]) → Vector", "line(start: Point, end: Point) → Line",
        "rec([corner: Point], width, height) → Rectangle", "circle([center: Point], radius) → Circle",
        "move(geometry, offset: Vector) → same type", "trim(curve, from, to) → Curve   0 ≤ from < to ≤ 1",
        "polyline(points) → Curve", "divide(curve, count) → Point[]", "extrude(curve, direction: Vector) → Surface",
        "map(items, function) → List", "filter(items, predicate) → List", "sort_by(items, key) → List",
        "len(items) → Number", "at(items, index) → Item", "take(items, count) → List", "chunk(items, size) → List",
        "reverse(items) → List", "sum(items) → Number", "average(items) → Number",
        "tree(items) → Tree", "graft(items) → Tree", "flatten(items) → List", "paths(tree) → List",
        "branch(tree, path) → List", "branches(tree, function) → Tree", "shortest(a, b, function)",
        "longest(a, b, function)", "cycle(a, b, function)", "strict(a, b, function)"
    ];

    private static readonly Dictionary<string, string> Members = new()
    {
        ["Point"] = "x y z", ["Vector"] = "x y z length", ["Line"] = "start end length",
        ["Curve"] = "start end length", ["Circle"] = "center radius length area",
        ["Rectangle"] = "center width height area length"
    };

    public static string? Signature(string prefix)
    {
        prefix = Regex.Replace(prefix, @"//[^\n]*", "");
        int depth = 0;
        for (int i = prefix.Length - 1; i >= 0; i--)
        {
            if (prefix[i] == ')') depth++;
            if (prefix[i] != '(') continue;
            if (depth > 0) { depth--; continue; }
            string name = Regex.Match(prefix[..i], @"\w+\s*$").Value.Trim();
            var signature = Signatures.FirstOrDefault(s => s.StartsWith(name + "(", StringComparison.Ordinal));
            if (signature != null) return signature;
        }
        return null;
    }

    public static string[] Complete(string prefix, IEnumerable<string>? extra = null)
    {
        string word = Regex.Match(prefix, @"\w*$").Value;
        string left = prefix[..(prefix.Length - word.Length)].TrimEnd();
        IEnumerable<string> candidates;
        if (left.EndsWith('.'))
        {
            var types = new Dictionary<string, string> { ["origin"] = "Point", ["x"] = "Vector", ["y"] = "Vector", ["z"] = "Vector" };
            string Infer(Expr expr) => expr switch
            {
                Name n => types.GetValueOrDefault(n.Id, ""),
                Call { Target: Name n } call => n.Id switch
                {
                    "move" when call.Args.Length > 0 => Infer(call.Args[0]),
                    ".center" or ".start" or ".end" => "Point",
                    _ => Signatures.FirstOrDefault(s => s.StartsWith(n.Id + "(", StringComparison.Ordinal))
                        ?.Split('→').Last().Trim().Split(' ')[0] ?? ""
                },
                _ => ""
            };
            string type = "";
            try
            {
                // Recover simple receivers inside an unfinished call or output declaration.
                string candidate = left[..^1];
                Expr expr;
                try { expr = Parser.Parse(candidate); }
                catch (FormatException)
                {
                    string receiver = Regex.Match(candidate, @"[A-Za-z_]\w*(?:\.\w+)*$").Value;
                    int boundary = candidate.LastIndexOfAny(['\n', ';']);
                    expr = Parser.Parse(candidate[..(boundary + 1)] + receiver);
                }
                while (expr is Let let) { types[let.Id] = Infer(let.Value); expr = let.Body; }
                type = Infer(expr);
            }
            catch (FormatException) { /* Incomplete expressions get the full member list. */ }
            candidates = (Members.TryGetValue(type, out var names) ? names : string.Join(" ", Members.Values))
                .Split(' ').Distinct().Select(m => m + " → " + (m is "center" or "start" or "end" ? "Point" : "Number"));
        }
        else
        {
            var locals = Regex.Matches(left, @"\b[A-Za-z_]\w*(?=\s*(?:=(?!=)|->))").Select(m => m.Value);
            candidates = Signatures.Concat(locals).Concat(extra ?? []).Concat(["origin", "x", "y", "z", "pi", "true", "false", "out"]);
        }
        return candidates.Where(s => s.StartsWith(word, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
    }
}
