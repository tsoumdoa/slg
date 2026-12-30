using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Slg;

public sealed partial class Script
{
    private readonly Expr program;
    private readonly Expr module;
    internal Expr Module => module;

    public IReadOnlyList<string> OutputNames { get; }
    public IReadOnlyList<OutputRename> OutputRenames { get; }
    public IReadOnlySet<string> ModuleExports { get; }
    public IReadOnlyList<InputSpec> DeclaredInputs { get; }
    public string SavedSource { get; }
    private readonly bool named;

    internal Script(string source, string? library, Expr? parsed = null)
    {
        program = parsed ?? Parser.Parse(source);
        DeclaredInputs = Array.Empty<InputSpec>();
        if (program is InputBlock block)
        {
            program = block.Body;
            DeclaredInputs = Array.AsReadOnly(block.Ports);
        }
        try { module = Parser.ParseModule(library ?? ""); }
        catch (FormatException e) { throw new FormatException($"lib: {e.Message}", e); }
        var exports = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        for (var node = module; node is Let binding; node = binding.Body)
            if (!binding.Id.StartsWith('_')) exports.Add(binding.Id);
        ModuleExports = exports.ToImmutable();
        foreach (var port in DeclaredInputs)
            if (ModuleExports.Contains(port.Id))
                throw new FormatException($"{port.Site.Location}: Input '{port.Id}' conflicts with lib.");
        var result = program;
        while (result is Let binding)
        {
            if (ModuleExports.Contains(binding.Id))
                throw new FormatException($"Duplicate name '{binding.Id}'. Rename the local binding or the export from lib.");
            result = binding.Body;
        }
        named = result is Outputs;
        OutputNames = Array.AsReadOnly(result is Outputs outputs ? outputs.Labels : ["R"]);
        OutputRenames = result is Outputs namedOutputs ? namedOutputs.Renames : [];
        SavedSource = WithoutRenames(source);
    }

    // Inputs precede outputs and both sets of clauses are already in source order.
    // Copy only once, leaving comments, literal strings and the original line endings intact.
    private string WithoutRenames(string source)
    {
        System.Text.StringBuilder? saved = null;
        int cursor = 0;
        void Skip(int start, int end)
        {
            while (start > cursor && source[start - 1] is ' ' or '\t') start--;
            (saved ??= new(source.Length)).Append(source, cursor, start - cursor);
            cursor = end;
        }
        foreach (var port in DeclaredInputs)
            if (port.From != null) Skip(port.Start, port.End);
        foreach (var port in OutputRenames) Skip(port.Start, port.End);
        return saved == null ? source : saved.Append(source, cursor, source.Length - cursor).ToString();
    }

    public static Script Compile(string source, string? moduleSource = null) => new(source, moduleSource);

