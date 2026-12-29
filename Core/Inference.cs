using System.Collections.Immutable;

namespace Slg;

public static partial class Editing
{
    /// <summary>Infer output item types without evaluating geometry or user code.
    /// Omit unknown and heterogeneous results. Lists and trees expose their leaf type.</summary>
    public static IReadOnlyDictionary<string, string> InferOutputs(string source,
        IReadOnlyDictionary<string, string>? types = null)
    {
        try { return new TypeProbe(types).Analyze(Parser.Parse(source)); }
        catch (FormatException) { return ImmutableDictionary<string, string>.Empty; }
    }

    // An abstract value is a leaf type or a closure over other abstract values.
    // No host objects or runtime delegates participate in this interpreter.
    private sealed class TypeProbe(IReadOnlyDictionary<string, string>? types, bool probing = false)
    {
        internal const string Cursor = "__slg_completion_receiver__";
        private readonly record struct Hint(string Type, Func<Hint[], Hint>? Apply = null, Lambda? Declaration = null, string Shape = "")
        {
            public string Kind => Shape == "" ? Type : Shape;
            public static implicit operator Hint(string type) => new(type);
        }
        public string Receiver { get; private set; } = "";
        public string ReceiverKind { get; private set; } = "";
        private int remaining = 20000;
        private int nesting;

        public Dictionary<string, string> Analyze(Expr program)
        {
            var results = new Dictionary<string, string>();
            var env = ImmutableDictionary<string, Hint>.Empty;
            if (types != null)
                foreach (var (name, type) in types) env = env.SetItem(name, new Hint(Leaf(type), Shape: type.StartsWith("Tree<") ? "Tree" :
                    type.StartsWith("List<") || type.EndsWith("[]") ? "List" : ""));
            while (program is Let let)
            {
                env = env.SetItem(let.Id, Visit(let.Value, env));
                program = let.Body;
            }
            void Add(string label, Expr expr)
            {
                var hint = Visit(expr, env);
                if (hint.Type != "") results[label] = hint.Type;
            }
            if (program is Outputs outputs)
                for (int i = 0; i < outputs.Labels.Length; i++) Add(outputs.Labels[i], outputs.Values[i]);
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
                "Number" or "Boolean" or "Text" or "Surface" or "Transform" => token,
                _ => Members.ContainsKey(token) ? token : ""
            };
        }

