using System.Text;
using System.Text.RegularExpressions;

namespace Slg;

public static partial class Editing
{
    // The first argument is both the overload discriminator and the implicit
    // pipe receiver. Empty receiver sets admit any element type.
    private const string Profile = SlgTypes.Profiles;
    private const string Solid = "Brep Sphere Cylinder Box";
    private const string Geometry = SlgTypes.Geometry + " Geometry";
    private record Overload(string Signature, string Receivers = "")
    {
        public string Name { get; } = Signature.Split('(')[0];
        public int Arity { get; } = Signature[..Signature.IndexOf(')')].Count(c => c == ',') + 1;
        public bool Accepts(string type) => type == "" || Receivers == "" || Receivers.Split(' ').Contains(type);
        public string Describe(bool pipe, string receiver)
        {
            string text = Signature;
            if (receiver != "")
            {
                text = text.Replace("→ same type", "→ " + receiver);
                if (receiver == "Line" && Name is "trim" or "reverse_curve" or "split_curve")
                    text = text.Replace("→ Curve", "→ Line");
            }
            if (!pipe) return text;
            int open = text.IndexOf('('), close = text.IndexOf(')');
            int comma = text.IndexOf(',', open, close - open);
            string rest = text[(comma < 0 ? close : comma + 1)..].TrimStart();
            if (rest.StartsWith(']')) rest = rest[1..].TrimStart();
            return text[..(open + 1)] + rest;
        }
    }