    // Only values can arrive on GH wires. Direct function calls resolve in SLG or lib.
    public IReadOnlyList<string> InputNames(IEnumerable<string>? hostNames = null,
        IEnumerable<string>? existingInputs = null)
    {
        // A new built-in must not steal a wire from a saved definition.
        var known = Builtins.Union(hostNames ?? []).Except(existingInputs ?? []);

        var found = DeclaredInputs.Select(p => p.Id).ToList();
        var seen = new Dictionary<string, (Name Site, int Order)>(StringComparer.Ordinal);
        int order = 0;
        Visit(program, ModuleExports.ToImmutableHashSet().Union(found));
        return found;

        void Visit(Expr expr, ImmutableHashSet<string> scope, bool receiver = false, bool callback = false)
        {
            // A free name in a sibling expression can also be a lambda local.
            int start = order;
            while (expr is Let let)
            {
                Visit(let.Value, scope);
                if (seen.TryGetValue(let.Id, out var reference) && reference.Order >= start)
                    throw new FormatException($"{reference.Site.Location}: '{let.Id}' is used before its binding. Move the binding above this expression.");
                scope = scope.Add(let.Id);
                expr = let.Body;
            }
            switch (expr)
            {
                case Name { Id: "if" or "and" or "or" } n when !scope.Contains(n.Id):
                    throw new FormatException(Runtime.BareConditional(n));
                case Name n when !n.Id.StartsWith(':') && !n.Id.StartsWith('.') && !scope.Contains(n.Id)
                    && (!known.Contains(n.Id) || receiver && n.Id == "plane"
                        || !callback && n.Id is "offset" or "mesh"):
                    if (!seen.ContainsKey(n.Id)) found.Add(n.Id);
                    seen[n.Id] = (n, order++);
                    break;
                case Lambda lambda:
                    for (int i = 0; i < lambda.Parameters.Length; i++)
                    {
                        if (lambda.Defaults[i] is Expr value) Visit(value, scope);
                        scope = scope.Add(lambda.Parameters[i]);
                    }
                    Visit(lambda.Body, scope);
                    break;
                case Call call:
                    if (call.Target is not Name) Visit(call.Target, scope);
                    // "plane" can be an input receiver in plane.x and plane |> ...
                    // while plane(...) and map(points, plane) use the constructor.
                    bool receives = call.IsPipe || call.Target is Name member && member.Id.StartsWith('.');
                    // Offset and mesh are common GH input names predating these functions.
                    // In a callback position keep the function available as a value.
                    for (int i = 0; i < call.Args.Length; i++)
                    {
                        Visit(call.Args[i], scope, receives && i == 0, call.IsCallback(i));
                    }
                    break;
                case Items items:
                    foreach (var value in items.Values) Visit(value, scope);
                    break;
                case Outputs outputs:
                    foreach (var value in outputs.Values) Visit(value, scope);
                    break;
            }
        }
    }

    private static readonly ImmutableHashSet<string> Builtins = new Runtime(null).Names.ToImmutableHashSet();

    public IReadOnlyDictionary<string, object> RunOutputs(IReadOnlyDictionary<string, object>? inputs = null,
        IReadOnlyDictionary<string, object>? library = null)
    {
        var value = Run(inputs, library);
        return named ? (IReadOnlyDictionary<string, object>)value
            : new Dictionary<string, object> { ["R"] = value };
    }

    public object Run(IReadOnlyDictionary<string, object>? inputs = null,
        IReadOnlyDictionary<string, object>? library = null)
    {
        using var budget = ExpansionBudget.Enter();
        var runtime = new Runtime(library);
        var scope = ImmutableDictionary<string, object>.Empty;
        // Module closures capture only earlier declarations, never canvas inputs.
        for (var node = module; node is Let binding; node = binding.Body)
            scope = scope.Add(binding.Id, runtime.Eval(binding.Value, scope));
        if (!scope.IsEmpty) scope = scope.RemoveRange(scope.Keys.Where(k => k.StartsWith('_')));
        if (inputs != null)
            foreach (var (name, value) in inputs)
            {
                if (scope.ContainsKey(name)) throw new InvalidOperationException($"Input '{name}' conflicts with module.");
                scope = scope.Add(name, value);
            }
        foreach (var port in DeclaredInputs)
        {
            var value = scope.GetValueOrDefault(port.Id) ?? new MissingInput(port.Id);
            if (value is not (MissingInput or InvalidInput) && port.Type != null)
                value = runtime.Guard(port, value);
            scope = scope.SetItem(port.Id, value);
        }
        return runtime.Eval(program, scope);
    }
}

internal sealed class Runtime
{
    readonly Dictionary<string, object> globals = new(40, StringComparer.Ordinal);
    readonly IReadOnlyDictionary<string, object> host;
    Dictionary<string, object>? extensions;
    internal IEnumerable<string> Names => globals.Keys.Concat(host.Keys).Concat(Extensions.Keys);
    private static readonly string[] Operators = ["+", "-", "*", "/", "%", "==", "!=", "<", ">", "<=", ">=", "neg"];
    private static readonly string[] Modes = ["longest", "shortest", "cycle", "strict"];
    readonly double meter;
    int depth;
    int remaining = 2_000_000;

