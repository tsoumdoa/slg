using System.Text.RegularExpressions;

namespace Slg;

public static partial class Editing
{
    private static readonly string[] Signatures =
    [
        "point(x, y, [z]) → Point", "vector(x, y, [z]) → Vector", "line(start: Point, end: Point) → Line",
        "rec([corner: Point], width, height) → Rectangle", "circle([center: Point], radius) → Circle",
        "move(geometry, offset: Vector) → same type", "trim(curve, from, to) → Curve   0 ≤ from < to ≤ 1",
        "point_at(profile, t) → Point   0 ≤ t ≤ 1", "polyline(points) → Curve",
        "divide(curve, count) → Point[]", "extrude(curve, direction: Vector) → Surface",
        "map(items, function) → List", "filter(items, predicate) → List", "sort_by(items, key) → List",
        "len(items) → Number", "at(items, index) → Item", "take(items, count) → List", "chunk(items, size) → List",
        "reverse(items) → List", "sum(items) → Number", "average(items) → Number",
        "tree(items) → Tree", "graft(items) → Tree", "flatten(items) → List", "paths(tree) → List",
        "branch(tree, path) → List", "branches(tree, function) → Tree", "shortest(a, b, function)",
        "longest(a, b, function)", "cycle(a, b, function)", "strict(a, b, function)"
    ];

    private static readonly Dictionary<string, string> Members = new()
    {
        ["Point"] = "x y z", ["Vector"] = "x y z length", ["Line"] = "start end length direction",
        ["Curve"] = "start end length closed", ["Circle"] = "center radius diameter length area",
        ["Rectangle"] = "center width height area length corners"
    };

    private static string MemberType(string member) => member switch
    {
        "center" or "start" or "end" => "Point",
        "corners" => "Point[]",
        "direction" => "Vector",
        "closed" => "Boolean",
        _ => "Number"
    };

    public static string? Signature(string prefix, IReadOnlyDictionary<string, string>? types = null)
    {
        prefix = Regex.Replace(prefix, @"//[^\n]*", "");
        int depth = 0;
        for (int i = prefix.Length - 1; i >= 0; i--)
        {
            if (prefix[i] == ')') depth++;
            if (prefix[i] != '(') continue;
            if (depth > 0) { depth--; continue; }
            var token = Regex.Match(prefix[..i], @"\w+\s*$");
            string name = token.Value.Trim();
            var signature = Signatures.FirstOrDefault(s => s.StartsWith(name + "(", StringComparison.Ordinal));
            if (signature == null) continue;
            string before = prefix[..token.Index].TrimEnd();
            if (!before.EndsWith("|>", StringComparison.Ordinal)) return signature;
            return PipeSignature(signature, Receiver(before, types));
        }
        return null;
    }

    private static string PipeSignature(string signature, string receiver)
    {
        int open = signature.IndexOf('('), close = signature.IndexOf(')');
        switch (signature[..open])
        {
            case "rec":
                return receiver switch
                {
                    "Point" => "rec(width, height) → Rectangle",
                    "Number" => "rec(height) → Rectangle",
                    _ => "rec([width,] height) → Rectangle"
                };
            case "circle":
                return receiver switch
                {
                    "Point" => "circle(radius) → Circle",
                    "Number" => "circle() → Circle",
                    _ => "circle([radius]) → Circle"
                };
            case "trim" when receiver == "Line": return "trim(from, to) → Line   0 ≤ from < to ≤ 1";
            case "move" when receiver != "": return $"move(offset: Vector) → {receiver}";
            default:
                int comma = signature.IndexOf(',', open, close - open);
                return signature[..(open + 1)] + signature[(comma < 0 ? close : comma + 1)..].TrimStart();
        }
    }

    // The parser lowers pipes to calls. A temporary call at the caret lets the same
    // analysis handle both notations, including intervening lambdas and lists.
    private static string Receiver(string left, IReadOnlyDictionary<string, string>? types)
    {
        var closing = new Stack<char>();
        foreach (char c in left)
        {
            if (c is '(' or '[' or '{') closing.Push(c switch { '(' => ')', '[' => ']', _ => '}' });
            if (c is ')' or ']' or '}' && (!closing.TryPop(out char close) || close != c)) return "";
        }
        string candidate = left + TypeProbe.Cursor + new string(closing.ToArray());
        Expr root;
        try { root = Parser.Parse(candidate); }
        catch (FormatException)
        {
            // When the draft ends inside a binding, supply its missing final expression.
            try { root = Parser.Parse(candidate + "\n0"); }
            catch (FormatException) { return ""; }
        }
        var probe = new TypeProbe(types);
        probe.Analyze(root);
        return probe.Receiver;
    }

    private static bool Accepts(string signature, string type) => signature.Split('(')[0] switch
    {
        "point" or "vector" or "sum" or "average" => type == "Number",
        "rec" or "circle" => type is "Point" or "Number",
        "line" or "polyline" => type == "Point",
        "move" => type is "Point" or "Line" or "Curve" or "Circle" or "Rectangle" or "Surface",
        "point_at" or "divide" or "extrude" or "trim" => type is "Line" or "Curve" or "Rectangle" or "Circle",
        _ => true
    };

    public static string[] Complete(string prefix, IEnumerable<string>? extra = null,
        IReadOnlyDictionary<string, string>? types = null)
    {
        if (prefix[(prefix.LastIndexOf('\n') + 1)..].Contains("//")) return [];
        prefix = Regex.Replace(prefix, @"//[^\n]*", "");
        string word = Regex.Match(prefix, @"\w*$").Value;
        string left = prefix[..(prefix.Length - word.Length)].TrimEnd();
        IEnumerable<string> candidates;
        if (left.EndsWith('.'))
        {
            string type = Receiver(left, types);
            if (type is "Number" or "Boolean" or "Surface" or "Text") return [];
            candidates = (Members.TryGetValue(type, out var names) ? names : string.Join(" ", Members.Values))
                .Split(' ').Distinct().Select(m => m + " → " + MemberType(m));
        }
        else
        {
            var locals = Regex.Matches(left, @"\b[A-Za-z_]\w*(?=\s*(?:=(?!=)|->))").Select(m => m.Value);
            bool pipe = left.EndsWith("|>", StringComparison.Ordinal);
            string type = pipe ? Receiver(left, types) : "";
            var functions = pipe
                ? Signatures.Where(s => type == "" || Accepts(s, type)).Select(s => PipeSignature(s, type))
                : Signatures;
            var values = locals.Concat(extra ?? []).Concat(types?.Keys ?? []).Distinct()
                .Select(id => types != null && types.TryGetValue(id, out string? hint) && hint.Length > 0 ? id + " → " + hint : id);
            // A wired value is not callable. Keep local functions and unknown lib
            // exports discoverable, but do not offer the piped wire as its own target.
            candidates = functions.Concat(pipe ? values.Where(v => !v.Contains(" → ")) : values);
            if (!pipe) candidates = candidates.Concat(["origin", "x", "y", "z", "pi", "true", "false", "out"]);
        }
        return candidates.Where(s => s.StartsWith(word, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
    }
}