    private static readonly Overload[] Signatures =
    [
        new("point(x, y, [z]) → Point", "Number"), new("point(vector: Vector) → Point", "Vector"),
        new("vector(x, y, [z]) → Vector", "Number"), new("vector(point: Point) → Vector", "Point"),
        new("vector(from: Point, to: Point) → Vector", "Point"), new("line(start: Point, end: Point) → Line", "Point"),
        new("plane(origin: Point, [normal: Vector]) → Plane", "Point"),
        new("plane(origin: Point, xaxis: Vector, yaxis: Vector) → Plane", "Point"),
        new("decompose_plane(plane) → [Point, Vector, Vector, Vector]", "Plane"),
        new("local_point(plane, u, v, [w]) → Point", "Plane"),
        new("move(geometry, offset: Vector) → same type", Geometry),
        new("move(geometry, axis: Vector, distance) → same type", Geometry),
        new("move(geometry, dx, dy, dz) → same type", Geometry),
        new("move(plane: Plane, distance) → Plane", "Plane"),
        new("rotate(plane, angle, [axis: Vector]) → Plane", "Plane"),
        new("rec(width, height) → Rectangle", "Number"),
        new("rec(corner: Point|Plane, width, height) → Rectangle", "Point Plane"),
        new("circle(center: Point|Plane, radius) → Circle", "Point Plane"), new("circle(radius) → Circle", "Number"),
        new("arc(base: Point|Plane, radius, sweep) → Arc", "Point Plane"), new("arc(radius, sweep) → Arc", "Number"),
        new("arc(start: Point, via: Point, end: Point) → Arc", "Point"),
        new("ellipse(base: Point|Plane, radius_x, radius_y) → Ellipse", "Point Plane"),
        new("ellipse(radius_x, radius_y) → Ellipse", "Number"),
        new("sphere(base: Point|Plane, radius) → Sphere", "Point Plane"), new("sphere(radius) → Sphere", "Number"),
        new("cylinder(base: Point|Plane, radius, height) → Cylinder", "Point Plane"),
        new("cylinder(radius, height) → Cylinder", "Number"), new("cylinder(circle, height) → Cylinder", "Circle"),
        new("box(base: Point|Plane, width, depth, height) → Box", "Point Plane"),
        new("box(width, depth, height) → Box", "Number"),
        new("box(base: Point|Plane, xInterval, yInterval, zInterval) → Box", "Point Plane"),
        new("box(xInterval, yInterval, zInterval) → Box", "Interval"), new("interval(a, b) → Interval", "Number"),
        new("trim(curve, from, to) → Curve   0 ≤ from < to ≤ 1", Profile),
        new("point_at(profile, t) → Point   0 ≤ t ≤ 1", Profile), new("polyline(points) → Curve", "Point"),
        new("divide(curve, count) → Point[]", Profile), new("extrude(curve, direction: Vector) → Surface", Profile),
        new("reverse_curve(curve) → Curve", "Line Curve"), new("bounds(geometry) → Box", Geometry),
        new("bounds(geometry, plane: Plane) → Box", Geometry),
        new("bounds_all(items) → Box", Geometry), new("bounds_all(items, plane: Plane) → Box", Geometry),
        new("offset(profile, distance, [plane: Plane], [tolerance]) → Curve[]", Profile),
        new("join_curves(profiles, [tolerance]) → Curve[]", Profile),
        new("split_curve(profile, t) → Curve[]   0 < t < 1", Profile),
        new("fillet(profile, radius, [tolerance]) → Curve", Profile),
        new("closest_point(geometry, point: Point) → Point", Profile + " Plane Mesh Surface Brep Sphere"),
        new("intersections(curveA, curveB, [tolerance]) → Point[]", Profile),
        new("divide_length(curve, length) → Point[]", Profile),
        new("loft(profiles, [closed: Boolean]) → Brep[]", Profile),
        new("sweep(rail, sections, [tolerance]) → Brep[]", Profile),
        new("planar(profiles, [tolerance]) → Brep[]", Profile),
        new("subdivide_uv(surface, uCount, vCount) → Surface[][]", "Surface Brep"),
        new("surface_at(surface, u, v) → Point", "Surface Brep"), new("normal_at(surface, u, v) → Vector", "Surface Brep"),
        new("solid_extrude(profile, direction: Vector, [tolerance]) → Brep", "Rectangle Circle Arc Ellipse Curve"),
        new("cap(surfaceOrBrep, [tolerance]) → Brep", "Surface Brep"),
        new("union(a, b, [tolerance]) → Brep[]", Solid), new("difference(a, b, [tolerance]) → Brep[]", Solid),
        new("intersection(a, b, [tolerance]) → Brep[]", Solid),
        new("explode(brep) → Brep[]", "Brep"), new("explode(mesh) → Mesh[]", "Mesh"),
        new("explode(box) → Rectangle[]", "Box"),
        new("mesh(vertices: Point[], faces: Number[][]) → Mesh", "Point"),
        new("set_vertex(mesh, index, point: Point) → Mesh", "Mesh"),
        new("triangulate(mesh) → Mesh", "Mesh"), new("flip_mesh(mesh) → Mesh", "Mesh"),
        new("unit(vector) → Vector", "Vector"), new("amplitude(vector, length) → Vector", "Vector"),
        new("dot(a, b) → Number", "Vector"), new("cross(a, b) → Vector", "Vector"),
        new("angle(a, b) → Number", "Vector"), new("distance(a: Point, b: Point) → Number", "Point"),
        new("project_vector(vector, axis) → Vector", "Vector"), new("lerp(a, b, t) → same type", "Number Point Vector"),
        new("translation(vector) → Transform", "Vector"), new("scaling(center: Point, factor) → Transform", "Point"),
        new("transform(geometry, transform: Transform) → same type", Geometry + " Vector"),
        new("compose(first: Transform, second: Transform) → Transform", "Transform"),
        new("rgb(red, green, blue, [alpha]) → Color", "Number"),
        new("if(condition, then, else) → value", "Boolean"),
        new("overload(function1, function2, …) → Function", "Function"),
        new("type_of(value) → Text"), new("is_type(value, name: Text) → Boolean"),
        new("map(items, function) → List"), new("filter(items, predicate) → List"), new("sort_by(items, key) → List"),
        new("len(items) → Number"), new("at(items, index) → Item"), new("take(items, count) → List"), new("chunk(items, size) → List"),
        new("reverse(items) → List"), new("sum(items) → Number", "Number"), new("average(items) → Number", "Number"),
        new("tree(items) → Tree"), new("graft(items) → Tree"), new("flatten(items) → List"), new("paths(tree) → List"),
        new("branch(tree, path) → List"), new("branches(tree, function) → Tree"), new("shortest(a, b, function)"),
        new("longest(a, b, function)"), new("cycle(a, b, function)"), new("strict(a, b, function)"),
        new("match_parent(target: Tree, lookup: Tree, function, [mode: Text]) → Tree"),
        new("align_parent(target: Tree, lookup: Tree) → Tree"),
        new("parent_branch(lookup: Tree, path: Number[]) → List"),
        new("group_by(items, key) → List or Tree"), new("zip(items, other) → List or Tree"), new("concat(items, other) → List or Tree"),
        new("fold(items, seed, function) → State or Tree"), new("scan(items, seed, function) → List or Tree"),
        new("pairwise(items, function) → List or Tree"), new("flat_map(items, function) → List or Tree"),
        new("map_index(items, function) → List or Tree"), new("filter_index(items, predicate) → List or Tree"),
        new("map_branches(tree, function) → Tree"), new("filter_branches(tree, predicate) → Tree"),
        new("item_at(tree, path: Number[], index: Number) → Item"),
        new("with_paths(paths: Number[][], branches: List) → Tree"),
        new("repath(tree, function) → Tree"), new("simplify(tree) → Tree"),
        new("atan2(y, x) → Number", "Number"), new("pow(base, exponent) → Number", "Number"),
        new("round(n, [digits]) → Number", "Number"), new("clamp(n, low, high) → Number", "Number"),
        new("min(items) → Number", "Number"), new("min(a, b) → Number", "Number"),
        new("max(items) → Number", "Number"), new("max(a, b) → Number", "Number"),
        new("range(stop) → Number[]", "Number"), new("range(start, stop, [step]) → Number[]", "Number"),
        new("series(start, step, count) → Number[]", "Number"), new("first(items) → Item"), new("last(items) → Item"),
        new("drop(items, count) → List"), new("distinct(items) → List"), new("indices(items, predicate) → Number[]"),
        new("partition(items, predicate) → List"), new("mask(items, flags) → List"), new("dispatch(items, flags) → List"),
        new("all(flags) → Boolean", "Boolean"), new("any(flags) → Boolean", "Boolean"),
        new("text(value) → Text", "Text Number Boolean"), new("number(text) → Number", "Text"), new("upper(text) → Text", "Text"),
        new("lower(text) → Text", "Text"), new("contains(text, part) → Boolean", "Text"),
        new("split(text, separator) → Text[]", "Text"), new("join(items, separator) → Text"),
        .. "abs sin cos tan asin acos atan sqrt floor ceil radians degrees".Split(' ').Select(n => new Overload(n + "(n) → Number", "Number"))
    ];