    public Runtime(IReadOnlyDictionary<string, object>? library)
    {
        // GH's frozen library is safe to share. Preserve snapshot semantics and
        // case-sensitive lookup for arbitrary callers supplying a mutable map.
        host = library switch
        {
            null => FrozenDictionary<string, object>.Empty,
            FrozenDictionary<string, object> frozen when frozen.Comparer.Equals(StringComparer.Ordinal) => frozen,
            _ => new Dictionary<string, object>(library, StringComparer.Ordinal)
        };
        meter = Num(host.GetValueOrDefault("meter", 1d));
        globals["overload"] = (Raw)Overload;
        globals["true"] = true;
        globals["false"] = false;
        globals["pi"] = Math.PI;
        globals["not"] = (Native)(args =>
        {
            Arity("not", args, 1);
            return !Boolean(args[0], "not");
        });
        foreach (var op in Operators)
        {
            var fallback = library?.GetValueOrDefault(op == "neg" ? "-" : op) as Native;
            globals[op] = (Native)(args =>
            {
                Arity(op, args, op == "neg" ? 1 : 2);
                if (args.Length == 2 && args[0] is string left && args[1] is string right)
                {
                    int order = string.CompareOrdinal(left, right);
                    return op switch
                    {
                        "+" => left + right, "==" => order == 0, "!=" => order != 0,
                        "<" => order < 0, "<=" => order <= 0, ">" => order > 0, ">=" => order >= 0,
                        _ => throw new InvalidOperationException($"'{op}' is not defined for text.")
                    };
                }
                if (op == "+" && (args[0] is string || args[1] is string))
                    throw new InvalidOperationException("To join text with a number or boolean, convert it first, for example \"n = \" + text(3).");
                if (args is [bool first, bool second] && op is "==" or "!=")
                    return op == "==" ? first == second : first != second;
                if (fallback != null && (!Numeric(args[0]) || args.Length == 2 && !Numeric(args[1]))) return fallback(args);
                double x = Num(args[0]);
                if (op == "neg") return -x;
                double y = Num(args[1]);
                return op switch
                {
                    "+" => x + y, "-" => x - y, "*" => x * y,
                    "/" or "%" when y == 0 => throw new InvalidOperationException("Division by zero."),
                    "/" => x / y, "%" => x % y, "==" => x == y, "!=" => x != y,
                    ">" => x > y, "<" => x < y, ">=" => x >= y, "<=" => x <= y,
                    _ => throw new InvalidOperationException()
                };
            });
        }
        globals["-u"] = globals["neg"];
        foreach (var mode in Modes)
            Register(mode, 3, a => Shapes.Lift(row => Invoke(a[2], row), [a[0], a[1]], mode));

        Register("flatten", 1, a =>
        {
            var branches = Materialize(a[0]).Branches;
            ExpansionBudget.Reserve(branches.Values.Sum(b => (long)b.Length));
            return branches.Values.SelectMany(b => b).ToArray();
        });
        Register("paths", 1, a =>
        {
            var branches = TreeAccess.AsTree(a[0]).Branches;
            ExpansionBudget.Reserve(branches.Count);
            return branches.Keys.Select(path => (object)TreeAccess.Address(path)).ToArray();
        });
        Register("branch", 2, a => TreeAccess.ExactBranch(a[0], a[1]).Items);
        Register("at", 2, a =>
        {
            if (a[0] is Tree) throw new InvalidOperationException("at expects a list. Use branch or item_at for trees.");
            var list = a[0] as object[] ?? [a[0]];
            int i = Count(a[1]);
            return i < list.Length ? list[i] : throw new InvalidOperationException($"Index {i} outside list of length {list.Length}.");
        });
        Register("tree", 1, a => Shapes.ToTree(a[0]));
        Register("branches", 2, a => EachBranch(TreeAccess.AsTree(a[0]), b => Invoke(a[1], [b])));
        Register("graft", 1, a => Shapes.ToTree(EachBranch(Materialize(a[0]),
            b =>
            {
                ExpansionBudget.Reserve(2L * b.Length);
                return b.Select(v => (object)new object[] { v }).ToArray();
            })));
        Collection("map", 2, (b, a) => b.Select(v => Invoke(a[1], [v])).ToArray());
        Collection("filter", 2, (b, a) => b.Where(v => Invoke(a[1], [v]) is bool ok
            ? ok : throw new InvalidOperationException("filter expects a boolean predicate.")).ToArray());
        Collection("sort_by", 2, (b, a) => SortBy(b, a[1]));
        Collection("reverse", 1, (b, _) => b.Reverse().ToArray());
        Collection("sum", 1, (b, _) => b.Sum(Num));
        Collection("average", 1, (b, _) => b.Length == 0 ? b : b.Average(Num));
        Collection("len", 1, (b, _) => (double)b.Length);
        Collection("take", 2, (b, a) =>
        {
            int count = Math.Min(b.Length, Count(a[1]));
            ExpansionBudget.Reserve(count);
            return b[..count];
        });
        Collection("chunk", 2, (b, a) =>
        {
            int size = Count(a[1]);
            if (size == 0) throw new InvalidOperationException("Use a positive chunk size, at least 1.");
            ExpansionBudget.Reserve(b.Length + (b.Length + (long)size - 1) / size);
            return b.Chunk(size).Cast<object>().ToArray();
        });
    }

