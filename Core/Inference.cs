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
    private sealed class TypeProbe(IReadOnlyDictionary<string, string>? types)
    {
        internal const string Cursor = "__slg_completion_receiver__";
        private readonly record struct Hint(string Type, Func<Hint[], Hint>? Apply = null)
        {
            public static implicit operator Hint(string type) => new(type);
        }
        public string Receiver { get; private set; } = "";
        private int remaining = 20000;
        private int nesting;

        public Dictionary<string, string> Analyze(Expr program)
        {
            var results = new Dictionary<string, string>();
            var env = ImmutableDictionary<string, Hint>.Empty;
            if (types != null)
                foreach (var (name, type) in types) env = env.SetItem(name, Leaf(type));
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
                "Number" or "Boolean" or "Text" or "Surface" => token,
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
                    case Name name when env.TryGetValue(name.Id, out var local): return local;
                    case Name name:
                        return name.Id switch
                        {
                            "origin" => "Point", "x" or "y" or "z" => "Vector", "pi" or "meter" => "Number",
                            "true" or "false" => "Boolean",
                            _ => new Hint("", args => Invoke(name.Id, args))
                        };
                    case Items items:
                        var children = items.Values.Select(item => Visit(item, env).Type).ToArray();
                        return children.Length > 0 && children.All(t => t == children[0]) ? children[0] : "";
                    case Lambda lambda:
                        return new Hint("", args =>
                        {
                            if (lambda.Parameters.Length != args.Length) return "";
                            var inner = env;
                            for (int i = 0; i < args.Length; i++) inner = inner.SetItem(lambda.Parameters[i], args[i]);
                            return Visit(lambda.Body, inner);
                        });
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
                return "";
            }
            if (name.StartsWith('.'))
            {
                string member = name[1..];
                if (a != "" && (!Members.TryGetValue(a, out string? valid) || !valid.Split(' ').Contains(member))) return "";
                return Members.Values.Any(group => group.Split(' ').Contains(member)) ? Leaf(MemberType(member)) : "";
            }
            if (name is "filter" or "sort_by" && args.Length == 2)
                args[1].Apply?.Invoke([first]); // Visit a cursor inside a predicate/key.
            return name switch
            {
                "point" or "point_at" or "divide" => "Point",
                "line" => "Line", "vector" => "Vector", "rec" => "Rectangle", "circle" => "Circle",
                "extrude" => "Surface", "polyline" => "Curve", "trim" => a == "Line" ? "Line" : "Curve",
                "len" or "sum" or "average" or "paths" => "Number",
                "==" or "!=" or ">" or "<" or ">=" or "<=" => "Boolean",
                "+" when (a,b) is ("Point", "Vector") or ("Vector", "Point") => "Point",
                "-" when a == "Point" && b == "Vector" => "Point",
                "-" when a == "Point" && b == "Point" => "Vector",
                "+" or "-" when a == "Vector" && b == "Vector" => "Vector",
                "*" when (a,b) is ("Number", "Vector") or ("Vector", "Number") => "Vector",
                "/" when a == "Vector" && b == "Number" => "Vector",
                "+" or "-" or "*" or "/" or "%" when a == "Number" && b == "Number" => "Number",
                "neg" or "move" or "filter" or "sort_by" or "tree" or "at" or "reverse" or "take" or "chunk"
                    or "graft" or "flatten" or "branch" => first,
                "map" or "branches" when args.Length == 2 => args[1].Apply?.Invoke([first]) ?? new Hint(""),
                "shortest" or "longest" or "cycle" or "strict" when args.Length == 3 =>
                    args[2].Apply?.Invoke([first, args[1]]) ?? new Hint(""),
                _ => ""
            };
        }
    }
}
