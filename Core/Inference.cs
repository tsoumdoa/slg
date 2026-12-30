using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Slg;

public static partial class Editing
{
    /// <summary>Infer output item types without evaluating geometry or user code.
    /// Omit unknown and heterogeneous results. Lists and trees expose their leaf type.</summary>
    public static IReadOnlyDictionary<string, string> InferOutputs(string source,
        IReadOnlyDictionary<string, string>? types = null, ModuleInfo? module = null)
    {
        try { return new TypeProbe(types).Analyze(Parser.Parse(source), module?.Program); }
        catch (FormatException) { return ImmutableDictionary<string, string>.Empty; }
    }

    // An abstract value is a leaf type or a closure over other abstract values.
    // No host objects or runtime delegates participate in this interpreter.
    private sealed class TypeProbe(IReadOnlyDictionary<string, string>? types, bool probing = false,
        Action<Expr, int, string>? observe = null, Action<Lambda, string>? declaredReturn = null)
    {
        internal const string Cursor = "__slg_completion_receiver__";
        private enum Literal : byte { Unknown, True, False, EmptyList }
        private readonly record struct Hint(string Type, Func<Hint[], Hint>? Apply = null, Lambda? Declaration = null, string Shape = "", int Nested = 0, Literal Known = default)
        {
            // A tree contributes its branch list when lifting or mapping.
            public int Rank => Shape is "List" or "Tree" ? Nested + 1 : 0;
            public Hint Item => Rank == 0 ? this : new Hint(Type, Shape: Nested == 0 ? "" : "List", Nested: Math.Max(0, Nested - 1));
            public Hint Wrapped(string shape) => new(Type, Shape: shape, Nested: Rank);
            public string Display
            {
                get
                {
                    if (Rank == 0 || Type == "") return Kind;
                    var element = Type;
                    for (int i = 0; i < Math.Min(Nested, 8); i++) element = $"List<{element}>";
                    return $"{Shape}<{element}>";
                }
            }
            public string Kind => Shape == "" ? Type : Shape;
            public static implicit operator Hint(string type) => new(type);
        }
        public string Receiver { get; private set; } = "";
        public string ReceiverKind { get; private set; } = "";
        public int ReceiverRank { get; private set; }
        private int remaining = 20000;
        private int nesting;

        public Dictionary<string, string> Analyze(Expr program, Expr? module = null)
        {
            var results = new Dictionary<string, string>();
            var env = ImmutableDictionary<string, Hint>.Empty;
            // Module lambdas close over earlier exports and private helpers,
            // never the block's wire hints. Only public names reach its body.
            if (module is Let)
            {
                for (var node = module; node is Let binding; node = binding.Body)
                    env = env.SetItem(binding.Id, Visit(binding.Value, env));
                env = env.RemoveRange(env.Keys.Where(key => key.StartsWith('_')));
            }
            if (types != null)
                foreach (var (name, type) in types) env = env.SetItem(name, new Hint(Leaf(type), Shape: type.StartsWith("Tree<") ? "Tree" :
                    type.StartsWith("List<") || type.EndsWith("[]") ? "List" : "",
                    Nested: Math.Max(0, type.Count(c => c is '<' or '[') - 1)));
            if (program is InputBlock inputs)
            {
                var incoming = env;
                foreach (var port in inputs.Ports)
                {
                    var hint = incoming.TryGetValue(port.From ?? port.Id, out var wired) ? wired : new Hint("");
                    if (port.Type is "List" or "Tree") hint = hint with { Shape = port.Type };
                    else if (port.Type is string type && SlgTypes.Score(hint.Type, type) < 0)
                        hint = new Hint(type, Shape: hint.Shape, Nested: hint.Nested);
                    observe?.Invoke(port.Site, 0, hint.Display);
                    env = env.SetItem(port.Id, hint);
                }
                program = inputs.Body;
            }
            while (program is Let let)
            {
                var value = Visit(let.Value, env);
                observe?.Invoke(let, 0, value.Display);
                env = env.SetItem(let.Id, value);
                program = let.Body;
            }
            void Add(string label, Expr expr, int index = -1)
            {
                var hint = Visit(expr, env);
                if (index >= 0) observe?.Invoke(program, index, hint.Display);
                if (hint.Type != "") results[label] = hint.Type;
            }
            if (program is Outputs outputs)
                for (int i = 0; i < outputs.Labels.Length; i++) Add(outputs.Labels[i], outputs.Values[i], i);
            else Add("R", program);
            return results;
        }

        private static string Leaf(string type)
        {
            string token = type.Trim().TrimEnd('[', ']', '>');
            token = token[(token.LastIndexOf('<') + 1)..].Trim();
            return token switch
            {
                "Point3d" => "Point", "Vector3d" => "Vector", "Rectangle3d" => "Rectangle",
                "Double" or "Integer" or "Int32" => "Number", "String" => "Text",
                "Number" or "Boolean" or "Text" or "Surface" or "Transform" or "Geometry" => token,
                _ => Members.ContainsKey(token) ? token : ""
            };
        }

        private Hint Visit(Expr node, ImmutableDictionary<string, Hint> env, bool target = false)
        {
            // Callback inference can run on a small host thread even after
            // evaluation has already rejected a recursive expression.
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) return "";
            while (node is Let binding)
            {
                if (remaining <= 0) return "";
                var local = Visit(binding.Value, env);
                observe?.Invoke(binding, 0, local.Display);
                env = env.SetItem(binding.Id, local);
                node = binding.Body;
            }
            if (!target && node is Name { Id: "if" or "and" or "or" } special && !env.ContainsKey(special.Id)) return "";
            var result = Infer(node, env);
            if (!target && node is Name or Call) observe?.Invoke(node, 0, result.Display);
            return result;
        }