    // The extension sets used TryAdd after host registration. Keep that lookup
    // order without constructing dozens of unused callbacks for every solve.
    private Dictionary<string, object> Extensions
    {
        get
        {
            if (extensions != null) return extensions;
            extensions = new(50, StringComparer.Ordinal);
            DataOps.Register(extensions, Invoke);
            ParentMatching.Register(extensions, Invoke);
            TreeAccess.Register(extensions, Invoke);
            return extensions;
        }
    }

    private bool TryGlobal(string id, [NotNullWhen(true)] out object? value) =>
        globals.TryGetValue(id, out value) || host.TryGetValue(id, out value) || Extensions.TryGetValue(id, out value);

    static void Arity(string name, object[] args, int n)
    {
        if (args.Length != n) throw new InvalidOperationException($"{name} expects {n} arguments, received {args.Length}.");
    }

    static string ValueKind(object v) => v switch
    {
        object[] => "List", Tree => "Tree", Native or Raw => "Function",
        bool => "Boolean", string => "Text", _ when Numeric(v) => "Number",
        _ => v.GetType().Name
    };

    static bool Numeric(object v) => v is double or float or int or long;
    static double Num(object v) => Numeric(v) ? Convert.ToDouble(v)
        : throw new InvalidOperationException($"Expected a number, received {ValueKind(v)}.");

    static int Count(object value)
    {
        if (value is object[] { Length: 1 } list) value = list[0];
        double n = Num(value);
        if (n < 0 || n > int.MaxValue || n != Math.Truncate(n))
            throw new InvalidOperationException("Expected a nonnegative integer.");
        return (int)n;
    }

    void Register(string name, int n, Raw f) =>
        globals[name] = (Raw)(a => { Arity(name, a, n); return f(a); });

    static Tree Materialize(object value) => value is Tree { IsFlat: true } tree ? tree : Shapes.ToTree(value);

    static Tree EachBranch(Tree tree, Func<object[], object> f) =>
        tree.MapBranches((_, items) =>
        {
            var value = f(items);
            return value as object[] ?? [value];
        });

    object[] SortBy(object[] items, object key)
    {
        bool? text = null;
        object Key(object value)
        {
            var k = Invoke(key, [value]);
            bool isText = k is string;
            if ((!isText && !Numeric(k)) || (text ??= isText) != isText)
                throw new InvalidOperationException("sort_by keys must be all Number or all Text.");
            return isText ? k : Num(k);
        }
        // OrderBy caches each key and retains input order for ties.
        return items.OrderBy(Key, KeyComparer).ToArray();
    }

    private static readonly IComparer<object> KeyComparer = Comparer<object>.Create((x, y) =>
        x is string a ? string.CompareOrdinal(a, (string)y) : ((double)x).CompareTo((double)y));