    private static readonly Dictionary<string, string> Members = new()
    {
        ["Point"] = "x y z", ["Vector"] = "x y z length", ["Plane"] = "origin x y z",
        ["Line"] = "start end length direction closed", ["Curve"] = "start end length closed",
        ["Circle"] = "center radius diameter length area plane start end closed",
        ["Rectangle"] = "center width height area length corners plane start end closed normal",
        ["Arc"] = "plane center start end radius diameter angle length closed",
        ["Ellipse"] = "plane center start end radius_x radius_y area length closed",
        ["Sphere"] = "plane center radius diameter area volume", ["Cylinder"] = "plane center radius diameter height axis area volume",
        ["Box"] = "plane center width depth height area volume corners", ["Interval"] = "start end min max mid length",
        ["Surface"] = "area normal", ["Brep"] = "area vertices faces normal solid volume",
        ["Mesh"] = "area vertices faces closed solid normal normals face_normals",
        ["Color"] = "red green blue alpha"
    };

    private static string MemberType(string member, string receiver) => member switch
    {
        "start" or "end" when receiver == "Interval" => "Number",
        "x" or "y" or "z" when receiver == "Plane" => "Vector",
        "center" or "start" or "end" or "origin" => "Point",
        "corners" or "vertices" => "Point[]",
        "faces" when receiver == "Brep" => "Brep[]",
        "faces" when receiver == "Mesh" => "Number[][]",
        "faces" => "Brep[] or Number[][]",
        "normals" or "face_normals" => "Vector[]",
        "direction" or "axis" or "normal" => "Vector",
        "plane" => "Plane",
        "closed" or "solid" => "Boolean",
        _ => "Number"
    };

