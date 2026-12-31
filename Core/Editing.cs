using System.Collections.Frozen;
using System.Text;

namespace Slg;

public static partial class Editing
{
    // The first argument is both the overload discriminator and the implicit
    // pipe receiver. Empty receiver sets admit any element type.
    private const string Profile = SlgTypes.Profiles;
    private const string Solid = "Brep Sphere Cylinder Box";
    private const string Geometry = SlgTypes.Geometry + " Geometry";

    private static readonly FrozenDictionary<string, FrozenSet<string>> ReceiverSets =
        new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
        {
            [Profile] = Profile.Split(' ').ToFrozenSet(StringComparer.Ordinal),
            [Solid] = Solid.Split(' ').ToFrozenSet(StringComparer.Ordinal),
            [Geometry] = Geometry.Split(' ').ToFrozenSet(StringComparer.Ordinal),
            ["Point Plane"] = new[] { "Point", "Plane" }.ToFrozenSet(StringComparer.Ordinal),
            ["Surface Brep"] = new[] { "Surface", "Brep" }.ToFrozenSet(StringComparer.Ordinal),
            ["Line Curve"] = new[] { "Line", "Curve" }.ToFrozenSet(StringComparer.Ordinal),
            ["Number Point Vector"] = new[] { "Number", "Point", "Vector" }.ToFrozenSet(StringComparer.Ordinal),
            ["Text Number Boolean"] = new[] { "Text", "Number", "Boolean" }.ToFrozenSet(StringComparer.Ordinal)
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private sealed class Overload
    {
        public string Signature { get; }
        public string Receivers { get; }
        public string Name { get; }
        public int Arity { get; }
        public string PipeSignature { get; }
        public bool HasSameType { get; }
        public bool IsLinePreserving { get; }
        private readonly string? singleReceiver;
        private readonly FrozenSet<string>? receiverSet;

        public Overload(string signature, string receivers = "")
        {
            Signature = signature;
            Receivers = receivers;
            int open = signature.IndexOf('(');
            int close = signature.IndexOf(')');
            Name = signature[..open];
            Arity = signature.AsSpan(0, close).Count(',') + 1;
            int comma = signature.IndexOf(',', open, close - open);
            var rest = signature.AsSpan(comma < 0 ? close : comma + 1).TrimStart();
            if (rest.StartsWith("]")) rest = rest[1..].TrimStart();
            PipeSignature = string.Concat(signature.AsSpan(0, open + 1), rest);
            HasSameType = signature.Contains("→ same type", StringComparison.Ordinal);
            IsLinePreserving = Name is "trim" or "reverse_curve" or "split_curve";
            if (receivers.Length > 0)
            {
                if (!receivers.Contains(' ')) singleReceiver = receivers;
                else receiverSet = ReceiverSets.TryGetValue(receivers, out var shared)
                    ? shared : receivers.Split(' ').ToFrozenSet(StringComparer.Ordinal);
            }
        }

        public bool Accepts(string type) => type.Length == 0 ||
            (singleReceiver == null && receiverSet == null) ||
            (singleReceiver != null ? type == singleReceiver : receiverSet!.Contains(type));

        public string Describe(bool pipe, string receiver)
        {
            string text = pipe ? PipeSignature : Signature;
            if (receiver.Length != 0)
            {
                if (HasSameType) text = text.Replace("→ same type", "→ " + receiver);
                if (IsLinePreserving && receiver == "Line") text = text.Replace("→ Curve", "→ Line");
            }
            return text;
        }
    }

    private static readonly Overload[] Signatures =
    [
        new("point(x, y, [z]) → Point", "Number"), new("point(vector: Vector) → Point", "Vector"),
        new("vector(x, y, [z]) → Vector", "Number"), new("vector(point: Point) → Vector", "Point"),
        new("vector(from: Point, to: Point) → Vector", "Point"), new("line(start: Point, end: Point) → Line", "Point"),
        new("line(start: Point, direction: Vector, length) → Line", "Point"),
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
        new("min_by(items, key) → Item"), new("max_by(items, key) → Item"),
        new("sum_by(items, function) → Number"), new("filter_map(items, predicate, function) → List or Tree"),
        new("tabulate(count, function) → List", "Number"), new("grid(rows, columns, function) → List", "Number"),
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
        ["Line"] = "start mid end length direction closed", ["Curve"] = "start mid end length closed",
        ["Circle"] = "center radius diameter length area plane start mid end closed",
        ["Rectangle"] = "center width height area length corners plane start mid end closed normal",
        ["Arc"] = "plane center start mid end radius diameter angle length closed",
        ["Ellipse"] = "plane center start mid end radius_x radius_y area length closed",
        ["Sphere"] = "plane center radius diameter area volume", ["Cylinder"] = "plane center radius diameter height axis area volume",
        ["Box"] = "plane center width depth height area volume corners", ["Interval"] = "start end min max mid length",
        ["Surface"] = "area normal", ["Brep"] = "area vertices faces normal solid volume",
        ["Mesh"] = "area vertices faces closed solid normal normals face_normals",
        ["Color"] = "red green blue alpha"
    };

    private static string MemberType(string member, string receiver) => member switch
    {
        "start" or "mid" or "end" when receiver == "Interval" => "Number",
        "x" or "y" or "z" when receiver == "Plane" => "Vector",
        "center" or "start" or "mid" or "end" or "origin" => "Point",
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

    private static readonly FrozenDictionary<string, Overload[]> SignaturesByName =
        Signatures.GroupBy(s => s.Name, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, FrozenSet<string>> MemberSets =
        Members.ToFrozenDictionary(
            kv => kv.Key,
            kv => kv.Value.Split(' ').ToFrozenSet(StringComparer.Ordinal),
            StringComparer.Ordinal);

    private static readonly FrozenSet<string> AllMembers =
        Members.Values.SelectMany(v => v.Split(' ')).ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string[]> MemberCompletions =
        Members.ToFrozenDictionary(
            kv => kv.Key,
            kv => kv.Value.Split(' ').Distinct(StringComparer.Ordinal)
                .Select(m => m + " → " + MemberType(m, kv.Key)).ToArray(),
            StringComparer.Ordinal);

    private static readonly string[] AllMemberCompletions =
        Members.Values.SelectMany(v => v.Split(' ')).Distinct(StringComparer.Ordinal)
            .Select(m => m + " → " + MemberType(m, "")).ToArray();

    private static readonly string[] BuiltinConstants =
        ["origin", "x", "y", "z", "world_xy", "world_yz", "world_zx", "pi", "true", "false", "not", "out", "cache"];

    public static IReadOnlyList<string> TypeNames => SlgTypes.Names;

    public static IReadOnlyList<string> MembersOf(string type) =>
        MemberCompletions.TryGetValue(type, out var members) ? members : [];

    public static bool HasMember(string type, string member) =>
        MemberSets.TryGetValue(type, out var set) && set.Contains(member);

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static int WordStart(ReadOnlySpan<char> text)
    {
        int i = text.Length;
        while (i > 0 && IsWordChar(text[i - 1])) i--;
        return i;
    }

    private static bool MayBindWord(ReadOnlySpan<char> text, ReadOnlySpan<char> word)
    {
        if (word.Length == 0 || text.Length < word.Length) return false;
        int offset = 0;
        while (offset <= text.Length - word.Length)
        {
            int found = text[offset..].IndexOf(word, StringComparison.Ordinal);
            if (found < 0) return false;
            int at = offset + found;
            bool leftOk = at == 0 || !IsWordChar(text[at - 1]);
            int after = at + word.Length;
            bool rightOk = after == text.Length || !IsWordChar(text[after]);
            if (leftOk && rightOk)
            {
                var next = text[after..].TrimStart();
                // Bindings in SLG only occur as let (=), lambda params (->, :, ,, ), =)
                // or in-block ports (:, ,, }, from). Never before '(' or '.' or operators.
                if (next.Length > 0 && (next[0] is ',' or ')' or '}' or ':'
                    || (next[0] == '=' && (next.Length == 1 || next[1] != '='))
                    || next.StartsWith("->", StringComparison.Ordinal)
                    || (next.StartsWith("from", StringComparison.Ordinal)
                        && (next.Length == 4 || !IsWordChar(next[4])))))
                    return true;
            }
            offset = at + 1;
        }
        return false;
    }

    // Skip delimiters in quoted strings and comments, including drafts that
    // terminate in the middle of one. Keep a text literal in the probe syntax.
    private static string? CodePrefix(string prefix)
    {
        if (!prefix.Contains('"') && !prefix.Contains("//", StringComparison.Ordinal)) return prefix;
        var code = new StringBuilder(prefix.Length);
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
        bool? mayHaveLocals = null;
        int depth = 0, commas = 0, firstComma = -1, secondComma = -1;
        for (int i = code.Length - 1; i >= 0; i--)
        {
            if (code[i] is ')' or ']' or '}') depth++;
            if (code[i] == ',' && depth == 0) { commas++; secondComma = firstComma; firstComma = i; }
            if (code[i] is not ('(' or '[' or '{')) continue;
            if (depth > 0) { depth--; continue; }
            if (code[i] != '(') { commas = 0; firstComma = secondComma = -1; continue; }

            int nameEnd = i;
            while (nameEnd > 0 && char.IsWhiteSpace(code[nameEnd - 1])) nameEnd--;
            int tokenStart = nameEnd;
            while (tokenStart > 0 && IsWordChar(code[tokenStart - 1])) tokenStart--;
            if (tokenStart == nameEnd) { commas = 0; firstComma = secondComma = -1; continue; }

            string name = code[tokenStart..nameEnd];
            mayHaveLocals ??= MayHaveLocalBindings(code.AsSpan());
            CompletionScope localScope = mayHaveLocals.Value && MayBindWord(code.AsSpan(0, tokenStart), name.AsSpan())
                ? ScopeAt(code[..(i + 1)], module)
                : module?.Exports ?? EmptyScope;

            var signatures = CustomSignaturesFor(localScope, name);
            bool custom = signatures.Length > 0;
            if (!custom && !localScope.IsCustom(name) && SignaturesByName.TryGetValue(name, out var builtins))
                signatures = builtins;
            if (signatures.Length == 0) { commas = 0; firstComma = secondComma = -1; continue; }

            var beforeSpan = code.AsSpan(0, tokenStart).TrimEnd();
            bool pipe = beforeSpan.EndsWith("|>", StringComparison.Ordinal);
            if (signatures.Length == 1 && !signatures[0].HasSameType && !signatures[0].IsLinePreserving)
                return signatures[0].Describe(pipe, "");

            string before = beforeSpan.ToString();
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
                    matching = matching.Where(s => s.Signature.Contains(": Vector", StringComparison.Ordinal) == (type == "Vector")).ToArray();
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
        Span<char> stack = stackalloc char[64];
        int depth = 0;
        List<char>? overflow = null;
        for (int i = 0; i < left.Length; i++)
        {
            char c = left[i];
            if (c is '(' or '[' or '{')
            {
                char close = c switch { '(' => ')', '[' => ']', _ => '}' };
                if (overflow != null) overflow.Add(close);
                else if (depth < stack.Length) stack[depth++] = close;
                else
                {
                    overflow = new List<char>(stack.Length * 2);
                    for (int k = 0; k < depth; k++) overflow.Add(stack[k]);
                    overflow.Add(close);
                }
            }
            else if (c is ')' or ']' or '}')
            {
                char expected;
                if (overflow != null)
                {
                    if (overflow.Count == 0) return null;
                    expected = overflow[^1];
                    overflow.RemoveAt(overflow.Count - 1);
                }
                else
                {
                    if (depth == 0) return null;
                    expected = stack[--depth];
                }
                if (expected != c) return null;
            }
        }
        string candidate;
        if (overflow != null && overflow.Count > 0)
        {
            overflow.Reverse();
            candidate = string.Concat(left, TypeProbe.Cursor, new string(overflow.ToArray()));
        }
        else if (depth > 0)
        {
            var closers = stack[..depth];
            closers.Reverse();
            candidate = string.Concat(left.AsSpan(), TypeProbe.Cursor.AsSpan(), closers);
        }
        else
        {
            candidate = string.Concat(left, TypeProbe.Cursor);
        }
        try { return Parser.ParseProbe(candidate, left.Length + TypeProbe.Cursor.Length); }
        catch (FormatException) { return null; }
    }

    private static Overload MakeCustomOverload(string id, Lambda choice, CompletionScope scope) =>
        new(id + choice.Signature + (scope.Returns?.TryGetValue(choice, out var typeName) == true
            ? " → " + typeName : ""), choice.Types.FirstOrDefault() switch
        {
            "Curve" => Profile,
            "Geometry" => Geometry,
            var type => type ?? ""
        });

    private static Overload[] CustomSignaturesFor(CompletionScope scope, string name)
    {
        if (!scope.Symbols.TryGetValue(name, out var choices) || choices.Length == 0) return [];
        var result = new Overload[choices.Length];
        for (int i = 0; i < choices.Length; i++)
            result[i] = MakeCustomOverload(name, choices[i], scope);
        return result;
    }

    private static string Receiver(string left, IReadOnlyDictionary<string, string>? types) =>
        Receiver(left, types, out _);

    private static string Receiver(string left, IReadOnlyDictionary<string, string>? types, out string kind, ModuleInfo? module = null) =>
        Receiver(left, types, out kind, module, out _);

    private static string Receiver(string left, IReadOnlyDictionary<string, string>? types, out string kind, ModuleInfo? module, out int rank) =>
        Receiver(ProbeExpression(left), types, out kind, module, out rank);

    private static string Receiver(Expr? root, IReadOnlyDictionary<string, string>? types, out string kind, ModuleInfo? module, out int rank)
    {
        rank = 0;
        kind = "";
        if (root is null) return "";
        var probe = new TypeProbe(types, probing: true);
        probe.Analyze(root, module);
        kind = probe.ReceiverKind;
        rank = probe.ReceiverRank;
        return probe.Receiver;
    }

    /// <summary>Leaf type before a member or pipeline completion, or empty when unknown.</summary>
    public static string ReceiverType(string prefix, IReadOnlyDictionary<string, string>? types = null)
    {
        if (CodePrefix(prefix) is not string code) return "";
        string left = code[..WordStart(code.AsSpan())].TrimEnd();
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
    private static (bool Label, string? CallOp, int Argument) InspectSlot(ReadOnlySpan<char> left)
    {
        if (left.Length == 0 || left[^1] is not ('(' or ',' or '{')) return default;
        int depth = 0, argument = 0;
        for (int i = left.Length - 1; i >= 0; i--)
        {
            char c = left[i];
            if (c is ')' or ']' or '}') depth++;
            if (c == ',' && depth == 0) argument++;
            if (c is not ('(' or '[' or '{')) continue;
            if (depth > 0) { depth--; continue; }
            if (c == '[') return default;
            var before = left[..i].TrimEnd();
            int start = before.Length;
            while (start > 0 && (char.IsAsciiLetterOrDigit(before[start - 1]) || before[start - 1] == '_')) start--;
            var op = before[start..];
            if (c == '{') return (op is "in" or "out", null, 0);
            if (before[..start].TrimEnd().EndsWith("|>", StringComparison.Ordinal))
            {
                if (op is "out") return (true, null, 0);
                argument++;
            }
            return (false, op.ToString(), argument);
        }
        return default;
    }

    private static bool EndsWithPipeMember(ReadOnlySpan<char> left)
    {
        if (left.Length == 0 || left[^1] != '.') return false;
        var span = left[..^1].TrimEnd();
        int end = span.Length;
        while (end > 0 && IsWordChar(span[end - 1])) end--;
        if (end == span.Length || !(char.IsAsciiLetter(span[end]) || span[end] == '_')) return false;
        return span[..end].TrimEnd().EndsWith("|>", StringComparison.Ordinal);
    }

    private static bool EndsWithWordBeforeColon(ReadOnlySpan<char> left)
    {
        if (left.Length == 0 || left[^1] != ':') return false;
        var span = left[..^1].TrimEnd();
        return span.Length > 0 && IsWordChar(span[^1]);
    }

    private static bool IsParameterOrInputAnnotation(ReadOnlySpan<char> left)
    {
        if (left.Length == 0 || left[^1] != ':') return false;
        var span = left[..^1].TrimEnd();
        int end = span.Length;
        while (end > 0 && IsWordChar(span[end - 1])) end--;
        if (end == span.Length || !(char.IsAsciiLetter(span[end]) || span[end] == '_')) return false;
        var before = span[..end].TrimEnd();
        if (before.Length == 0 || before[^1] is not ('(' or ',' or '{')) return false;
        int lastParen = left.LastIndexOf('(');
        int lastBrace = left.LastIndexOf('{');
        if (lastParen > lastBrace) return true;
        if (lastBrace < 0) return false;
        // Match \bin\s*\{[^}]*$
        if (left[(lastBrace + 1)..].Contains('}')) return false;
        var beforeBrace = left[..lastBrace].TrimEnd();
        return beforeBrace.EndsWith("in", StringComparison.Ordinal) &&
            (beforeBrace.Length == 2 || !IsWordChar(beforeBrace[^3]));
    }

    private static string[] FilterPrefix(IReadOnlyList<string> items, string word)
    {
        if (word.Length == 0)
        {
            var copy = new string[items.Count];
            for (int i = 0; i < items.Count; i++) copy[i] = items[i];
            return copy;
        }
        var matches = new List<string>();
        for (int i = 0; i < items.Count; i++)
            if (items[i].StartsWith(word, StringComparison.OrdinalIgnoreCase))
                matches.Add(items[i]);
        return matches.ToArray();
    }

    public static string[] CompleteWithReceiver(string prefix, IEnumerable<string>? extra,
        IReadOnlyDictionary<string, string>? types, out string receiver, ModuleInfo? module, out CompletionScope context,
        out bool callback)
    {
        context = EmptyScope;
        receiver = "";
        callback = false;
        if (CodePrefix(prefix) is not string code) return [];
        int wordStart = WordStart(code.AsSpan());
        string word = wordStart == code.Length ? "" : code[wordStart..];
        string left = code[..wordStart].TrimEnd();
        var leftSpan = left.AsSpan();
        // Here the parser would usually treat the name as a callable. Only
        // axis members can start a directional pipe stage (p |> p.x |> 60).
        if (EndsWithPipeMember(leftSpan))
            return FilterPrefix(["x → Vector", "y → Vector", "z → Vector"], word);
        if (leftSpan.Length > 0 && leftSpan[^1] == '.')
        {
            string type = receiver = Receiver(left, types, out _, module);
            if (type.Length != 0 && !MemberCompletions.ContainsKey(type)) return [];
            var pool = type.Length != 0 ? MemberCompletions[type] : AllMemberCompletions;
            if (word.Length > 3 && "middle".StartsWith(word, StringComparison.OrdinalIgnoreCase)) word = "mid";
            return FilterPrefix(pool, word);
        }
        if (IsParameterOrInputAnnotation(leftSpan))
            return FilterPrefix(SlgTypes.Names, word);
        if (leftSpan.Length > 0 && leftSpan[^1] == ':' && !EndsWithWordBeforeColon(leftSpan))
            return FilterPrefix(["X → Vector", "Y → Vector", "Z → Vector"], word);

        var slot = InspectSlot(leftSpan);
        if (slot.Label) return [];

        bool pipe = leftSpan.EndsWith("|>", StringComparison.Ordinal);
        string kind = "";
        int rank = 0;
        string receiverType = "";
        CompletionScope scope;
        if (pipe)
        {
            // Reuse one probe parse for both lexical scope and receiver inference.
            var probeRoot = ProbeExpression(left);
            scope = context = MayHaveLocalBindings(code.AsSpan(0, wordStart))
                ? ScopeAt(probeRoot, module)
                : module?.Exports ?? EmptyScope;
            receiverType = receiver = Receiver(probeRoot, types, out kind, module, out rank);
        }
        else
        {
            // Keep a final newline so the probe starts a new expression after
            // a binding instead of joining the caret to the previous token.
            scope = context = ScopeAt(code[..wordStart], module);
        }

        callback = slot.CallOp != null && scope.IsCallback(slot.CallOp, slot.Argument);
        // Callbacks on a nested list receive a row, not the leaf.
        if (rank > 1) receiver = "List";

        bool Compatible(Overload candidate)
        {
            if (!pipe) return true;
            if (!SupportsReceiver(candidate, receiverType, kind, rank)) return false;
            if (candidate.Name is "bounds" or "bounds_all" && receiverType == "Plane") return false;
            if (candidate.Name == "at" && kind == "Tree") return false;
            if (rank > 1 && candidate.Name is "sum" or "average" or "min" or "max" or "sort_by" or "join") return false;
            return candidate.Accepts(receiverType);
        }

        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string item)
        {
            if (seen.Add(item)) results.Add(item);
        }

        if (left.Length == 0 && word == "in")
            Add("in { profile: Curve, height: Number }");

        void AddFunctions()
        {
            foreach (var (id, choices) in scope.Symbols)
            {
                if (choices.Length == 0 || !id.StartsWith(word, StringComparison.OrdinalIgnoreCase)) continue;
                for (int i = 0; i < choices.Length; i++)
                {
                    var overload = MakeCustomOverload(id, choices[i], scope);
                    if (!pipe || overload.Accepts(kind)) Add(overload.Describe(pipe, receiverType));
                }
            }
            for (int i = 0; i < Signatures.Length; i++)
            {
                var sig = Signatures[i];
                if (!sig.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) continue;
                if (!scope.IsCustom(sig.Name) && Compatible(sig))
                    Add(sig.Describe(pipe, receiverType));
            }
        }

        void AddValues(bool onlyUntyped)
        {
            void AddValue(string id)
            {
                if (!id.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return;
                if (scope.Symbols.TryGetValue(id, out var choices) && choices.Length > 0) return;
                bool hasHint = types != null && types.TryGetValue(id, out string? hint) && hint.Length > 0;
                if (onlyUntyped && hasHint) return;
                Add(hasHint ? id + " → " + types![id] : id);
            }
            foreach (var id in scope.Symbols.Keys) AddValue(id);
            if (extra != null)
                foreach (var id in extra) AddValue(id);
            if (types != null)
                foreach (var id in types.Keys) AddValue(id);
        }

        if (pipe)
        {
            if (word.Length > 0 && "out".StartsWith(word, StringComparison.OrdinalIgnoreCase)
                && !scope.IsCustom("out") && PipeOutputSuggestion(left) is string suggestion)
                Add(suggestion);
            AddFunctions();
            AddValues(onlyUntyped: true);
        }
        else if (callback)
        {
            AddFunctions();
            AddValues(onlyUntyped: false);
        }
        else
        {
            AddValues(onlyUntyped: false);
            AddFunctions();
        }

        if (!pipe)
        {
            for (int i = 0; i < BuiltinConstants.Length; i++)
                if (BuiltinConstants[i].StartsWith(word, StringComparison.OrdinalIgnoreCase))
                    Add(BuiltinConstants[i]);
            if (left.Length > 0 && (char.IsAsciiLetterOrDigit(left[^1]) || left[^1] is ')' or ']'))
            {
                if ("and".StartsWith(word, StringComparison.OrdinalIgnoreCase)) Add("and");
                if ("or".StartsWith(word, StringComparison.OrdinalIgnoreCase)) Add("or");
            }
        }

        return results.ToArray();
    }
}