    void Collection(string name, int n, Func<object[], object[], object> f) =>
        Register(name, n, a =>
        {
            object Apply(object[] items)
            {
                if (name is "map" or "filter" or "sort_by" or "reverse")
                    ExpansionBudget.Reserve(items.Length);
                return f(items, a);
            }
            return a[0] is Tree t ? EachBranch(t, Apply) : Apply(a[0] as object[] ?? [a[0]]);
        });

    object Invoke(object fn, object[] args)
    {
        if (fn is Raw raw) return raw(args);
        if (fn is not Native native) throw new InvalidOperationException("Expected a function.");
        foreach (var arg in args)
            if (arg is object[] or Tree) return Lift(native, args);
        Tick();
        return native(args);
    }

    private object Lift(Native native, object[] args) =>
        Shapes.Lift(a => { Tick(); return native(a); }, args);

    private string ArgumentType(object value) => value switch
    {
        object[] => "List",
        Tree => "Tree",
        Native or Raw => "Function",
        bool => "Boolean",
        string => "Text",
        _ when Numeric(value) => "Number",
        _ when host.GetValueOrDefault("type_of") is Native lookup => (string)lookup([value]),
        _ => value.GetType().Name
    };

    internal Lazy<object> Guard(InputSpec port, object value) => new(() =>
    {
        // Build the diagnostic address only while unwinding a failed check.
        string? Check(object item, int depth)
        {
            Tick();
            if (depth > 192) throw Located($"{port.Site.Location}: Input nested too deeply.");
            if (port.Type is not ("List" or "Tree"))
            {
                if (item is Tree tree)
                {
                    foreach (var branch in tree.Branches)
                        if (Check(branch.Value, depth + 1) is string problem) return $"{{{branch.Key}}}{problem}";
                    return null;
                }
                if (item is object[] items)
                {
                    for (int i = 0; i < items.Length; i++)
                        if (Check(items[i], depth + 1) is string problem) return $"[{i}]{problem}";
                    return null;
                }
            }
            var actual = ArgumentType(item);
            if (port.Type == "List" && item is Tree)
                return $" expects List, received Tree. Use branch({port.Id}, [0, 0]) to select a path or flatten({port.Id}) to combine all paths. Remove the List guard first.";
            return SlgTypes.Score(actual, port.Type!) < 0 ? $" expects {port.Type}, received {actual}." : null;
        }
        if (Check(value, 0) is string problem)
        {
            // A flat list or scalar on a wire represents the sole branch {0}.
            // Keep explicit tree paths and nested programmatic inputs intact.
            if (port.Type is not ("List" or "Tree") && value is not Tree)
            {
                if (value is not object[] list) problem = "{0}[0]" + problem;
                else if (!list.Any(v => v is Tree or object[])) problem = "{0}" + problem;
            }
            throw Located($"{port.Site.Location}: Input '{port.Id}'{problem}");
        }
        return value;
    });

    private sealed class Closure(Runtime runtime, Lambda lambda, ImmutableDictionary<string, object> env)
    {
        internal Lambda Definition => lambda;

        internal object Call(object[] args)
        {
            if (args.Length > lambda.Parameters.Length ||
                args.Length < lambda.Parameters.Length && lambda.Defaults[args.Length] == null)
            {
                if (lambda.Defaults.LastOrDefault() == null) Arity("Function", args, lambda.Parameters.Length);
                throw new InvalidOperationException($"Function expects {lambda.Signature}, received {args.Length} arguments.");
            }
            var inner = env;
            for (int i = 0; i < lambda.Parameters.Length; i++)
            {
                var value = i < args.Length ? args[i] : runtime.Eval(lambda.Defaults[i]!, inner);
                if (lambda.Types[i] is string expected)
                {
                    string actual = runtime.ArgumentType(value);
                    if (SlgTypes.Score(actual, expected) < 0)
                        throw new InvalidOperationException($"Parameter '{lambda.Parameters[i]}' expects {expected}, received {actual}.");
                }
                inner = inner.SetItem(lambda.Parameters[i], value);
            }
            return runtime.Eval(lambda.Body, inner, localBlock: true);
        }
    }