    // Skip delimiters in quoted strings and comments, including drafts that
    // terminate in the middle of one. Keep a text literal in the probe syntax.
    private static string? CodePrefix(string prefix)
    {
        if (!prefix.Contains('"') && !prefix.Contains("//")) return prefix;
        var code = new StringBuilder();
        for (int i = 0; i < prefix.Length; i++)
        {
            if (prefix[i] == '/' && i + 1 < prefix.Length && prefix[i + 1] == '/')
            {
                i = prefix.IndexOf('\n', i);
                if (i < 0) return null;
            }
            if (prefix[i] != '"') { code.Append(prefix[i]); continue; }
            while (++i < prefix.Length && prefix[i] != '"')
                if (prefix[i] == '\\') i++;
            if (i >= prefix.Length) return null;
            code.Append("\"\"");
        }
        return code.ToString();
    }

    public static string? Signature(string prefix, IReadOnlyDictionary<string, string>? types = null, ModuleInfo? module = null)
    {
        if (CodePrefix(prefix) is not string code) return null;
        CompletionScope? scope = null;
        int depth = 0, commas = 0, firstComma = -1, secondComma = -1;
        for (int i = code.Length - 1; i >= 0; i--)
        {
            if (code[i] is ')' or ']' or '}') depth++;
            if (code[i] == ',' && depth == 0) { commas++; secondComma = firstComma; firstComma = i; }
            if (code[i] is not ('(' or '[' or '{')) continue;
            if (depth > 0) { depth--; continue; }
            var token = Regex.Match(code[..i], @"\w+\s*$");
            string name = token.Value.Trim();
            scope ??= ScopeAt(code[..(i + 1)], module);
            var signatures = CustomSignatures(scope).Where(s => s.Name == name).ToArray();
            bool custom = signatures.Length > 0;
            if (!scope.IsCustom(name)) signatures = Signatures.Where(s => s.Name == name).ToArray();
            if (code[i] != '(' || signatures.Length == 0) { commas = 0; firstComma = secondComma = -1; continue; }
            string before = code[..token.Index].TrimEnd();
            bool pipe = before.EndsWith("|>", StringComparison.Ordinal);
            string firstArg = code[(i + 1)..(firstComma >= 0 ? firstComma : code.Length)].Trim();
            string kind = "";
            string receiver = pipe ? Receiver(before, types, out kind, module) :
                firstArg.Length > 0 ? Receiver(before + "(" + firstArg + ") |> ", types, out kind, module) : "";
            if (custom) receiver = kind;
            int provided = commas + (pipe ? 1 : 0) + (code.Length > i + 1 ? 1 : 0);
            var matching = signatures.Where(s => s.Accepts(receiver) && s.Arity >= provided).ToArray();
            // A trailing comma can exceed every arity. Keep the known
            // receiver constraint when showing the closest valid signatures.
            if (matching.Length == 0 && custom && receiver.Length != 0)
                matching = signatures.Where(s => s.Accepts(receiver)).ToArray();
            if (!custom && name == "move" && matching.Length > 1 && firstArg.Length > 0)
            {
                // After a pipe, the first explicit argument selects axis vs XYZ
                // offsets. The one-number local-normal overload is plane-only.
                string next = pipe ? firstArg : firstComma > 0 ? code[(firstComma + 1)..(secondComma >= 0 ? secondComma : code.Length)].Trim() : "";
                string type = next.Length == 0 ? "" : Receiver(code[..(i + 1)] + "(" + next + ") |> ", types, out _, module);
                if (type is "Vector" or "Number")
                    matching = matching.Where(s => s.Signature.Contains(": Vector") == (type == "Vector")).ToArray();
            }
            return string.Join("  |  ", (matching.Length > 0 ? matching : signatures)
                .Select(s => s.Describe(pipe, receiver)).Distinct());
        }
        return null;
    }