        private Hint Visit(Expr node, ImmutableDictionary<string, Hint> env)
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
                            "true" or "false" => "Boolean",
                            _ => new Hint("", args => Invoke(name.Id, args), Shape: Signatures.Any(s => s.Name == name.Id) ? "Function" : "")
                        };
                    case Items items:
                        var children = items.Values.Select(item => Visit(item, env).Type).ToArray();
                        return new Hint(children.Length > 0 && children.All(t => t == children[0]) ? children[0] : "", Shape: "List");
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
                                    if (value.Kind != "" && value.Kind != annotation) return "";
                                    if (value.Kind == "") value = new Hint(Leaf(annotation), Shape: annotation is "List" or "Tree" or "Function" ? annotation : "");
                                }
                                inner = inner.SetItem(lambda.Parameters[i], value);
                            }
                            return Visit(lambda.Body, inner);
                        }
                        // An uncalled local function can contain the active caret.
                        if (probing && lambda.Types.Any(t => t != null))
                            Apply(Enumerable.Repeat(new Hint(""), lambda.Parameters.Length).ToArray());
                        return new Hint("", Apply, lambda, "Function");
                    case Call call:
                        var target = Visit(call.Target, env);
                        var args = Array.ConvertAll(call.Args, expr => Visit(expr, env));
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
                return "";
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
                string type = MemberType(member, a);
                return new Hint(Leaf(type), Shape: first.Shape == "Tree" ? "Tree" :
                    type.EndsWith("[]") ? "List" : first.Shape);
            }
            if (name is "filter" or "sort_by" or "indices" or "partition" && args.Length == 2)
                args[1].Apply?.Invoke([new Hint(a)]); // Visit a cursor inside a predicate/key.
            Hint result = name switch
            {
                "if" when args.Length == 3 && b == args[2].Type && args[1].Shape == args[2].Shape => args[1],
                "is_type" or "not" or "and" or "or" or "any" or "all" or "contains" => "Boolean",
                "type_of" or "text" or "upper" or "lower" or "join" or "split" => "Text",
                "range" or "series" or "indices" or "number" or "min" or "max" or "round" or "clamp"
                    or "atan2" or "pow" or "abs" or "sin" or "cos" or "tan" or "asin" or "acos" or "atan"
                    or "sqrt" or "floor" or "ceil" or "radians" or "degrees" => "Number",
                "plane" => "Plane", "interval" => "Interval", "arc" => "Arc", "ellipse" => "Ellipse",
                "sphere" => "Sphere", "box" or "bounds" => "Box", "cylinder" => "Cylinder",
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
                "mesh" or "set_vertex" or "triangulate" or "flip_mesh" => "Mesh",
                "len" or "sum" or "average" or "paths" => "Number",
                "==" or "!=" or ">" or "<" or ">=" or "<=" => "Boolean",
                "+" when (a,b) is ("Point", "Vector") or ("Vector", "Point") => "Point",
                "-" when a == "Point" && b == "Vector" => "Point",
                "-" when a == "Point" && b == "Point" => "Vector",
                "+" or "-" when a == "Vector" && b == "Vector" => "Vector",
                "*" when (a,b) is ("Number", "Vector") or ("Vector", "Number") => "Vector",
                "/" when a == "Vector" && b == "Number" => "Vector",
                "+" or "-" or "*" or "/" or "%" when a == "Number" && b == "Number" => "Number",
                "drop" or "distinct" or "first" or "last" or "mask" or "dispatch" or "partition"
                    or "neg" or "move" or "rotate" or "lerp" or "transform" or "filter" or "sort_by" or "tree" or "at" or "reverse" or "take" or "chunk"
                    or "graft" or "flatten" or "branch" => first,
                "map" or "branches" when args.Length == 2 =>
                    new Hint(args[1].Apply?.Invoke([new Hint(a, Shape: name == "branches" ? "List" : "")]).Type ?? "",
                        Shape: name == "branches" || first.Shape == "Tree" ? "Tree" : "List"),
                "shortest" or "longest" or "cycle" or "strict" when args.Length == 3 =>
                    args[2].Apply?.Invoke([first, args[1]]) ?? new Hint(""),
                _ => ""
            };
            // Keep the container distinct from its leaf. Runtime overloads
            // inspect whole arguments while dot completion uses the leaf.
            if (name == "if" || result.Apply != null) return result;
            string shape = name switch
            {
                "tree" or "graft" or "branches" => "Tree",
                "flatten" or "branch" or "paths" or "range" or "series" => "List",
                "first" or "last" or "sum" or "average" or "len" or "any" or "all" or "join"
                    or "polyline" or "mesh" => first.Shape == "Tree" ? "Tree" : "",
                "at" => "",
                "min" or "max" when args.Length == 1 => first.Shape == "Tree" ? "Tree" : "",
                _ when args.Any(h => h.Shape == "Tree") => "Tree",
                "map" or "partition" or "dispatch" or "indices" or "mask" or "take" or "drop" or "chunk"
                    or "reverse" or "distinct" or "filter" or "sort_by" or "split" or "decompose_plane"
                    or "split_curve" or "offset" or "join_curves" or "intersections" or "divide" or "divide_length"
                    or "loft" or "planar" or "sweep" or "subdivide_uv" or "union" or "intersection" or "difference" => "List",
                _ => args.Any(h => h.Shape == "List") ? "List" : result.Shape
            };
            return result with { Shape = shape };
        }
    }
}