    private object Overload(object[] functions)
    {
        if (functions.Length < 2) throw new InvalidOperationException("overload expects at least two lambdas.");
        var cases = Array.ConvertAll(functions, f => f is Raw { Target: Closure closure } ? closure :
            throw new InvalidOperationException("overload expects SLG lambdas. Wrap a built-in in a lambda."));
        return (Raw)(args =>
        {
            var types = Array.ConvertAll(args, ArgumentType);
            int best = -1;
            Closure? selected = null;
            bool ambiguous = false;
            foreach (var candidate in cases)
            {
                Tick();
                int score = candidate.Definition.Match(types);
                if (score < 0 || score < best) continue;
                ambiguous = score == best;
                best = score;
                selected = candidate;
            }
            if (selected == null || ambiguous)
            {
                string problem = ambiguous ? "Ambiguous overload" : "No matching overload";
                string choices = string.Join(", ", cases.Select(c => c.Definition.Signature));
                throw new InvalidOperationException($"{problem} for ({string.Join(", ", types)}). Candidates: {choices}.");
            }
            // Never catch body or default errors to try a different overload.
            return selected.Call(args);
        });
    }

    void Tick()
    {
        if (--remaining < 0) throw new InvalidOperationException("Evaluation budget exceeded.");
    }

    private static bool Boolean(object value, string op) => value is bool flag ? flag :
        throw new InvalidOperationException($"{op} requires a boolean, got {ValueKind(value)}. Use map or filter for collections.");

    private object EvaluateCall(Call call, ImmutableDictionary<string, object> env)
    {
        try
        {
            // Special forms must select a branch before evaluating arguments.
            // Keep user-defined functions with these names valid in old scripts.
            if (call.Target is Name { Id: "if" or "and" or "or" } special && !env.ContainsKey(special.Id))
            {
                string op = special.Id;
                Arity(op, call.Args, op == "if" ? 3 : 2);
                bool first = Boolean(Eval(call.Args[0], env), op);
                if (op == "if") return Eval(call.Args[first ? 1 : 2], env);
                if (op == "and" ? !first : first) return first;
                return Boolean(Eval(call.Args[1], env), op);
            }
            // GH sockets carry data. A socket named offset can still supply the
            // distance in offset(profile, offset). Callable locals take precedence.
            object Function(Expr expr) => expr is Name { Id: "offset" or "mesh" or "plane" } target
                && env.TryGetValue(target.Id, out var data) && data is not Delegate
                && TryGlobal(target.Id, out var builtin) ? builtin : Eval(expr, env);
            var fn = Function(call.Target);
            if (fn is not (Native or Raw) && call.Target is Name shadow && env.ContainsKey(shadow.Id)
                && TryGlobal(shadow.Id, out var original) && original is Native or Raw)
                throw new InvalidOperationException($"'{shadow.Id}' is a {ArgumentType(fn)} here. Rename the binding that hides the built-in function.");
            var args = new object[call.Args.Length];
            for (int i = 0; i < args.Length; i++)
                args[i] = call.IsCallback(i) && fn is Raw && call.Target is Name op && !env.ContainsKey(op.Id)
                    ? Function(call.Args[i]) : Eval(call.Args[i], env);
            return Invoke(fn, args);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException
            && call.Site is { Line: > 0 } name && !ex.Data.Contains(typeof(Runtime)))
        {
            // Keep the innermost location when a map or other higher-order function calls a lambda.
            string context = call.IsPipe ? " (pipe supplies the first argument)" : "";
            string message = name.Id is "+" or "-" or "*" or "/" or "%" or "==" or "!=" or ">" or "<" or ">=" or "<="
                ? $"{ex.Message} {name.Location}: '{name.Id}'"
                : $"{name.Location}: {name.Id}: {ex.Message}";
            throw Located(message + context, ex);
        }
    }

    private static InvalidOperationException Located(string message, Exception? cause = null)
    {
        var error = new InvalidOperationException(message, cause);
        if (cause?.Data.Contains(typeof(ParentMatching)) == true) error.Data[typeof(ParentMatching)] = true;
        error.Data[typeof(Runtime)] = true;
        return error;
    }