    // Lower a temporary call at the caret to reuse the parser's lexical scope
    // and type analysis, including incomplete calls around a lambda or output.
    private static Expr? ProbeExpression(string left)
    {
        var closing = new Stack<char>();
        foreach (char c in left)
        {
            if (c is '(' or '[' or '{') closing.Push(c switch { '(' => ')', '[' => ']', _ => '}' });
            if (c is ')' or ']' or '}' && (!closing.TryPop(out char close) || close != c)) return null;
        }
        string candidate = left + TypeProbe.Cursor + new string(closing.ToArray());
        try { return Parser.ParseProbe(candidate, left.Length + TypeProbe.Cursor.Length); }
        catch (FormatException) { return null; }
    }

    private static IEnumerable<Overload> CustomSignatures(CompletionScope scope)
    {
        foreach (var (id, choices) in scope.Symbols)
        {
            foreach (var choice in choices)
                yield return new Overload(id + choice.Signature + (scope.Returns?.TryGetValue(choice, out var typeName) == true
                    ? " → " + typeName : ""), choice.Types.FirstOrDefault() switch
                {
                    "Curve" => Profile,
                    "Geometry" => Geometry,
                    var type => type ?? ""
                });
        }
    }

    private static string Receiver(string left, IReadOnlyDictionary<string, string>? types) =>
        Receiver(left, types, out _);

    private static string Receiver(string left, IReadOnlyDictionary<string, string>? types, out string kind, ModuleInfo? module = null) =>
        Receiver(left, types, out kind, module, out _);

    private static string Receiver(string left, IReadOnlyDictionary<string, string>? types, out string kind, ModuleInfo? module, out int rank)
    {
        rank = 0;
        kind = "";
        if (ProbeExpression(left) is not Expr root) return "";
        var probe = new TypeProbe(types, probing: true);
        probe.Analyze(root, module?.Program);
        kind = probe.ReceiverKind;
        rank = probe.ReceiverRank;
        return probe.Receiver;
    }

    /// <summary>Leaf type before a member or pipeline completion, or empty when unknown.</summary>
    public static string ReceiverType(string prefix, IReadOnlyDictionary<string, string>? types = null)
    {
        if (CodePrefix(prefix) is not string code) return "";
        string left = code[..Regex.Match(code, @"\w*\z").Index].TrimEnd();
        return left.EndsWith('.') || left.EndsWith("|>", StringComparison.Ordinal) ? Receiver(left, types) : "";
    }

    public static string[] Complete(string prefix, IEnumerable<string>? extra = null,
        IReadOnlyDictionary<string, string>? types = null, ModuleInfo? module = null) =>
        CompleteWithReceiver(prefix, extra, types, out _, module, out _);

    public static string[] CompleteWithReceiver(string prefix, IEnumerable<string>? extra,
        IReadOnlyDictionary<string, string>? types, out string receiver) =>
        CompleteWithReceiver(prefix, extra, types, out receiver, null, out _);

    public static string[] CompleteWithReceiver(string prefix, IEnumerable<string>? extra,
        IReadOnlyDictionary<string, string>? types, out string receiver, ModuleInfo? module, out CompletionScope context) =>
        CompleteWithReceiver(prefix, extra, types, out receiver, module, out context, out _);

    // Inspect only a bare name at the start of a slot. CodePrefix has already
    // removed comments and quoted delimiters. Skip nested calls and lists so
    // their commas don't start a new output label or change callback arity.
    private static (bool Label, bool Callback) Slot(string left, CompletionScope scope)
    {
        if (!left.EndsWith('(') && !left.EndsWith(',') && !left.EndsWith('{')) return default;
        int depth = 0, argument = 0;
        for (int i = left.Length - 1; i >= 0; i--)
        {
            char c = left[i];
            if (c is ')' or ']' or '}') depth++;
            if (c == ',' && depth == 0) argument++;
            if (c is not ('(' or '[' or '{')) continue;
            if (depth > 0) { depth--; continue; }
            if (c == '[') return default;
            var before = left.AsSpan(0, i).TrimEnd();
            int start = before.Length;
            while (start > 0 && (char.IsAsciiLetterOrDigit(before[start - 1]) || before[start - 1] == '_')) start--;
            var op = before[start..];
            if (c == '{') return (op is "in" or "out", false);
            if (before[..start].TrimEnd().EndsWith("|>", StringComparison.Ordinal)) argument++;
            return (false, scope.IsCallback(op.ToString(), argument));
        }
        return default;
    }