        private Hint Infer(Expr node, ImmutableDictionary<string, Hint> env)
        {
            // Higher-order SLG functions can apply themselves or fan out exponentially.
            if (--remaining < 0 || nesting >= 128) return "";
            nesting++;
            try
            {
                switch (node)
                {
                    case Number: return "Number";
                    case Text: return "Text";
                    case Name name when env.TryGetValue(name.Id, out var local): return local;
                    case Name name:
                        return name.Id switch
                        {
                            "origin" => "Point", "x" or "y" or "z" or ":X" or ":Y" or ":Z" => "Vector",
                            "world_xy" or "world_yz" or "world_zx" => "Plane",
                            "pi" or "meter" => "Number",
                            "true" => new Hint("Boolean", Known: Literal.True),
                            "false" => new Hint("Boolean", Known: Literal.False),
                            _ => new Hint("", args => Invoke(name.Id, args), Shape: Signatures.Any(s => s.Name == name.Id) ? "Function" : "")
                        };
                    case Items items:
                        var children = items.Values.Select(item => Visit(item, env)).ToArray();
                        if (children.Length == 0) return new Hint("", Shape: "List", Known: Literal.EmptyList);
                        if (children.Any(t => t.Rank != children[0].Rank || t.Shape == "Tree"))
                            return new Hint("", Shape: "List");
                        // A literal empty branch does not contradict the other branches'
                        // leaf type. An unknown expression still prevents a guess.
                        var child = children.FirstOrDefault(t => t.Type != "", children[0]);
                        bool uniform = true;
                        for (int i = 0; i < children.Length; i++)
                            if (children[i].Type != child.Type && items.Values[i] is not Items { Values.Length: 0 })
                                uniform = false;
                        return new Hint(uniform ? child.Type : "",
                            Shape: "List", Nested: child.Rank);
                    case Lambda lambda:
                        Hint Apply(Hint[] args)
                        {
                            if (args.Length > lambda.Parameters.Length) return "";
                            var inner = env;
                            for (int i = 0; i < lambda.Parameters.Length; i++)
                            {
                                Hint value;
                                if (i < args.Length) value = args[i];
                                else if (lambda.Defaults[i] is Expr fallback) value = Visit(fallback, inner);
                                else return "";
                                if (lambda.Types[i] is string annotation)
                                {
                                    if (value.Kind != "" && SlgTypes.Score(value.Kind, annotation) < 0) return "";
                                    if (value.Kind == "") value = new Hint(Leaf(annotation), Shape: annotation is "List" or "Tree" or "Function" ? annotation : "");
                                }
                                observe?.Invoke(lambda, i, value.Display);
                                inner = inner.SetItem(lambda.Parameters[i], value);
                            }
                            return Visit(lambda.Body, inner);
                        }
                        // An uncalled local function can contain the active caret.
                        if (probing && (declaredReturn != null || lambda.Types.Any(t => t != null)))
                        {
                            int required = lambda.Parameters.Length;
                            while (required > 0 && lambda.Defaults[required - 1] != null) required--;
                            var result = Apply(Enumerable.Repeat(new Hint(""), required).ToArray());
                            if (result.Type != "") declaredReturn?.Invoke(lambda, result.Display);
                        }
                        return new Hint("", Apply, lambda, "Function");
                    case Call call:
                        // Mirror runtime function resolution for geometry names
                        // that double as sockets, including built-in callback slots.
                        Hint Function(Expr expr)
                        {
                            if (expr is Name { Id: "offset" or "plane" or "mesh" } builtin
                                && env.TryGetValue(builtin.Id, out var data) && data.Kind != "Function")
                                return Visit(expr, env.Remove(builtin.Id), target: true);
                            return Visit(expr, env, target: true);
                        }
                        var target = Function(call.Target);
                        var args = new Hint[call.Args.Length];
                        for (int i = 0; i < args.Length; i++)
                            args[i] = call.IsCallback(i) && call.Target is Name op && !env.ContainsKey(op.Id)
                                ? Function(call.Args[i]) : Visit(call.Args[i], env);
                        return target.Apply?.Invoke(args) ?? new Hint("");
                    default: return "";
                }
            }
            finally { nesting--; }
        }