    private InvalidOperationException Unknown(Name name, ImmutableDictionary<string, object> env)
    {
        return Located(UnknownMessage(name, Names.Concat(env.Keys)));
    }

    internal static string BareConditional(Name name) =>
        $"{name.Location}: '{name.Id}' cannot be passed as a value. Use a lambda such as " +
        (name.Id == "if" ? "flag -> if(flag, 1, 0)." : $"(a, b) -> a {name.Id} b.");

    internal static string UnknownMessage(Name name, IEnumerable<string> available)
    {
        if (name.Id is "if" or "and" or "or") return BareConditional(name);
        bool member = name.Id.StartsWith('.');
        var candidates = available
            .Where(k => k.StartsWith('.') == member && k.Length > 0 &&
                (member || char.IsAsciiLetter(k[0]) || k[0] == '_'))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        int best = name.Id.TrimStart('.').Length switch { < 2 => 0, < 6 => 1, _ => 2 };
        string? suggestion = null;
        foreach (var candidate in candidates)
        {
            if (name.Id.Length > 64 || Math.Abs(name.Id.Length - candidate.Length) > best) continue;
            int distance = Distance(name.Id, candidate);
            if (distance > best) continue;
            suggestion = candidate;
            if (distance == 0) break;
            best = distance - 1;
        }
        string help = suggestion != null ? $" Did you mean '{suggestion}'?"
            : member && candidates.Any() ? " Available members: " + string.Join(", ", candidates) + "."
            : name.InModule ? " Module functions can only use built-ins and earlier bindings. Pass canvas values as arguments."
            : "";
        string prefix = name.Line == 0 ? "" : name.Location + ": ";
        return $"{prefix}Unknown {(member ? "member" : "name")} '{name.Id}'.{help}";
    }

    // Small, bounded edit distance including transposed adjacent letters.
    private static int Distance(string a, string b)
    {
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return 0;
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1,
                    d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    private Dictionary<string, object> EvaluateOutputs(Outputs outputs, ImmutableDictionary<string, object> env)
    {
        var results = new Dictionary<string, object>(StringComparer.Ordinal);
        for (int i = 0; i < outputs.Labels.Length; i++)
        {
            var label = outputs.Labels[i];
            try { results.Add(label, Eval(outputs.Values[i], env)); }
            catch (Exception e) { throw new InvalidOperationException($"Output '{label}': {e.Message}", e); }
        }
        return results;
    }

    public object Eval(Expr expr, ImmutableDictionary<string, object> env, bool localBlock = false)
    {
        Tick();
        // A higher-order callback can traverse many native/managed frames
        // per expression. The host thread may have only a 1 MB stack.
        if (depth >= 192 || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new InvalidOperationException("Expression nesting limit exceeded.");
        depth++;
        try
        {
            while (expr is Let binding)
            {
                if (!localBlock && env.ContainsKey(binding.Id)) throw new InvalidOperationException($"Duplicate name '{binding.Id}'.");
                env = env.SetItem(binding.Id, Eval(binding.Value, env));
                expr = binding.Body;
            }
            return expr switch
            {
                Text t => t.Value,
                Number n => n.Value * (n.Unit switch
                {
                    "mm" => meter / 1000, "cm" => meter / 100, "m" => meter,
                    "deg" => Math.PI / 180, _ => 1
                }),
                Name n => env.TryGetValue(n.Id, out var local) ?
                    local is MissingInput missing
                        ? throw Located($"{n.Location}: Missing input: {missing.Id}. Connect data or reapply after changing lib.")
                        : local is InvalidInput invalid ? throw Located($"{n.Location}: {invalid.Message}")
                        : local is Lazy<object> guard ? guard.Value : local :
                    TryGlobal(n.Id, out var global) ? global :
                    throw Unknown(n, env),
                Outputs outputs => EvaluateOutputs(outputs, env),
                Items items => Array.ConvertAll(items.Values, e => Eval(e, env)),
                Call call => EvaluateCall(call, env),
                Lambda lambda => (Raw)new Closure(this, lambda, env).Call,
                _ => throw new InvalidOperationException("Unknown expression.")
            };
        }
        finally { depth--; }
    }
}
