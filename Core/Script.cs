using System.Collections.Immutable;

namespace Slg;

public sealed class Script
{
    private readonly Expr program;
    private readonly Expr module;

    public IReadOnlyList<string> OutputNames { get; }
    public IReadOnlySet<string> ModuleExports { get; }
    private readonly bool named;

    private Script(string source, string? library)
    {
        program = Parser.Parse(source);
        try { module = Parser.Parse(library + "\n0"); }
        catch (FormatException e) { throw new FormatException($"lib: {e.Message}", e); }
        var exports = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        for (var node = module; node is Let binding; node = binding.Body)
            if (!binding.Id.StartsWith('_')) exports.Add(binding.Id);
        ModuleExports = exports.ToImmutable();
        var result = program;
        while (result is Let binding) result = binding.Body;
        named = result is Outputs;
        OutputNames = Array.AsReadOnly(result is Outputs outputs ? outputs.Labels : ["R"]);
    }

    public static Script Compile(string source, string? moduleSource = null) => new(source, moduleSource);

    // Only values can arrive on GH wires. Direct function calls resolve in SLG or lib.
    public IReadOnlyList<string> InputNames(IEnumerable<string>? hostNames = null)
    {
        var known = Builtins.Union(hostNames ?? []).Union(ModuleExports);

        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Visit(program, known);
        return found;

        void Visit(Expr expr, ImmutableHashSet<string> scope)
        {
            switch (expr)
            {
                case Name n when !n.Id.StartsWith('.') && !scope.Contains(n.Id) && seen.Add(n.Id):
                    found.Add(n.Id);
                    break;
                case Let let:
                    Visit(let.Value, scope);
                    if (seen.Contains(let.Id))
                        throw new FormatException($"'{let.Id}' is used before its binding.");
                    Visit(let.Body, scope.Add(let.Id));
                    break;
                case Lambda lambda:
                    Visit(lambda.Body, scope.Union(lambda.Parameters));
                    break;
                case Call call:
                    if (call.Target is not Name) Visit(call.Target, scope);
                    foreach (var arg in call.Args) Visit(arg, scope);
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
        var runtime = new Runtime(library);
        var scope = ImmutableDictionary<string, object>.Empty;
        // Module closures capture only earlier declarations, never canvas inputs.
        for (var node = module; node is Let binding; node = binding.Body)
            scope = scope.Add(binding.Id, runtime.Eval(binding.Value, scope));
        scope = scope.RemoveRange(scope.Keys.Where(k => k.StartsWith('_')));
        if (inputs != null)
            foreach (var (name, value) in inputs)
            {
                if (scope.ContainsKey(name)) throw new InvalidOperationException($"Input '{name}' conflicts with module.");
                scope = scope.Add(name, value);
            }
        return runtime.Eval(program, scope);
    }
}

internal sealed class Runtime
{
    readonly Dictionary<string, object> globals = new();
    internal IEnumerable<string> Names => globals.Keys;
    readonly double meter;
    int depth;
    int remaining = 2_000_000;

    public Runtime(IReadOnlyDictionary<string, object>? library)
    {
        if (library != null)
            foreach (var pair in library) globals.Add(pair.Key, pair.Value);
        meter = Num(globals.GetValueOrDefault("meter", 1d));
        globals["true"] = true;
        globals["false"] = false;
        globals["pi"] = Math.PI;
        foreach (var op in new[] { "+", "-", "*", "/", "%", "==", "!=", "<", ">", "<=", ">=", "neg" })
        {
            var fallback = globals.GetValueOrDefault(op == "neg" ? "-" : op) as Native;
            globals[op] = (Native)(args =>
            {
                Arity(op, args, op == "neg" ? 1 : 2);
                if (fallback != null && args.Any(v => !Numeric(v))) return fallback(args);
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
        foreach (var mode in new[] { "longest", "shortest", "cycle", "strict" })
            Register(mode, 3, a => Shapes.Lift(row => Invoke(a[2], row), [a[0], a[1]], mode));

        Register("flatten", 1, a => Shapes.ToTree(a[0]).Branches.Values.SelectMany(b => b).ToArray());
        Register("paths", 1, a => Shapes.ToTree(a[0]).Branches.Keys.Select(path =>
            (object)path.Split(';').Select(s => (object)double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToArray());
        Register("branch", 2, a =>
        {
            var indices = a[1] as object[] ?? [a[1]];
            var path = string.Join(";", indices.Select(Count));
            return Shapes.ToTree(a[0]).Branches.TryGetValue(path, out var branch)
                ? branch : throw new InvalidOperationException($"Missing branch {{{path}}}.");
        });
        Register("at", 2, a =>
        {
            var list = a[0] as object[] ?? throw new InvalidOperationException("at expects a list. Use branch for trees.");
            int i = Count(a[1]);
            return i < list.Length ? list[i] : throw new InvalidOperationException($"Index {i} outside list of length {list.Length}.");
        });
        Register("tree", 1, a => Shapes.ToTree(a[0]));
        Register("branches", 2, a => EachBranch(Shapes.ToTree(a[0]), b => Invoke(a[1], [b])));
        Register("graft", 1, a => Shapes.ToTree(EachBranch(Shapes.ToTree(a[0]),
            b => b.Select(v => (object)new object[] { v }).ToArray())));
        Collection("map", 2, (b, a) => b.Select(v => Invoke(a[1], [v])).ToArray());
        Collection("filter", 2, (b, a) => b.Where(v => Invoke(a[1], [v]) is bool ok
            ? ok : throw new InvalidOperationException("filter expects a boolean predicate.")).ToArray());
        Collection("sort_by", 2, (b, a) => b.OrderBy(v => Num(Invoke(a[1], [v]))).ToArray());
        Collection("reverse", 1, (b, _) => b.Reverse().ToArray());
        Collection("sum", 1, (b, _) => b.Sum(Num));
        Collection("average", 1, (b, _) => b.Average(Num));
        Collection("len", 1, (b, _) => (double)b.Length);
        Collection("take", 2, (b, a) => b.Take(Count(a[1])).ToArray());
        Collection("chunk", 2, (b, a) => b.Chunk(Count(a[1])).Cast<object>().ToArray());
    }

    static void Arity(string name, object[] args, int n)
    {
        if (args.Length != n) throw new InvalidOperationException($"{name} expects {n} arguments, received {args.Length}.");
    }

    static bool Numeric(object v) => v is double or float or int or long;
    static double Num(object v) => Numeric(v) ? Convert.ToDouble(v)
        : throw new InvalidOperationException($"Expected a number, received {v.GetType().Name}.");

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

    static Tree EachBranch(Tree tree, Func<object[], object> f) =>
        new(tree.Branches.Select(p =>
        {
            var value = f(p.Value);
            return new KeyValuePair<string, object[]>(p.Key, value as object[] ?? [value]);
        }));

    void Collection(string name, int n, Func<object[], object[], object> f) =>
        Register(name, n, a => a[0] is Tree t ? EachBranch(t, b => f(b, a))
            : f(a[0] as object[] ?? [a[0]], a));

    object Invoke(object fn, object[] args) => fn switch
    {
        Native native => Shapes.Lift(a => { Tick(); return native(a); }, args),
        Raw raw => raw(args),
        _ => throw new InvalidOperationException("Expected a function.")
    };

    void Tick()
    {
        if (--remaining < 0) throw new InvalidOperationException("Evaluation budget exceeded.");
    }

    private object EvaluateCall(Call call, ImmutableDictionary<string, object> env)
    {
        var fn = Eval(call.Target, env);
        var args = Array.ConvertAll(call.Args, e => Eval(e, env));
        try { return Invoke(fn, args); }
        catch (ArgumentException ex) when (call.Target is Name { Line: > 0 } name)
        {
            throw new InvalidOperationException($"Line {name.Line}, column {name.Column}: {name.Id}: {ex.Message}", ex);
        }
    }

    private InvalidOperationException Unknown(Name name)
    {
        bool member = name.Id.StartsWith('.');
        string prefix = name.Line == 0 ? "" : $"Line {name.Line}, column {name.Column}: ";
        string candidates = member ? " Available members: " + string.Join(", ", globals.Keys.Where(k => k.StartsWith('.'))) : "";
        return new InvalidOperationException($"{prefix}Unknown {(member ? "member" : "name")} '{name.Id}'.{candidates}");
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

    public object Eval(Expr expr, ImmutableDictionary<string, object> env)
    {
        Tick();
        if (++depth > 192) throw new InvalidOperationException("Expression nesting limit exceeded.");
        try
        {
            while (expr is Let binding)
            {
                if (env.ContainsKey(binding.Id)) throw new InvalidOperationException($"Duplicate name '{binding.Id}'.");
                env = env.Add(binding.Id, Eval(binding.Value, env));
                expr = binding.Body;
            }
            return expr switch
            {
                Number n => n.Value * (n.Unit switch
                {
                    "mm" => meter / 1000, "cm" => meter / 100, "m" => meter,
                    "deg" => Math.PI / 180, _ => 1
                }),
                Name n => env.TryGetValue(n.Id, out var local) ? local :
                    globals.TryGetValue(n.Id, out var global) ? global :
                    throw Unknown(n),
                Outputs outputs => EvaluateOutputs(outputs, env),
                Items items => Array.ConvertAll(items.Values, e => Eval(e, env)),
                Call call => EvaluateCall(call, env),
                Lambda lambda => (Raw)(args =>
                {
                    Arity("Function", args, lambda.Parameters.Length);
                    var inner = env;
                    for (int i = 0; i < args.Length; i++) inner = inner.SetItem(lambda.Parameters[i], args[i]);
                    return Eval(lambda.Body, inner);
                }),
                _ => throw new InvalidOperationException("Unknown expression.")
            };
        }
        finally { depth--; }
    }
}
