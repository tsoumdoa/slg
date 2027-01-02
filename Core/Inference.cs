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
        try { return new TypeProbe(types).Analyze(Parser.Parse(source), module); }
        catch (FormatException) { return ImmutableDictionary<string, string>.Empty; }
    }

    // An abstract value is a leaf type or a closure over other abstract values.
    // No host objects or runtime delegates participate in this interpreter.
    internal sealed partial class TypeProbe(IReadOnlyDictionary<string, string>? types, bool probing = false,
        Action<Expr, int, string>? observe = null, Action<Lambda, string>? declaredReturn = null)
    {
        internal const string Cursor = "__slg_completion_receiver__";
        private static readonly Hint[][] EmptyHintArgs = Enumerable.Range(0, 9)
            .Select(n => Enumerable.Repeat(new Hint(""), n).ToArray()).ToArray();
        // Usually rank and leaf type suffice. Retain extra item information only
        // for containers such as List<Tree<T>> or scans with a distinct seed.
        internal sealed record Elements(Hint Item, Hint? Head);
        internal readonly record struct Hint(string Type, Func<TypeProbe, Hint[], Hint>? Apply = null, Lambda? Declaration = null,
            string Shape = "", int Nested = 0, bool? Truth = null, int? Integer = null, int? Length = null, Elements? Items = null,
            bool Open = false)
        {
            // A tree contributes its branch list when lifting or mapping.
            public int Rank => Shape is "List" or "Tree" ? Nested + 1 : 0;
            public int? Count => Rank == 0 ? Kind == "" ? null : 1 : Length;
            public Hint Item => Items?.Item ?? (Rank == 0 ? this :
                new Hint(Type, Shape: Nested == 0 ? "" : "List", Nested: Math.Max(0, Nested - 1)));
            public Hint Head => Items?.Head ?? Item;
            // Branch callbacks return a list of values or one boxed scalar/tree.
            public Hint AsBranch() => Shape == "List" ? this with { Shape = "Tree" } : Wrapped("Tree", 1);
            public Hint Wrapped(string shape, int? length = null, Hint? head = null) =>
                new(Type, Shape: shape, Nested: Rank, Length: length,
                    Items: head != null || Items != null || Shape is "Tree" or "Function" || Truth != null || Integer != null || Length != null
                        ? new Elements(this, head) : null);

            public string Display => Describe(8);
            private string Describe(int depth)
            {
                if (Rank == 0 || Type == "") return Kind;
                return depth == 0 ? Type : $"{Shape}<{Item.Describe(depth - 1)}>";
            }
            public string Kind => Shape == "" ? Type : Shape;
            public static implicit operator Hint(string type) => new(type);
        }
        public string Receiver { get; private set; } = "";
        public string ReceiverKind { get; private set; } = "";
        public int ReceiverRank { get; private set; }
        private readonly Action<Expr, int, string>? observer = observe;
        private int remaining = 20000;
        private int nesting;

        internal static ImmutableDictionary<string, Hint> AnalyzeModule(Expr? module, Dictionary<Lambda, string>? returns = null)
        {
            if (module is not Let) return ImmutableDictionary<string, Hint>.Empty;
            var probe = new TypeProbe(null, probing: true,
                declaredReturn: returns == null ? null : (fn, type) => returns[fn] = type);
            var env = ImmutableDictionary<string, Hint>.Empty;
            for (var node = module; node is Let binding; node = binding.Body)
                env = env.SetItem(binding.Id, probe.Bind(binding, env));
            return env.RemoveRange(env.Keys.Where(key => key[0] is '_' or '$'));
        }

        public Dictionary<string, string> Analyze(Expr program, ModuleInfo? moduleInfo = null, Expr? module = null)
        {
            var results = new Dictionary<string, string>();
            var env = moduleInfo?.Env ?? ImmutableDictionary<string, Hint>.Empty;
            // Module lambdas close over earlier exports and private helpers,
            // never the block's wire hints. Only public names reach its body.
            if (moduleInfo?.Env == null)
            {
                var moduleProgram = module ?? moduleInfo?.Program;
                if (moduleProgram is Let)
                {
                    for (var node = moduleProgram; node is Let binding; node = binding.Body)
                        env = env.SetItem(binding.Id, Bind(binding, env));
                    env = env.RemoveRange(env.Keys.Where(key => key[0] is '_' or '$'));
                }
            }
            if (types != null)
            {
                foreach (var (name, type) in types)
                {
                    int brackets = 0;
                    for (int i = 0; i < type.Length; i++)
                        if (type[i] is '<' or '[') brackets++;
                    string shape = type.StartsWith("Tree<", StringComparison.Ordinal) ? "Tree" :
                        type.StartsWith("List<", StringComparison.Ordinal) || type.EndsWith("[]", StringComparison.Ordinal) ? "List" : "";
                    env = env.SetItem(name, new Hint(Leaf(type), Shape: shape, Nested: Math.Max(0, brackets - 1)));
                }
            }
            if (program is InputBlock inputs)
            {
                var incoming = env;
                foreach (var port in inputs.Ports)
                {
                    var hint = incoming.TryGetValue(port.From ?? port.Id, out var wired) ? wired
                        : port.Default != null ? Visit(port.Default, ImmutableDictionary<string, Hint>.Empty) : new Hint("");
                    if (port.Type is "List" or "Tree") hint = hint with { Shape = port.Type };
                    else if (port.Type is string type && SlgTypes.Score(hint.Type, type) < 0)
                        hint = new Hint(type, Shape: hint.Shape, Nested: hint.Nested);
                    observer?.Invoke(port.Site, 0, hint.Display);
                    env = env.SetItem(port.Id, hint);
                }
                program = inputs.Body;
            }
            while (program is Let let)
            {
                var value = Bind(let, env);
                observer?.Invoke(let, 0, value.Display);
                env = env.SetItem(let.Id, value);
                program = let.Body;
            }
            void Add(string label, Expr expr, int index = -1)
            {
                var hint = Visit(expr, env);
                if (index >= 0) observer?.Invoke(program, index, hint.Display);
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
                _ => Known.HasMembers(token) ? token : ""
            };
        }

        private Hint Bind(Let binding, ImmutableDictionary<string, Hint> env)
        {
            if (!binding.Recursive || env.ContainsKey(binding.Id) || Script.IsBuiltin(binding.Id)) return Visit(binding.Value, env);
            // Assume nothing about the inner call at first, so the branch that ends the recursion tells
            // the type. Then check that the function returns that type when the inner call does.
            Hint function = default;
            Hint? assumed = null;
            Hint Apply(TypeProbe probe, Hint[] args)
            {
                if (assumed is Hint inner) return inner;
                assumed = new Hint("", Open: true);
                try
                {
                    var first = function.Apply!(probe, args);
                    if (first.Type.Length == 0) return first with { Open = false };
                    assumed = first = new Hint(first.Type, Shape: first.Shape, Nested: first.Nested);
                    var second = function.Apply(probe, args);
                    return second.Type == first.Type && second.Shape == first.Shape && second.Rank == first.Rank ? first : "";
                }
                finally { assumed = null; }
            }
            function = Visit(binding.Value, env.SetItem(binding.Id, new Hint("", Apply, Shape: "Function")));
            return function.Apply == null ? function : function with { Apply = Apply };
        }

        private Hint Visit(Expr node, ImmutableDictionary<string, Hint> env, bool target = false)
        {
            // Callback inference can run on a small host thread even after
            // evaluation has already rejected a recursive expression.
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) return "";
            while (node is Let binding)
            {
                if (remaining <= 0) return "";
                var local = Bind(binding, env);
                observer?.Invoke(binding, 0, local.Display);
                env = env.SetItem(binding.Id, local);
                node = binding.Body;
            }
            if (!target && node is Name { Id: "if" or "and" or "or" } special && !env.ContainsKey(special.Id)) return "";
            var result = Infer(node, env);
            if (!target && node is Name or Call) observer?.Invoke(node, 0, result.Display);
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
                    case Number { Unit: "", Value: >= 0 and <= int.MaxValue } n when n.Value == (int)n.Value:
                        return new Hint("Number", Integer: (int)n.Value);
                    case Number: return "Number";
                    case Text: return "Text";
                    case Name name when env.TryGetValue(name.Id, out var local): return local;
                    case Name name:
                        return name.Id switch
                        {
                            "origin" => "Point", "x" or "y" or "z" or ":X" or ":Y" or ":Z" => "Vector",
                            "world_xy" or "world_yz" or "world_zx" => "Plane",
                            "pi" or "tau" or "meter" => "Number",
                            "true" => new Hint("Boolean", Truth: true),
                            "false" => new Hint("Boolean", Truth: false),
                            _ => new Hint("", (probe, args) => probe.Invoke(name.Id, args), Shape: IsFunction(name.Id) ? "Function" : "")
                        };
                    case Items items:
                        int itemCount = items.Values.Length;
                        if (itemCount == 0) return new Hint("", Shape: "List", Length: 0);
                        var children = new Hint[itemCount];
                        for (int i = 0; i < itemCount; i++)
                            children[i] = items.Spreads && items.Values[i] is Call { Target: Name { Id: "..." } } spread
                                ? Visit(spread.Args[0], env).Item : Visit(items.Values[i], env);
                        int? size = items.Spreads ? null : itemCount;
                        if (itemCount == 1) return children[0].Wrapped("List", size);
                        int firstRank = children[0].Rank;
                        string firstShape = children[0].Shape;
                        for (int i = 1; i < itemCount; i++)
                            if (children[i].Rank != firstRank || children[i].Shape != firstShape)
                                return new Hint("", Shape: "List", Length: size);
                        // A literal empty branch does not contradict the other branches'
                        // leaf type. An unknown expression still prevents a guess.
                        var child = children[0];
                        if (child.Type.Length == 0)
                        {
                            for (int i = 1; i < itemCount; i++)
                                if (children[i].Type.Length != 0) { child = children[i]; break; }
                        }
                        bool uniform = true;
                        for (int i = 0; i < itemCount; i++)
                            if (children[i].Type != child.Type && items.Values[i] is not Items { Values.Length: 0 })
                            {
                                uniform = false;
                                break;
                            }
                        return new Hint(uniform ? child.Type : "", Shape: child.Shape, Nested: child.Nested).Wrapped("List", size);
                    case Lambda lambda:
                        var captured = env;
                        Hint Apply(TypeProbe probe, Hint[] args)
                        {
                            if (args is [{ Shape: "List" } list] && lambda.Parameters.Length > 1 && lambda.Defaults[1] == null)
                                args = lambda.Parameters.Select((_, i) => i == 0 ? list.Head : list.Item).ToArray();
                            if (args.Length > lambda.Parameters.Length) return "";
                            var inner = captured;
                            for (int i = 0; i < lambda.Parameters.Length; i++)
                            {
                                Hint value;
                                if (i < args.Length) value = args[i];
                                else if (lambda.Defaults[i] is Expr fallback) value = probe.Visit(fallback, inner);
                                else return "";
                                if (lambda.Types[i] is string annotation)
                                {
                                    if (value.Kind != "" && SlgTypes.Score(value.Kind, annotation) < 0) return "";
                                    if (value.Kind == "") value = new Hint(Leaf(annotation), Shape: annotation is "List" or "Tree" or "Function" ? annotation : "");
                                }
                                probe.observer?.Invoke(lambda, i, value.Display);
                                inner = inner.SetItem(lambda.Parameters[i], value);
                            }
                            return probe.Visit(lambda.Body, inner);
                        }
                        // An uncalled local function can contain the active caret.
                        if (probing && (declaredReturn != null || Array.Exists(lambda.Types, static t => t != null)))
                        {
                            int required = lambda.Parameters.Length;
                            while (required > 0 && lambda.Defaults[required - 1] != null) required--;
                            var probeArgs = required < EmptyHintArgs.Length ? EmptyHintArgs[required] : Enumerable.Repeat(new Hint(""), required).ToArray();
                            var result = Apply(this, probeArgs);
                            if (result.Type != "") declaredReturn?.Invoke(lambda, result.Display);
                        }
                        return new Hint("", Apply, lambda, "Function");
                    case Call call:
                        // Mirror the runtime: data never hides a function where one is called.
                        Hint Function(Expr expr)
                        {
                            if (expr is Name builtin && env.TryGetValue(builtin.Id, out var data)
                                && data.Kind != "Function" && IsFunction(builtin.Id))
                                return Visit(expr, env.Remove(builtin.Id), target: true);
                            return Visit(expr, env, target: true);
                        }
                        var target = Function(call.Target);
                        var args = new Hint[call.Args.Length];
                        for (int i = 0; i < args.Length; i++)
                            args[i] = call.IsCallback(i) && call.Target is Name op
                                && (!env.TryGetValue(op.Id, out var own) || own.Kind != "Function" && IsFunction(op.Id))
                                ? Function(call.Args[i]) : Visit(call.Args[i], env);
                        return target.Apply?.Invoke(this, args) ?? new Hint("");
                    default: return "";
                }
            }
            finally { nesting--; }
        }

        private Hint Invoke(string name, Hint[] args)
        {
            if (args.Length == 0) return "";
            var first = args[0];
            if (name == "if" && args.Length == 3 && (args[1].Open || args[2].Open)) return args[1].Open ? args[2] : args[1];
            if (Array.Exists(args, static arg => arg.Open)) return new Hint("", Open: true);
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
                // A list of conditions chooses item by item.
                if (first.Rank > 0) return new Hint(yes.Type == no.Type ? yes.Type : "",
                    Shape: args.Any(arg => arg.Shape == "Tree") ? "Tree" : "List", Nested: args.Max(arg => arg.Rank) - 1);
                if (first.Truth == true) return yes;
                if (first.Truth == false) return no;
                // Matching function shapes do not imply matching closures. Keep
                // the callable only when both paths reference the same value.
                if (yes.Type != no.Type || yes.Shape != no.Shape || yes.Rank != no.Rank) return "";
                if (!ReferenceEquals(yes.Apply, no.Apply)) return new Hint(yes.Type, Shape: yes.Shape, Nested: yes.Nested);
                return yes with
                {
                    Truth = yes.Truth == no.Truth ? yes.Truth : null,
                    Integer = yes.Integer == no.Integer ? yes.Integer : null,
                    Length = yes.Length == no.Length ? yes.Length : null,
                    Items = ReferenceEquals(yes.Items, no.Items) ? yes.Items : null
                };
            }
            if (name == "try" && args.Length == 2)
                return args[1].Type == a && args[1].Shape == first.Shape && args[1].Rank == first.Rank
                    ? new Hint(a, Shape: first.Shape, Nested: first.Nested) : "";
            if (name == "overload")
                return new Hint("", (probe, supplied) =>
                {
                    var kinds = new string[supplied.Length];
                    for (int i = 0; i < supplied.Length; i++) kinds[i] = supplied[i].Kind;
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
                    return selected?.Apply?.Invoke(probe, supplied) ?? new Hint("");
                }, Shape: "Function");
            if (name == "..") return Invoke("range", args);
            if (name.StartsWith('.'))
            {
                string member = name[1..];
                // Mesh topology and trimmed Brep faces have different ranks and leaf types.
                if (Known.MemberType(member, a) is not string type || type.Contains(" or ")) return "";
                int brackets = 0;
                for (int i = 0; i < type.Length; i++)
                    if (type[i] == '[') brackets++;
                int rank = first.Rank + brackets;
                return new Hint(Leaf(type), Shape: first.Shape == "Tree" ? "Tree" :
                    rank > 0 ? "List" : "", Nested: Math.Max(0, rank - 1));
            }
            if (first is { Shape: "List", Count: 0 } && args.Length == 1 &&
                name is "first" or "last" or "average" or "min" or "max") return new Hint("", Shape: "List", Length: 0);
            // The host declares how operators treat its own types.
            static bool IsBasic(string type) => type is "" or "Number" or "Text" or "Boolean";
            // The cases below also follow lengths and the first item, which a signature cannot express.
            bool measured = name is "first" or "drop" or "range" or "series" or "concat";
            if (!measured && Catalog.Current.ByName.TryGetValue(name, out var op)
                && (char.IsAsciiLetter(name[0]) || !IsBasic(a) || !IsBasic(b))
                && Invoke(op, args) is Hint declared) return declared;
            static int? Added(int? left, int? right) =>
                left is int m && right is int n && m <= int.MaxValue - n ? m + n : null;
            int? count = first.Count;
            string collection = first.Shape == "Tree" ? "Tree" : "List";
            Hint? predicate = null;
            if (name is "min_by" or "max_by" or "sum_by" && args.Length == 2)
            {
                args[1].Apply?.Invoke(this, [first.Item]);
                Hint output = name == "sum_by" ? new Hint("Number") : first.Item;
                return first.Shape == "Tree" ? output.AsBranch() : output;
            }
            if (name == "filter_map" && args.Length == 3)
            {
                var test = args[1].Apply?.Invoke(this, [first.Item]);
                var mapped = args[2].Apply?.Invoke(this, [first.Item]) ?? new Hint("");
                return mapped.Wrapped(collection, FilterCount(count, test?.Truth));
            }
            if (name == "tabulate" && args.Length == 2)
                return (args[1].Apply?.Invoke(this, ["Number"]) ?? new Hint("")).Wrapped("List", first.Integer);
            if (name == "grid" && args.Length == 3)
                return (args[2].Apply?.Invoke(this, ["Number", "Number"]) ?? new Hint(""))
                    .Wrapped("List", args[1].Integer).Wrapped("List", first.Integer);
            if (name is "filter" or "sort_by" or "group_by" or "indices" or "partition" && args.Length == 2)
                predicate = args[1].Apply?.Invoke(this, [first.Item]); // Visit a cursor inside a predicate/key.
            if (name == "[]" && first is { Rank: 0, Type: "Text" }) return args[1].Rank > 0 && args.Length == 2 ? first.Wrapped("List") : first;
            if (name == "[]" && args.Length > 2) return first.Item.Wrapped(collection);
            if (name is "at" or "[]" && args.Length == 2 && args[1].Rank > 0) return first.Item.Wrapped("List", args[1].Length);
            if (name == "[]") name = "at";
            if (name == "[=]") return first;
            if (name is "first" or "at")
            {
                var selected = name == "first" || (name == "at" && args.Length == 2 && args[1].Integer == 0) ? first.Head : first.Item;
                return first.Shape == "Tree" && name != "at" ? selected.AsBranch() : selected;
            }
            // Converting an ordinary list to a tree consumes nested levels as
            // paths. An existing tree can still hold individual list values.
            static Hint AsTree(Hint h) => h.Shape == "Tree" ? h : new Hint(h.Type, Shape: "Tree", Length: h.Rank <= 1 ? h.Count : null);
            if (name == "item_at") return args.Length == 3 && args[2].Integer == 0 ? AsTree(first).Head : AsTree(first).Item;
            if (name is "branch" or "parent_branch") return AsTree(first) with { Shape = "List" };
            if (name == "with_paths" && args.Length == 2)
                return new Hint(b, Shape: "Tree", Nested: Math.Max(0, args[1].Rank - 2));
            if (name == "align_parent" && args.Length == 2) return AsTree(args[1]);
            if (name == "concat" && args.Length == 2)
            {
                var other = args[1];
                string shapeName = other.Shape == "Tree" ? "Tree" : collection;
                var item = first.Item.Type == other.Item.Type && first.Item.Rank == other.Item.Rank && first.Item.Shape == other.Item.Shape
                    ? new Hint(first.Item.Type, Shape: first.Item.Shape, Nested: first.Item.Nested) : new Hint("");
                if (count == 0) return other.Item.Wrapped(shapeName, other.Count);
                if (other.Count == 0) return first.Item.Wrapped(shapeName, count);
                return item.Wrapped(shapeName, Added(count, other.Count), count > 0 ? first.Head : (Hint?)null);
            }
            if (name == "group_by") return first.Item.Wrapped("List").Wrapped(collection, count == 0 ? 0 : null);
            if (name == "simplify") return AsTree(first);
            if (name is "fold" or "scan" && args.Length == 2)
            {
                var next = args[1].Apply?.Invoke(this, [first.Item, first.Item]) ?? new Hint("");
                bool same = next.Type == first.Item.Type && next.Shape == first.Item.Shape && next.Rank == first.Item.Rank;
                if (name == "scan") return (same ? new Hint(next.Type, Shape: next.Shape, Nested: next.Nested) : "").Wrapped(collection, count, first.Head);
                if (count == 0) return new Hint("").Wrapped(collection, 0);
                var state = same || count == 2 ? next : count == 1 ? first.Head : "";
                return first.Shape == "Tree" ? state.AsBranch() : state;
            }
            if (name is "fold" or "scan" && args.Length == 3)
            {
                var next = args[2].Apply?.Invoke(this, [args[1], first.Item]) ?? new Hint("");
                var seed = args[1];
                var same = next.Type == seed.Type && next.Shape == seed.Shape && next.Rank == seed.Rank;
                var state = count == 0 ? seed : same ? new Hint(next.Type, Shape: next.Shape, Nested: next.Nested) : new Hint("");
                if (name == "scan") return state.Wrapped(collection, Added(count, 1), seed);
                // For a nonempty fold the callback can replace the seed. A
                // second abstract pass checks that its result type stabilizes.
                if (!same && count > 0)
                {
                    var again = count == 1 ? next : args[2].Apply?.Invoke(this, [next, first.Item]) ?? new Hint("");
                    if (next.Type == again.Type && next.Rank == again.Rank && next.Shape == again.Shape) state = again;
                }
                return first.Shape == "Tree" ? state.Wrapped("Tree") : state;
            }
            if (name is "pairwise" or "flat_map" && args.Length == 2)
            {
                var resultHint = args[1].Apply?.Invoke(this, name == "pairwise" ? [first.Item, first.Item] : [first.Item]) ?? new Hint("");
                if (name == "pairwise") return resultHint.Wrapped(collection, count is int size ? Math.Max(0, size - 1) : null);
                return resultHint.Item.Wrapped(collection, count == 0 || resultHint.Length == 0 ? 0 : null);
            }
            if (name is "map_index" or "filter_index" && args.Length == 2)
            {
                var mapped = args[1].Apply?.Invoke(this, [first.Item, "Number"]) ?? new Hint("");
                return name == "map_index" ? mapped.Wrapped(collection, count)
                    : first.Item.Wrapped(collection, FilterCount(count, mapped.Truth));
            }
            if (name is "map_branches" or "filter_branches" or "repath" && args.Length == 2)
            {
                var path = new Hint("Number", Shape: "List");
                var mapped = args[1].Apply?.Invoke(this, name == "repath" ? [path] : [AsTree(first) with { Shape = "List" }, path])
                    ?? new Hint("");
                return name == "map_branches" ? mapped.AsBranch() : AsTree(first);
            }
            if (name == "match_parent" && args.Length is 3 or 4)
            {
                var mapped = args[2].Apply?.Invoke(this, [new Hint(a), new Hint(b)]) ?? new Hint("");
                int extra = Math.Max(AsTree(first).Nested, AsTree(args[1]).Nested);
                return new Hint(mapped.Type, Shape: "Tree", Nested: mapped.Rank + extra);
            }
            if (name is "map" or "branches" && args.Length == 2)
            {
                var input = name == "branches" ? AsTree(first) with { Shape = "List" } : first.Item;
                var mapped = args[1].Apply?.Invoke(this, [input]) ?? new Hint("");
                return name == "branches" ? mapped.AsBranch()
                    : mapped.Wrapped(collection, count);
            }
            if (name is "shortest" or "longest" or "cycle" or "strict" && args.Length == 3)
            {
                // Shapes.Lift recursively pairs leaves. The callback sees no
                // containers, but every enclosing layer survives the call.
                var mapped = args[2].Apply?.Invoke(this, [new Hint(a), new Hint(b)]) ?? new Hint("");
                int rank = Math.Max(first.Rank, args[1].Rank);
                if (rank == 0) return mapped;
                return new Hint(mapped.Type, Shape: first.Shape == "Tree" || args[1].Shape == "Tree" ? "Tree" : "List",
                    Nested: rank - 1 + mapped.Rank);
            }
            static int? FilterCount(int? n, bool? keep) => keep == false || n == 0 ? 0 : keep == true ? n : null;
            if (name is "filter" or "indices")
            {
                Hint item = name == "indices" ? "Number" : first.Item;
                return item.Wrapped(collection, FilterCount(count, predicate?.Truth));
            }
            if (name is "reverse" or "sort_by" or "distinct")
                return first.Item.Wrapped(collection, name == "distinct" && count > 1 ? null : count);
            if (name is "take" or "drop" && args.Length == 2 && args[1].Shape != "Tree")
            {
                int? n = args[1].Integer ?? (args[1].Length == 1 ? args[1].Item.Integer : null);
                int? sliced = count == 0 || (name == "take" && n == 0) ? 0 :
                    count is int size && n is int limit ? (name == "take" ? Math.Min(size, limit) : Math.Max(0, size - limit)) : null;
                return first.Item.Wrapped(collection, sliced);
            }
            Hint result = name switch
            {
                "is_type" or "not" or "and" or "or" or "any" or "all" or "contains" => "Boolean",
                "type_of" or "text" or "$" or "upper" or "lower" or "join" or "split" => "Text",
                "range" or "series" or "number" or "min" or "max" or "round" or "clamp"
                    or "atan2" or "pow" or "abs" or "sin" or "cos" or "tan" or "asin" or "acos" or "atan"
                    or "sqrt" or "floor" or "ceil" or "radians" or "degrees" => "Number",
                "plane" => "Plane", "interval" => "Interval", "arc" => "Arc", "ellipse" => "Ellipse",
                "sphere" => "Sphere", "box" or "bounds" or "bounds_all" => "Box", "cylinder" => "Cylinder",
                "translation" or "scaling" or "compose" => "Transform", "rgb" or "#" => "Color",
                "point_at" or "divide" or "surface_at" or "local_point" => "Point",
                "normal_at" or "unit" or "amplitude" or "cross" or "project_vector" => "Vector",
                "distance" or "angle" or "dot" => "Number",
                "line" => "Line", "rec" => "Rectangle", "circle" => "Circle",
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
                "+" or "-" or "*" or "/" or "%" or "^" when a == "Number" && b == "Number" => "Number",
                "drop" or "mask" or "dispatch" or "partition"
                    or "-u" or "neg" or "move" or "rotate" or "lerp" or "transform" or "tree" or "take" or "chunk"
                    or "graft" or "flatten" => first,
                _ => ""
            };
            // Keep the container distinct from its leaf. Runtime overloads
            // inspect whole arguments while dot completion uses the leaf.
            if (name == "if" || result.Apply != null) return result;
            bool anyTree = false, anyList = false, anyEmpty = false;
            int maxRank = 0;
            for (int i = 0; i < args.Length; i++)
            {
                string argShape = args[i].Shape;
                if (argShape == "Tree") anyTree = true;
                else if (argShape == "List") anyList = true;
                if (args[i].Rank > maxRank) maxRank = args[i].Rank;
                if (args[i].Length == 0) anyEmpty = true;
            }
            string shape = name switch
            {
                "tree" or "graft" or "branches" => "Tree",
                "range" or "series" or "join" when anyTree => "Tree",
                "flatten" or "paths" or "range" or "series" => "List",
                "sum" or "average" or "len" or "any" or "all" or "join"
                    or "polyline" or "mesh" or "bounds_all" => first.Shape == "Tree" ? "Tree" : "",
                "min" or "max" when args.Length == 1 => first.Shape == "Tree" ? "Tree" : "",
                _ when anyTree => "Tree",
                "map" or "partition" or "dispatch" or "mask" or "take" or "drop" or "chunk"
                    or "split" or "decompose_plane"
                    or "split_curve" or "offset" or "join_curves" or "intersections" or "divide" or "divide_length"
                    or "loft" or "planar" or "sweep" or "subdivide_uv" or "union" or "intersection" or "difference" or "explode" => "List",
                _ => anyList ? "List" : result.Shape
            };
            int nested = name switch
            {
                "chunk" or "partition" or "dispatch" => Math.Max(1, first.Rank),
                "paths" => 1,
                "range" or "series" => maxRank,
                "len" or "sum" or "average" or "any" or "all" or "join" => 0,
                "subdivide_uv" => first.Rank + 1,
                "split_curve" or "offset" or "intersections" or "divide" or "divide_length"
                    or "union" or "intersection" or "difference" or "decompose_plane" or "split" or "explode" => maxRank,
                "tree" or "graft" or "flatten" or "mesh" or "bounds_all" => 0,
                _ => Math.Max(0, maxRank - 1)
            };
            int? length = shape == "List" ? name switch
            {
                "flatten" when first.Rank <= 1 => count,
                "contains" when anyEmpty => 0,
                "range" or "series" => SequenceLength(name, args, nested),
                _ => null
            } : null;
            return new Hint(result.Type, Shape: shape, Nested: nested, Length: length);
        }

        // Only prove lengths for integral, unit-free literals. A lifted range
        // produces one list per matched row regardless of its inner lengths.
        private static int? SequenceLength(string name, Hint[] args, int nested)
        {
            if (nested > 0)
            {
                if (args.Any(arg => arg.Length == 0)) return 0;
                return args.All(arg => arg.Rank == 0 || arg.Length != null) ? args.Max(arg => arg.Length) : null;
            }
            if (name == "series") return args.Length == 3 ? args[2].Integer : null;
            if (args.Length == 1) return args[0].Integer;
            if (args.Length is not (2 or 3) || args[0].Integer is not int start || args[1].Integer is not int stop) return null;
            int? step = args.Length == 2 ? 1 : args[2].Integer;
            return step is > 0 ? (int)Math.Ceiling(Math.Max(0, stop - start) / (double)step.Value) : null;
        }
    }
}