        private Hint Invoke(string name, Hint[] args)
        {
            if (args.Length == 0) return "";
            var first = args[0];
            string a = first.Type, b = args.Length > 1 ? args[1].Type : "";
            if (name is Cursor or "." + Cursor)
            {
                Receiver = a;
                ReceiverKind = first.Kind;
                ReceiverRank = first.Rank;
                return "";
            }
            if (name == "if" && args.Length == 3)
            {
                var yes = args[1];
                var no = args[2];
                if (first.Known == Literal.True) return yes;
                if (first.Known == Literal.False) return no;
                // Matching function shapes do not imply matching closures. Keep
                // the callable only when both paths reference the same value.
                if (yes.Type != no.Type || yes.Shape != no.Shape || yes.Rank != no.Rank) return "";
                if (!ReferenceEquals(yes.Apply, no.Apply)) return new Hint(yes.Type, Shape: yes.Shape, Nested: yes.Nested);
                return yes with { Known = yes.Known == no.Known ? yes.Known : default };
            }
            if (name == "overload")
                return new Hint("", supplied =>
                {
                    var kinds = supplied.Select(item => item.Kind).ToArray();
                    int best = -1;
                    Hint? selected = null;
                    foreach (var choice in args)
                    {
                        if (choice.Declaration is not Lambda lambda) return "";
                        int score = lambda.Match(kinds);
                        if (score == -2) return ""; // incomplete argument types
                        if (score > best) { best = score; selected = choice; }
                        else if (score == best) selected = null;
                    }
                    return selected?.Apply?.Invoke(supplied) ?? new Hint("");
                }, Shape: "Function");
            if (name.StartsWith('.'))
            {
                string member = name[1..];
                if (a != "" && (!Members.TryGetValue(a, out string? valid) || !valid.Split(' ').Contains(member))) return "";
                if (!Members.Values.Any(group => group.Split(' ').Contains(member))) return "";
                // Mesh topology and trimmed Brep faces have different ranks and leaf types.
                if (member == "faces" && a == "") return "";
                string type = MemberType(member, a);
                int rank = first.Rank + type.Count(c => c == '[');
                return new Hint(Leaf(type), Shape: first.Shape == "Tree" ? "Tree" :
                    rank > 0 ? "List" : "", Nested: Math.Max(0, rank - 1));
            }
            if (name is "filter" or "sort_by" or "group_by" or "indices" or "partition" && args.Length == 2)
                args[1].Apply?.Invoke([first.Item]); // Visit a cursor inside a predicate/key.
            if (first.Known == Literal.EmptyList && args.Length == 1 &&
                name is "first" or "last" or "average" or "min" or "max") return first;
            if (name is "first" or "last" or "at")
                return first.Shape == "Tree" && name != "at" ? first.Item with { Shape = "Tree" } : first.Item;
            // Converting an ordinary list to a tree consumes nested levels as
            // paths. An existing tree can still hold individual list values.
            static Hint AsTree(Hint h) => h.Shape == "Tree" ? h : new Hint(h.Type, Shape: "Tree");
            if (name == "item_at") return AsTree(first).Item;
            if (name is "branch" or "parent_branch") return AsTree(first) with { Shape = "List" };
            if (name == "with_paths" && args.Length == 2)
                return new Hint(b, Shape: "Tree", Nested: Math.Max(0, args[1].Rank - 2));
            if (name == "align_parent" && args.Length == 2) return AsTree(args[1]);
            if (name is "concat" or "zip" && args.Length == 2)
            {
                var other = args[1];
                var item = first.Item.Type == other.Item.Type && first.Item.Rank == other.Item.Rank ? first.Item : new Hint("");
                if (name == "zip") item = item.Wrapped("List");
                return item.Wrapped(first.Shape == "Tree" || other.Shape == "Tree" ? "Tree" : "List");
            }
            if (name == "group_by") return first.Item.Wrapped("List").Wrapped(first.Shape == "Tree" ? "Tree" : "List");
            if (name == "simplify") return AsTree(first);
            if (name is "fold" or "scan" && args.Length == 3)
            {
                var next = args[2].Apply?.Invoke([args[1], first.Item]) ?? new Hint("");
                var state = next.Type == args[1].Type && next.Rank == args[1].Rank ? next : new Hint("");
                if (first.Shape == "Tree") return state.Wrapped("Tree");
                return name == "scan" ? state.Wrapped("List") : state;
            }
            if (name is "pairwise" or "flat_map" && args.Length == 2)
            {
                var resultHint = args[1].Apply?.Invoke(name == "pairwise" ? [first.Item, first.Item] : [first.Item]) ?? new Hint("");
                if (name == "flat_map") resultHint = resultHint.Item;
                return resultHint.Wrapped(first.Shape == "Tree" ? "Tree" : "List");
            }
            if (name is "map_index" or "filter_index" && args.Length == 2)
            {
                var mapped = args[1].Apply?.Invoke([first.Item, "Number"]) ?? new Hint("");
                return (name == "map_index" ? mapped : first.Item).Wrapped(first.Shape == "Tree" ? "Tree" : "List");
            }
            if (name is "map_branches" or "filter_branches" or "repath" && args.Length == 2)
            {
                var path = new Hint("Number", Shape: "List");
                var mapped = args[1].Apply?.Invoke(name == "repath" ? [path] : [AsTree(first) with { Shape = "List" }, path])
                    ?? new Hint("");
                return name == "map_branches" ? mapped with { Shape = "Tree" } : AsTree(first);
            }
            if (name == "match_parent" && args.Length is 3 or 4)
            {
                var mapped = args[2].Apply?.Invoke([new Hint(a), new Hint(b)]) ?? new Hint("");
                int extra = Math.Max(AsTree(first).Nested, AsTree(args[1]).Nested);
                return new Hint(mapped.Type, Shape: "Tree", Nested: mapped.Rank + extra);
            }
            if (name is "map" or "branches" && args.Length == 2)
            {
                var input = name == "branches" ? AsTree(first) with { Shape = "List" } : first.Item;
                var mapped = args[1].Apply?.Invoke([input]) ?? new Hint("");
                return name == "branches" ? mapped with { Shape = "Tree" }
                    : mapped.Wrapped(first.Shape == "Tree" ? "Tree" : "List");
            }
            if (name is "shortest" or "longest" or "cycle" or "strict" && args.Length == 3)
            {
                // Shapes.Lift recursively pairs leaves. The callback sees no
                // containers, but every enclosing layer survives the call.
                var mapped = args[2].Apply?.Invoke([new Hint(a), new Hint(b)]) ?? new Hint("");
                int rank = Math.Max(first.Rank, args[1].Rank);
                if (rank == 0) return mapped;
                return new Hint(mapped.Type, Shape: first.Shape == "Tree" || args[1].Shape == "Tree" ? "Tree" : "List",
                    Nested: rank - 1 + mapped.Rank);
            }
            Hint result = name switch
            {
                "is_type" or "not" or "and" or "or" or "any" or "all" or "contains" => "Boolean",
                "type_of" or "text" or "upper" or "lower" or "join" or "split" => "Text",
                "range" or "series" or "indices" or "number" or "min" or "max" or "round" or "clamp"
                    or "atan2" or "pow" or "abs" or "sin" or "cos" or "tan" or "asin" or "acos" or "atan"
                    or "sqrt" or "floor" or "ceil" or "radians" or "degrees" => "Number",
                "plane" => "Plane", "interval" => "Interval", "arc" => "Arc", "ellipse" => "Ellipse",
                "sphere" => "Sphere", "box" or "bounds" or "bounds_all" => "Box", "cylinder" => "Cylinder",
                "translation" or "scaling" or "compose" => "Transform", "rgb" => "Color",
                "point" or "point_at" or "divide" or "surface_at" or "local_point" => "Point",
                "normal_at" or "unit" or "amplitude" or "cross" or "project_vector" => "Vector",
                "distance" or "angle" or "dot" => "Number",
                "line" => "Line", "vector" => "Vector", "rec" => "Rectangle", "circle" => "Circle",
                "extrude" or "subdivide_uv" => "Surface",
                "polyline" or "offset" or "join_curves" or "fillet" => "Curve",
                "trim" or "reverse_curve" or "split_curve" => a == "Line" ? "Line" : "Curve",
                "closest_point" or "intersections" or "divide_length" => "Point",
                "loft" or "sweep" or "planar" or "solid_extrude" or "cap" or "union" or "difference" or "intersection" => "Brep",
                "explode" => a == "Box" ? "Rectangle" : a is "Mesh" or "Brep" ? a : "",
                "mesh" or "set_vertex" or "triangulate" or "flip_mesh" => "Mesh",
                "len" or "sum" or "average" or "paths" => "Number",
                "==" or "!=" or ">" or "<" or ">=" or "<=" => "Boolean",
                "+" when a == "Text" && b == "Text" => "Text",
                "+" when (a,b) is ("Point", "Vector") or ("Vector", "Point") => "Point",
                "-" when a == "Point" && b == "Vector" => "Point",
                "-" when a == "Point" && b == "Point" => "Vector",
                "+" or "-" when a == "Vector" && b == "Vector" => "Vector",
                "*" when (a,b) is ("Number", "Vector") or ("Vector", "Number") => "Vector",
                "/" when a == "Vector" && b == "Number" => "Vector",
                "+" or "-" or "*" or "/" or "%" when a == "Number" && b == "Number" => "Number",
                "drop" or "distinct" or "mask" or "dispatch" or "partition"
                    or "-u" or "neg" or "move" or "rotate" or "lerp" or "transform" or "filter" or "sort_by" or "tree" or "reverse" or "take" or "chunk"
                    or "graft" or "flatten" => first,
                _ => ""
            };
            // Keep the container distinct from its leaf. Runtime overloads
            // inspect whole arguments while dot completion uses the leaf.
            if (name == "if" || result.Apply != null) return result;
            string shape = name switch
            {
                "tree" or "graft" or "branches" => "Tree",
                "range" or "series" or "join" when args.Any(h => h.Shape == "Tree") => "Tree",
                "flatten" or "paths" or "range" or "series" => "List",
                "sum" or "average" or "len" or "any" or "all" or "join"
                    or "polyline" or "mesh" or "bounds_all" => first.Shape == "Tree" ? "Tree" : "",
                "min" or "max" when args.Length == 1 => first.Shape == "Tree" ? "Tree" : "",
                _ when args.Any(h => h.Shape == "Tree") => "Tree",
                "map" or "partition" or "dispatch" or "indices" or "mask" or "take" or "drop" or "chunk"
                    or "reverse" or "distinct" or "filter" or "sort_by" or "split" or "decompose_plane"
                    or "split_curve" or "offset" or "join_curves" or "intersections" or "divide" or "divide_length"
                    or "loft" or "planar" or "sweep" or "subdivide_uv" or "union" or "intersection" or "difference" or "explode" => "List",
                _ => args.Any(h => h.Shape == "List") ? "List" : result.Shape
            };
            int nested = name switch
            {
                "chunk" or "partition" or "dispatch" => Math.Max(1, first.Rank),
                "paths" => 1,
                "range" or "series" => args.Max(h => h.Rank),
                "len" or "sum" or "average" or "any" or "all" or "join" => 0,
                "subdivide_uv" => first.Rank + 1,
                "split_curve" or "offset" or "intersections" or "divide" or "divide_length"
                    or "union" or "intersection" or "difference" or "decompose_plane" or "split" or "explode" => args.Max(h => h.Rank),
                "tree" or "graft" or "flatten" or "indices" or "mesh" or "bounds_all" => 0,
                _ => Math.Max(0, args.Max(h => h.Rank) - 1)
            };
            return result with { Shape = shape, Nested = nested, Known = default };
        }
    }
}