    public static string[] CompleteWithReceiver(string prefix, IEnumerable<string>? extra,
        IReadOnlyDictionary<string, string>? types, out string receiver, ModuleInfo? module, out CompletionScope context,
        out bool callback)
    {
        context = EmptyScope;
        receiver = "";
        callback = false;
        if (CodePrefix(prefix) is not string code) return [];
        string word = Regex.Match(code, @"\w*\z").Value;
        string left = code[..(code.Length - word.Length)].TrimEnd();
        IEnumerable<string> candidates;
        // Here the parser would usually treat the name as a callable. Only
        // axis members can start a directional pipe stage (p |> p.x |> 60).
        if (Regex.IsMatch(left, @"\|>\s*[A-Za-z_]\w*\s*\.$"))
            candidates = ["x → Vector", "y → Vector", "z → Vector"];
        else if (left.EndsWith('.'))
        {
            string type = receiver = Receiver(left, types, out _, module);
            if (type != "" && !Members.ContainsKey(type)) return [];
            candidates = (Members.TryGetValue(type, out var names) ? names : string.Join(" ", Members.Values))
                .Split(' ').Distinct().Select(m => m + " → " + MemberType(m, type));
        }
        else if (left.EndsWith(':') && Regex.IsMatch(left, @"[(,{]\s*[A-Za-z_]\w*\s*:$")
            && (left.LastIndexOf('(') > left.LastIndexOf('{') || Regex.IsMatch(left, @"\bin\s*\{[^}]*$")))
            candidates = SlgTypes.Names;
        else if (left.EndsWith(':') && !Regex.IsMatch(left, @"\w\s*:$"))
            candidates = ["X → Vector", "Y → Vector", "Z → Vector"];
        else
        {
            // Keep a final newline so the probe starts a new expression after
            // a binding instead of joining the caret to the previous token.
            var scope = context = ScopeAt(code[..(code.Length - word.Length)], module);
            var slot = Slot(left, scope);
            if (slot.Label) return [];
            callback = slot.Callback;
            var locals = scope.Symbols.Keys;
            bool pipe = left.EndsWith("|>", StringComparison.Ordinal);
            string kind = "";
            int rank = 0;
            string type = receiver = pipe ? Receiver(left, types, out kind, module, out rank) : "";
            bool Compatible(Overload candidate)
            {
                if (!pipe) return true;
                if (!SupportsReceiver(candidate, type, kind, rank)) return false;
                if (candidate.Name is "bounds" or "bounds_all" && type == "Plane") return false;
                if (candidate.Name == "at" && kind == "Tree") return false;
                if (rank > 1 && candidate.Name is "sum" or "average" or "min" or "max" or "sort_by" or "join") return false;
                return candidate.Accepts(type);
            }
            // Callbacks on a nested list receive a row, not the leaf.
            if (rank > 1) receiver = "List";
            var custom = CustomSignatures(scope).ToArray();
            var names = custom.Select(s => s.Name).ToHashSet();
            var functions = custom.Where(s => !pipe || s.Accepts(kind))
                .Concat(Signatures.Where(s => !scope.IsCustom(s.Name) && Compatible(s)))
                .Select(s => s.Describe(pipe, type));
            var values = locals.Concat(extra ?? []).Concat(types?.Keys ?? []).Except(names)
                .Select(id => types != null && types.TryGetValue(id, out string? hint) && hint.Length > 0 ? id + " → " + hint : id);
            candidates = pipe ? functions.Concat(values.Where(v => !v.Contains(" → "))) :
                callback ? functions.Concat(values) : values.Concat(functions);
            if (!pipe) candidates = candidates.Concat(["origin", "x", "y", "z", "world_xy", "world_yz", "world_zx", "pi",
                "true", "false", "not", "out"]);
            if (!pipe && left.Length > 0 && (char.IsAsciiLetterOrDigit(left[^1]) || left[^1] is ')' or ']'))
                candidates = candidates.Concat(["and", "or"]);
            if (left.Length == 0 && word == "in") candidates = candidates.Prepend("in { profile: Curve, height: Number }");
        }
        return candidates.Where(s => s.StartsWith(word, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
    }
}
