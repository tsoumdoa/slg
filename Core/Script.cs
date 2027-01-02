using System.Collections;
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
    public IReadOnlyList<int> PipeOutputLines { get; }
    public IReadOnlySet<string> ModuleExports { get; }
    public IReadOnlyList<InputSpec> DeclaredInputs { get; }
    public string SavedSource { get; }
    private readonly bool named;
    private CachePlan? cachePlan;
    private string[] inputNames = [];

    internal Script(string source, string? library, Expr? parsed = null, Expr? parsedModule = null)
    {
        program = parsed ?? Parser.Parse(source);
        DeclaredInputs = Array.Empty<InputSpec>();
        if (program is InputBlock block)
        {
            program = block.Body;
            DeclaredInputs = Array.AsReadOnly(block.Ports);
        }
        try { module = parsedModule ?? Parser.ParseModule(library ?? ""); }
        catch (FormatException e) { throw new FormatException($"lib: {e.Message}", e); }
        var exports = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        for (var node = module; node is Let binding; node = binding.Body)
            if (binding.Id[0] is not ('_' or '$')) exports.Add(binding.Id);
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
        var pipes = (result as Outputs)?.Pipes ?? [];
        PipeOutputLines = pipes.Length == 0 ? [] : Array.AsReadOnly(pipes.Select(p => p.Label.Line).ToArray());
        SavedSource = WithoutRenames(source, pipes);
    }

    // Inputs precede outputs and both sets of clauses are already in source order.
    // Copy only once, leaving comments, literal strings and the original line endings intact.
    private string WithoutRenames(string source, PipeOutput[] pipes)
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
        int rename = 0;
        foreach (var pipe in pipes)
        {
            if (pipe.InsertAt < 0) continue;
            while (rename < OutputRenames.Count && OutputRenames[rename].Start < pipe.InsertAt)
            {
                var port = OutputRenames[rename++];
                Skip(port.Start, port.End);
            }
            (saved ??= new(source.Length)).Append(source, cursor, pipe.InsertAt - cursor).Append(pipe.Label.Id);
            cursor = pipe.InsertAt;
        }
        for (; rename < OutputRenames.Count; rename++) Skip(OutputRenames[rename].Start, OutputRenames[rename].End);
        return saved == null ? source : saved.Append(source, cursor, source.Length - cursor).ToString();
    }

    public static Script Compile(string source, string? moduleSource = null) => new(source, moduleSource);

    // Only values can arrive on GH wires. Direct function calls resolve in SLG or lib.
    public IReadOnlyList<string> InputNames(IEnumerable<string>? hostNames = null,
        IEnumerable<string>? existingInputs = null)
    {
        var known = Builtins.Union(hostNames ?? []);
        var sockets = ImmutableHashSet.CreateRange(existingInputs ?? []);

        var found = DeclaredInputs.Select(p => p.Id).ToList();
        var seen = new Dictionary<string, (Name Site, int Order)>(StringComparer.Ordinal);
        int order = 0;
        Visit(program, new LocalNames(ModuleExports, found));
        return found;

        // A function keeps its name where one is called or passed. Where only data makes sense the name is a
        // wire. Elsewhere it is one if the block already has that socket, so that a new built-in does not
        // steal it from a saved definition.
        bool IsWire(string name, bool data, bool callback) => !known.Contains(name) || !callback
            && (sockets.Contains(name) || data && !Runtime.Constants.Contains(name) || name is "offset" or "mesh");

        void Visit(Expr expr, LocalNames scope, bool data = false, bool callback = false)
        {
            // A free name in a sibling expression can also be a lambda local.
            int start = order;
            while (expr is Let let)
            {
                // A direct pipe receiver such as plane |> out(frame) still
                // denotes the input even after lowering the output binding.
                Visit(let.Value, let.Recursive && !known.Contains(let.Id) ? scope.Add(let.Id) : scope, data: let.Id.StartsWith('$'));
                if (seen.TryGetValue(let.Id, out var reference) && reference.Order >= start)
                    throw new FormatException($"{reference.Site.Location}: '{let.Id}' is used before its binding. Move the binding above this expression.");
                scope = scope.Add(let.Id, let.Value);
                expr = let.Body;
            }
            switch (expr)
            {
                case Name { Id: "if" or "and" or "or" } n when !scope.Contains(n.Id):
                    throw new FormatException(Runtime.BareConditional(n));
                case Name n when !n.Id.StartsWith(':') && !n.Id.StartsWith('.') && !scope.Contains(n.Id) && IsWire(n.Id, data, callback):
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
                    // In plane.x, plane |> ... and radius * 2 the name can only be data, while
                    // plane(...) and map(points, plane) use the function. A branch of if, a list
                    // or an argument of your own function can hold either, so the function wins.
                    bool builtin = call.Target is Name op && !scope.Hides(op.Id);
                    bool takesData = builtin && call.Target is not Name { Id: "if" or "try" or "overload" };
                    for (int i = 0; i < call.Args.Length; i++)
                    {
                        bool slot = builtin && call.IsCallback(i);
                        Visit(call.Args[i], scope, takesData && !slot || call.IsPipe && i == 0, slot);
                    }
                    break;
                case Items items:
                    foreach (var value in items.Values) Visit(value, scope);
                    break;
                case Outputs outputs:
                    foreach (var value in outputs.Values) Visit(value, scope, data: true);
                    break;
            }
        }
    }

    private static readonly ImmutableHashSet<string> Builtins = Runtime.DefaultBuiltinNames;
    internal static bool IsBuiltin(string name) => Builtins.Contains(name) || Editing.IsFunction(name);

    private CachePlan GetCachePlan() =>
        LazyInitializer.EnsureInitialized(ref cachePlan, () => CachePlan.Build(module, program));

    public IReadOnlyDictionary<string, object> RunOutputs(IReadOnlyDictionary<string, object>? inputs = null,
        IReadOnlyDictionary<string, object>? library = null)
    {
        var value = Run(inputs, library);
        return named ? (IReadOnlyDictionary<string, object>)value
            : new Dictionary<string, object> { ["R"] = value };
    }

    public IReadOnlyDictionary<string, object> RunCached(IReadOnlyDictionary<string, object>? inputs = null,
        IReadOnlyDictionary<string, object>? library = null, SolveCache? cache = null) => RunCached(inputs, library, cache, null);

    /// <param name="stop">Asked every few milliseconds on the calling thread. Returning true ends the
    /// evaluation with an OperationCanceledException.</param>
    public IReadOnlyDictionary<string, object> RunCached(IReadOnlyDictionary<string, object>? inputs,
        IReadOnlyDictionary<string, object>? library, SolveCache? cache, Func<bool>? stop)
    {
        var value = RunInternal(inputs, library, cache, stop);
        return named ? (IReadOnlyDictionary<string, object>)value
            : new Dictionary<string, object> { ["R"] = value };
    }

    public object Run(IReadOnlyDictionary<string, object>? inputs = null,
        IReadOnlyDictionary<string, object>? library = null) =>
        RunInternal(inputs, library, null);

    private object RunInternal(IReadOnlyDictionary<string, object>? inputs,
        IReadOnlyDictionary<string, object>? library, SolveCache? cache, Func<bool>? stop = null)
    {
        using var budget = ExpansionBudget.Enter();
        CachePlan? plan = cache != null ? GetCachePlan() : null;
        using var runtime = new Runtime(library, cache, plan, stop);
        using var cacheScope = cache != null
            ? cache.BeginRun(this, plan!, library, inputs, runtime.Meter, out bool active)
            : Activate(out active);
        if (cache != null && !active) runtime.DisableCache();

        var scope = Runtime.Scope.Empty;
        bool hasModule = module is Let;
        // Module closures capture only earlier declarations, never canvas inputs.
        for (var node = module; node is Let binding; node = binding.Body)
            scope = runtime.Bind(binding, scope, program: true);

        int initialCapacity = (hasModule ? ModuleExports.Count : 0) + (inputs?.Count ?? 0) + DeclaredInputs.Count;
        Dictionary<string, object>? baseBindings = initialCapacity > 0
            ? new Dictionary<string, object>(initialCapacity, StringComparer.Ordinal)
            : null;
        if (hasModule && baseBindings != null)
        {
            foreach (var export in ModuleExports)
                if (scope.TryGetValue(export, out var exported))
                    baseBindings[export] = exported;
        }
        if (inputs != null && baseBindings != null)
        {
            foreach (var (name, value) in inputs)
            {
                if (baseBindings.ContainsKey(name)) throw new InvalidOperationException($"Input '{name}' conflicts with module.");
                baseBindings.Add(name, value);
            }
        }
        if (DeclaredInputs.Count > 0 && baseBindings != null)
        {
            foreach (var port in DeclaredInputs)
            {
                var value = baseBindings.GetValueOrDefault(port.Id) ?? new MissingInput(port.Id);
                if (value is MissingInput && port.Default != null) value = runtime.Eval(port.Default, Runtime.Scope.Empty);
                if (value is not (MissingInput or InvalidInput) && port.Type != null)
                    value = new Runtime.GuardedInput(value, runtime.Guard(port, value));
                baseBindings[port.Id] = value;
            }
        }
        runtime.SetInputs(this, baseBindings);
        var rootScope = baseBindings is { Count: > 0 } ? Runtime.Scope.FromDictionary(baseBindings) : Runtime.Scope.Empty;
        return runtime.EvalProgram(program, rootScope);

        static SolveCache.RunScope Activate(out bool active) { active = false; return default; }
    }

    // Compiled callbacks depend on which names the inputs hide. They rarely change between solves.
    internal string[] NamesOf(Dictionary<string, object>? bindings)
    {
        var names = inputNames;
        bool same = names.Length == (bindings?.Count ?? 0);
        for (int i = 0; same && i < names.Length; i++) same = bindings!.ContainsKey(names[i]);
        return same ? names : inputNames = bindings?.Keys.ToArray() ?? [];
    }
}

internal sealed partial class Runtime : IDisposable
{
    private static readonly string[] Operators = ["+", "-", "*", "/", "%", "^", "==", "!=", "<", ">", "<=", ">=", "neg"];
    private static readonly string[] InstanceBuiltinNames =
        ["overload", "longest", "shortest", "cycle", "strict", "branches", "map", "filter", "sort_by"];
    /// <summary>Built-in names that hold data, so they never become sockets.</summary>
    internal static readonly FrozenSet<string> Constants = new[]
        { "true", "false", "pi", "tau", "meter", "origin", "x", "y", "z", "world_xy", "world_yz", "world_zx" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly object BoxedTrue = true;
    private static readonly object BoxedFalse = false;
    private static readonly object BoxedPi = Math.PI;

    private static readonly FrozenDictionary<string, object> StaticBuiltins = BuildStaticBuiltins();
    private static readonly FrozenDictionary<string, object> DefaultOperators = BuildOperatorTable(null);
    private static readonly ConditionalWeakTable<FrozenDictionary<string, object>, FrozenDictionary<string, object>> FrozenHostOperators = new();

    internal static readonly ImmutableHashSet<string> DefaultBuiltinNames = BuildDefaultBuiltinNames();
    internal static bool IsOperator(string name) => DefaultOperators.ContainsKey(name);

    private readonly IReadOnlyDictionary<string, object> host;
    private readonly FrozenDictionary<string, object>? hostOperators;
    private Dictionary<string, object>? dynamicOperators;
    private Dictionary<string, object>? instanceGlobals;
    private Dictionary<string, object>? extensions;
    private DataOps.Instance? sequences;
    private int deferredSequenceCost;
    private int SequenceRemaining => sequences != null ? sequences.Remaining : DataOps.Instance.Limit - deferredSequenceCost;
    private SolveCache? cache;
    private readonly CachePlan? plan;
    internal CachePlan Plan => plan!;
    private Dictionary<int, LoopSite>? loopSites;

    // Only compare identities inside one evaluation. Never retain these
    // references in SolveCache, where the host can edit data between solves.
    private sealed class LoopSite(int count)
    {
        private readonly object[] previous = new object[count];
        private bool seen;
        internal int Probes;
        internal object? LastValue;

        internal bool SameInputs(string[] names, Scope env)
        {
            bool same = seen;
            for (int i = 0; i < names.Length; i++)
            {
                var value = env.TryGetValue(names[i], out var found) ? found : CacheValues.Absent;
                same &= ReferenceEquals(previous[i], value);
                previous[i] = value;
            }
            seen = true;
            return same;
        }
    }
    // A compiled step takes this much less time than interpreting a node.
    private const int StepsPerTick = 20;
    private readonly double meter;
    private int depth;
    private int maxDepth;
    // Interpreting this much takes a few seconds. The host can stop an evaluation earlier.
    internal const int Limit = 100_000_000;
    private int remaining = Limit;
    // Work of compiled callbacks that the count above leaves out.
    private long compiledSteps;

    private const int TicksBetweenPolls = 64;
    private static readonly long PollInterval = System.Diagnostics.Stopwatch.Frequency / 300;
    private readonly Func<bool>? stop;
    private int pollAt;
    private long polled;

    [ThreadStatic] private static Runtime? active;
    private readonly Runtime? outer;
    /// <summary>The evaluation that this thread is running.</summary>
    internal static Runtime? Active => active;

    // The stack check usually stops a runaway recursion first. This bounds it on a thread with a huge stack.
    private const int MaxDepth = 20_000;
    private static LimitException TooDeep() =>
        new("Expression nesting limit exceeded. A function that calls itself needs a condition that ends it.");

    internal double Meter => meter;
    internal object Host => host;
    /// <summary>The names of the inputs. The same array means the same names.</summary>
    internal string[] Inputs => inputNames ??= script?.NamesOf(inputs) ?? [];
    private string[]? inputNames;
    private Script? script;
    private Dictionary<string, object>? inputs;
    internal void SetInputs(Script script, Dictionary<string, object>? inputs) => (this.script, this.inputs) = (script, inputs);
    internal void DisableCache() => cache = null;

    // Embedders can call returned functions after RunCached has finished.
    // They retain lexical bindings but must never access a recycled cache slot.
    public void Dispose()
    {
        cache = null;
        loopSites = null;
        active = outer;
    }

    internal IEnumerable<string> Names =>
        StaticBuiltins.Keys
            .Concat(DefaultOperators.Keys)
            .Concat(InstanceBuiltinNames)
            .Concat(host.Keys)
            .Concat(Catalog.CoreFunctions.Keys)
            .Concat(Extensions.Keys);

    public Runtime(IReadOnlyDictionary<string, object>? library, SolveCache? cache = null, CachePlan? plan = null, Func<bool>? stop = null)
    {
        this.cache = cache;
        this.plan = plan;
        // GH's frozen library is safe to share. Preserve snapshot semantics and
        // case-sensitive lookup for arbitrary callers supplying a mutable map.
        if (library == null)
        {
            host = FrozenDictionary<string, object>.Empty;
            hostOperators = DefaultOperators;
        }
        else if (library is FrozenDictionary<string, object> frozen && frozen.Comparer.Equals(StringComparer.Ordinal))
        {
            host = frozen;
            hostOperators = FrozenHostOperators.GetValue(frozen, static lib => HasAnyOperator(lib) ? BuildOperatorTable(lib) : DefaultOperators);
        }
        else
        {
            var copy = new Dictionary<string, object>(library, StringComparer.Ordinal);
            host = copy;
            hostOperators = HasAnyOperator(copy) ? null : DefaultOperators;
        }
        meter = host.TryGetValue("meter", out var m) ? Num(m) : 1d;
        outer = active;
        active = this;
        this.stop = stop ?? outer?.stop;
        if (this.stop != null) (pollAt, polled) = (remaining, System.Diagnostics.Stopwatch.GetTimestamp());
    }

    private static bool HasAnyOperator(IReadOnlyDictionary<string, object> library)
    {
        foreach (var op in Operators)
            if (library.ContainsKey(op == "neg" ? "-" : op)) return true;
        return false;
    }

    private static FrozenDictionary<string, object> BuildStaticBuiltins()
    {
        var map = new Dictionary<string, object>(20, StringComparer.Ordinal)
        {
            ["true"] = BoxedTrue,
            ["false"] = BoxedFalse,
            ["pi"] = BoxedPi,
            ["tau"] = Math.Tau,
            ["not"] = (Native)(args =>
            {
                Arity("not", args, 1);
                return !Boolean(args[0], "not") ? BoxedTrue : BoxedFalse;
            }),
            ["flatten"] = Fixed("flatten", 1, a => Shapes.Flatten(a[0])),
            ["paths"] = Fixed("paths", 1, a =>
            {
                var branches = TreeAccess.AsTree(a[0]).Branches;
                ExpansionBudget.Reserve(branches.Count);
                var keys = new object[branches.Count];
                int i = 0;
                foreach (var path in branches.Keys) keys[i++] = TreeAccess.Address(path);
                return keys;
            }),
            ["branch"] = Fixed("branch", 2, a => TreeAccess.ExactBranch(a[0], a[1]).Items),
            ["at"] = Fixed("at", 2, a => ApplyAt(a[0], a[1])),
            ["tree"] = Fixed("tree", 1, a => Shapes.ToTree(a[0])),
            ["graft"] = Fixed("graft", 1, a => Shapes.ToTree(EachBranch(Materialize(a[0]),
                b =>
                {
                    ExpansionBudget.Reserve(2L * b.Length);
                    var output = new object[b.Length];
                    for (int i = 0; i < b.Length; i++) output[i] = new object[] { b[i] };
                    return output;
                }))),
            ["reverse"] = StaticCollection("reverse", 1, (b, _) => ApplyReverseItems(b)),
            ["sum"] = StaticCollection("sum", 1, (b, _) => ApplySumItems(b)),
            ["average"] = StaticCollection("average", 1, (b, _) => ApplyAverageItems(b)),
            ["len"] = StaticCollection("len", 1, (b, _) => (double)b.Length),
            ["take"] = StaticCollection("take", 2, (b, a) => ApplyTakeItems(b, a[1])),
            ["chunk"] = StaticCollection("chunk", 2, (b, a) => ApplyChunkItems(b, a[1]))
        };
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, object> BuildOperatorTable(IReadOnlyDictionary<string, object>? library)
    {
        var table = new Dictionary<string, object>(Operators.Length + 1, StringComparer.Ordinal);
        foreach (var op in Operators)
            table[op] = MakeOperator(op, library?.GetValueOrDefault(op == "neg" ? "-" : op) as Native);
        table["-u"] = table["neg"];
        return table.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static Native MakeOperator(string op, Native? fallback) => args =>
    {
        Arity(op, args, op == "neg" ? 1 : 2);
        if (args.Length == 2 && args[0] is string left && args[1] is string right)
        {
            int order = string.CompareOrdinal(left, right);
            return op switch
            {
                "+" => left + right,
                "==" => order == 0 ? BoxedTrue : BoxedFalse,
                "!=" => order != 0 ? BoxedTrue : BoxedFalse,
                "<" => order < 0 ? BoxedTrue : BoxedFalse,
                "<=" => order <= 0 ? BoxedTrue : BoxedFalse,
                ">" => order > 0 ? BoxedTrue : BoxedFalse,
                ">=" => order >= 0 ? BoxedTrue : BoxedFalse,
                _ => throw new InvalidOperationException($"'{op}' is not defined for text.")
            };
        }
        if (op == "+" && (args[0] is string || args[1] is string))
            throw new InvalidOperationException("To join text with a number or boolean, convert it first, for example \"n = \" + text(3).");
        if (args is [bool first, bool second] && op is "==" or "!=")
            return (op == "==" ? first == second : first != second) ? BoxedTrue : BoxedFalse;
        if (fallback != null && (!Numeric(args[0]) || args.Length == 2 && !Numeric(args[1]))) return fallback(args);
        double x = Num(args[0]);
        if (op == "neg") return -x;
        double y = Num(args[1]);
        return op switch
        {
            "+" => x + y, "-" => x - y, "*" => x * y,
            "/" or "%" when y == 0 => throw new InvalidOperationException("Division by zero."),
            "/" => x / y, "%" => x % y, "^" => NumericMatching.Power(x, y),
            "==" => x == y ? BoxedTrue : BoxedFalse,
            "!=" => x != y ? BoxedTrue : BoxedFalse,
            ">" => x > y ? BoxedTrue : BoxedFalse,
            "<" => x < y ? BoxedTrue : BoxedFalse,
            ">=" => x >= y ? BoxedTrue : BoxedFalse,
            "<=" => x <= y ? BoxedTrue : BoxedFalse,
            _ => throw new InvalidOperationException()
        };
    };

    private static ImmutableHashSet<string> BuildDefaultBuiltinNames()
    {
        var ext = new Dictionary<string, object>(50, StringComparer.Ordinal);
        Func<object, object[], object> noop = static (_, _) => 0d;
        DataOps.Register(ext, noop);
        ParentMatching.Register(ext, noop);
        TreeAccess.Register(ext, noop);
        var builder = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        builder.UnionWith(StaticBuiltins.Keys);
        builder.UnionWith(DefaultOperators.Keys);
        builder.UnionWith(InstanceBuiltinNames);
        builder.UnionWith(ext.Keys);
        builder.UnionWith(Forms);
        builder.UnionWith(Catalog.CoreFunctions.Keys);
        return builder.ToImmutable();
    }

    private static Raw Fixed(string name, int n, Raw f) =>
        a => { Arity(name, a, n); return f(a); };

    private static Raw StaticCollection(string name, int n, Func<object[], object[], object> f) =>
        Fixed(name, n, a =>
        {
            object Apply(object[] items)
            {
                if (name == "reverse") ExpansionBudget.Reserve(items.Length);
                return f(items, a);
            }
            return a[0] is Tree t ? EachBranch(t, Apply) : Apply(a[0] as object[] ?? [a[0]]);
        });

    private object GetOperator(string op)
    {
        if (hostOperators != null) return hostOperators[op];
        dynamicOperators ??= new(Operators.Length + 1, StringComparer.Ordinal);
        if (dynamicOperators.TryGetValue(op, out var existing)) return existing;
        string canonical = op == "-u" ? "neg" : op;
        var built = MakeOperator(canonical, host.GetValueOrDefault(canonical == "neg" ? "-" : canonical) as Native);
        dynamicOperators[canonical] = built;
        if (canonical == "neg") dynamicOperators["-u"] = built;
        return built;
    }

    private bool TryOperator(string id, [NotNullWhen(true)] out object? value)
    {
        if (hostOperators != null) return hostOperators.TryGetValue(id, out value);
        if (DefaultOperators.ContainsKey(id))
        {
            value = GetOperator(id);
            return true;
        }
        value = null;
        return false;
    }

    private bool TryInstanceBuiltin(string id, [NotNullWhen(true)] out object? value)
    {
        if (instanceGlobals != null && instanceGlobals.TryGetValue(id, out value)) return true;
        value = id switch
        {
            "overload" => (Raw)Overload,
            "longest" => Fixed("longest", 3, a => LiftMode("longest", a)),
            "shortest" => Fixed("shortest", 3, a => LiftMode("shortest", a)),
            "cycle" => Fixed("cycle", 3, a => LiftMode("cycle", a)),
            "strict" => Fixed("strict", 3, a => LiftMode("strict", a)),
            "branches" => Fixed("branches", 2, a => EachBranch(TreeAccess.AsTree(a[0]), b => Invoke(a[1], [b]))),
            "map" => Fixed("map", 2, a => ApplyMap(a[0], a[1])),
            "filter" => Fixed("filter", 2, a => ApplyFilter(a[0], a[1])),
            "sort_by" => Fixed("sort_by", 2, a => ApplySortBy(a[0], a[1])),
            _ => null
        };
        if (value == null) return false;
        (instanceGlobals ??= new(8, StringComparer.Ordinal))[id] = value;
        return true;
    }

    // The extension sets used TryAdd after host registration. Keep that lookup
    // order without constructing dozens of unused callbacks for every solve.
    private Dictionary<string, object> Extensions
    {
        get
        {
            if (extensions != null) return extensions;
            extensions = new(50, StringComparer.Ordinal);
            sequences = DataOps.Register(extensions, Invoke);
            if (deferredSequenceCost > 0)
            {
                sequences.Charge(deferredSequenceCost);
                deferredSequenceCost = 0;
            }
            ParentMatching.Register(extensions, Invoke);
            TreeAccess.Register(extensions, Invoke);
            return extensions;
        }
    }

    /// <summary>The function that extends an operator to the types of the host.</summary>
    internal Native? HostOperator(string op) => host.GetValueOrDefault(op == "neg" ? "-" : op) as Native;

    internal bool TryGlobal(string id, [NotNullWhen(true)] out object? value) =>
        StaticBuiltins.TryGetValue(id, out value)
        || TryOperator(id, out value)
        || TryInstanceBuiltin(id, out value)
        || host.TryGetValue(id, out value)
        || Catalog.CoreFunctions.TryGetValue(id, out value)
        || Extensions.TryGetValue(id, out value);

    private static void Arity(string name, object[] args, int n)
    {
        if (args.Length != n) throw new InvalidOperationException($"{name} expects {n} arguments, received {args.Length}.");
    }

    private static string ValueKind(object v) => v switch
    {
        object[] => "List", Tree => "Tree", Native or Raw => "Function",
        bool => "Boolean", string => "Text", _ when Numeric(v) => "Number",
        _ => v.GetType().Name
    };

    private static bool Numeric(object v) => v is double or float or int or long;
    private static double Num(object v) => Numeric(v) ? Convert.ToDouble(v)
        : throw new InvalidOperationException($"Expected a number, received {ValueKind(v)}.");

    private static int Count(object value)
    {
        if (value is object[] { Length: 1 } list) value = list[0];
        double n = Num(value);
        if (n < 0 || n > int.MaxValue || n != Math.Truncate(n))
            throw new InvalidOperationException("Expected a nonnegative integer.");
        return (int)n;
    }

    private static Tree Materialize(object value) => value is Tree { IsFlat: true } tree ? tree : Shapes.ToTree(value);

    private static Tree EachBranch(Tree tree, Func<object[], object> f) =>
        tree.MapBranches((_, items) =>
        {
            var value = f(items);
            return value as object[] ?? [value];
        });

    // A wire with one text or one index carries it without a list, so neither means anything else here.
    private static object ApplyAt(object source, object index) =>
        Pick(source is string ? new object[] { source } : source, index is object[] { Length: 1 } one ? one[0] : index);

    private static object[] ApplyReverseItems(object[] items)
    {
        if (items.Length == 0) return [];
        var output = new object[items.Length];
        for (int i = 0; i < items.Length; i++) output[i] = items[items.Length - 1 - i];
        return output;
    }

    private static object ApplySumItems(object[] items)
    {
        double total = 0;
        for (int i = 0; i < items.Length; i++) total += Num(items[i]);
        return total;
    }

    private static object ApplyAverageItems(object[] items)
    {
        if (items.Length == 0) return items;
        double total = 0;
        for (int i = 0; i < items.Length; i++) total += Num(items[i]);
        return total / items.Length;
    }

    private static object[] ApplyTakeItems(object[] items, object countArg)
    {
        int count = Math.Min(items.Length, Count(countArg));
        ExpansionBudget.Reserve(count);
        return items[..count];
    }

    private static object[] ApplyChunkItems(object[] items, object sizeArg)
    {
        int size = Count(sizeArg);
        if (size == 0) throw new InvalidOperationException("Use a positive chunk size, at least 1.");
        ExpansionBudget.Reserve(items.Length + (items.Length + (long)size - 1) / size);
        return items.Chunk(size).Cast<object>().ToArray();
    }

    private object ApplyMap(object source, object fn)
    {
        object Apply(object[] items)
        {
            ExpansionBudget.Reserve(items.Length);
            if (items.Length == 0) return Array.Empty<object>();
            return Each.Call<object>(fn, items, Caller);
        }
        return source is Tree t ? EachBranch(t, Apply) : Apply(source as object[] ?? [source]);
    }

    private object ApplyFilter(object source, object fn)
    {
        object Apply(object[] items)
        {
            ExpansionBudget.Reserve(items.Length);
            if (items.Length == 0) return Array.Empty<object>();
            return Each.Keep(items, Each.Call(fn, items, Caller, static v => v is bool ok ? ok
                : throw new InvalidOperationException("filter expects a boolean predicate.")));
        }
        return source is Tree t ? EachBranch(t, Apply) : Apply(source as object[] ?? [source]);
    }

    private object ApplySortBy(object source, object key)
    {
        object Apply(object[] items)
        {
            ExpansionBudget.Reserve(items.Length);
            return SortBy(items, key);
        }
        return source is Tree t ? EachBranch(t, Apply) : Apply(source as object[] ?? [source]);
    }

    private object[] SortBy(object[] items, object key)
    {
        bool? text = null;
        var keys = Each.Call(key, items, Caller, k =>
        {
            bool isText = k is string;
            if ((!isText && !Numeric(k)) || (text ??= isText) != isText)
                throw new InvalidOperationException("sort_by keys must be all Number or all Text.");
            return isText ? k : Num(k);
        });
        // OrderBy retains input order for ties.
        var order = Enumerable.Range(0, items.Length);
        if (text == true) return order.OrderBy(i => (string)keys[i], StringComparer.Ordinal).Select(i => items[i]).ToArray();
        var numbers = Array.ConvertAll(keys, k => (double)k);
        return order.OrderBy(i => numbers[i]).Select(i => items[i]).ToArray();
    }

    private Func<object, object[], object>? caller;
    private Func<object, object[], object> Caller => caller ??= Invoke;

    private object Invoke(object fn, object[] args)
    {
        if (fn is Raw raw) return raw(args);
        if (fn is not Native native) throw new InvalidOperationException("Expected a function.");
        for (int i = 0; i < args.Length; i++)
            if (args[i] is object[] or Tree) return Lift(native, args);
        Tick();
        return native(args);
    }

    private IReadOnlyDictionary<string, object>? OperatorLookup =>
        (IReadOnlyDictionary<string, object>?)hostOperators ?? dynamicOperators;

    private object LiftMode(string mode, object[] args) =>
        args[2] is Native n && NumericMatching.TryLiftBinary(OperatorLookup, n, args[0], args[1], ref remaining, out var result, mode)
            ? result : Shapes.Lift(row => Invoke(args[2], row), [args[0], args[1]], mode);

    private object Lift(Native native, object[] args) =>
        NumericMatching.TryLift(OperatorLookup, native, args, ref remaining, out var result)
            ? result : Shapes.Lift(a => { Tick(); return native(a); }, args);

    internal string ArgumentType(object value) => value switch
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

    internal sealed class GuardedInput(object rawValue, Lazy<object> guard)
    {
        internal object RawValue => rawValue;
        internal Lazy<object> Guard => guard;
    }

    internal Lazy<object> Guard(InputSpec port, object value) => new(() =>
    {
        bool number = port.Type == "Number";
        // Build the diagnostic address only while unwinding a failed check.
        string? Check(object item, int level)
        {
            Tick();
            if (number && item is double) return null;
            if (level > 192) throw Located($"{port.Site.Location}: Input nested too deeply.");
            if (port.Type is not ("List" or "Tree"))
            {
                if (item is Tree tree)
                {
                    foreach (var branch in tree.Branches)
                        if (Check(branch.Value, level + 1) is string problem) return $"{{{branch.Key}}}{problem}";
                    return null;
                }
                if (item is object[] items)
                {
                    for (int i = 0; i < items.Length; i++)
                        if (Check(items[i], level + 1) is string problem) return $"[{i}]{problem}";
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

    internal sealed class Closure(Runtime runtime, Lambda lambda, Scope env)
    {
        internal Runtime Owner => runtime;
        internal Lambda Definition => lambda;
        internal Scope Env => env;
        private readonly NumericCallback? numeric = NumericCallback.Create(lambda, env);
        private Compiled? compiled;
        private int calls;

        /// <summary>Compiled code for this many calls, when it exists or is worth making.</summary>
        internal Compiled? Find(long count, Type a, Type? b, Type? wanted, bool always)
        {
            if (compiled is { } known && known.Fits(a, b, wanted)) return known;
            // A library that can change is copied for every evaluation, so its code would never be used again.
            if (lambda.Parameters.Length == 0 || runtime.host is not FrozenDictionary<string, object>) return null;
            // Short arithmetic already runs without the syntax tree, so compiling it pays off much later.
            if (numeric != null && !always && !LambdaProfile.Eager)
            {
                if (IsShort(count)) return null;
                count /= 8;
            }
            return compiled = LambdaProfile.Of(lambda).Find(this, count, a, b, wanted, always);
        }

        /// <summary>Plain arithmetic for so few items that binding the captured values would take longer.</summary>
        internal bool IsShort(long count) => numeric != null && count < 100 && !LambdaProfile.Eager;

        // Binding the captured values costs more than a single call saves.
        private object? TryCompiled(object a, object? b)
        {
            // Look for code after a few calls, and then only now and then while there is none.
            if (compiled == null && ++calls < 4) return null;
            if (compiled == null) calls = -28;
            if (Callback.Find(this, compiled == null ? 32 : 1, a.GetType(), b?.GetType()) is not { } code) return null;
            runtime.Tick();
            return code.TryCall(a, b, out var result) ? result : null;
        }

        internal object CallOne(object arg) => (numeric == null ? TryCompiled(arg, null) : null) ?? InterpretOne(arg);

        internal object InterpretOne(object arg)
        {
            if (numeric != null && arg is double x && runtime.remaining >= numeric.Cost &&
                runtime.depth < MaxDepth - 8 && RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                runtime.remaining -= numeric.Cost;
                return numeric.Invoke(x);
            }
            int paramCount = lambda.Parameters.Length;
            if (paramCount == 0 || (paramCount > 1 && lambda.Defaults[1] == null))
            {
                // A pair from zip or group_by fills (x, y) -> ... by itself.
                if (arg is object[] { Length: > 1 } items && items.Length <= paramCount
                    && (items.Length == paramCount || lambda.Defaults[items.Length] != null)) return Call(items);
                if (arg is object[] { Length: > 1 } other)
                    throw new InvalidOperationException($"Function {lambda.Signature} cannot take a list of {other.Length} items apart.");
                if (lambda.Defaults.LastOrDefault() == null) Arity("Function", [arg], paramCount);
                throw new InvalidOperationException($"Function expects {lambda.Signature}, received 1 arguments.");
            }
            if (lambda.Types[0] is string expected0)
            {
                string actual = runtime.ArgumentType(arg);
                if (SlgTypes.Score(actual, expected0) < 0)
                    throw new InvalidOperationException($"Parameter '{lambda.Parameters[0]}' expects {expected0}, received {actual}.");
            }
            var inner = env.SetItem(lambda.Parameters[0], arg);
            for (int i = 1; i < paramCount; i++)
            {
                var value = runtime.Eval(lambda.Defaults[i]!, inner);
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

        internal object Call(object[] args) =>
            args.Length is 1 or 2 && args[0] is not object[] && TryCompiled(args[0], args.ElementAtOrDefault(1)) is { } result ? result : Interpret(args);

        internal object Interpret(object[] args)
        {
            if (args.Length == 1) return InterpretOne(args[0]);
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

    internal sealed class OverloadSet(Runtime runtime, Closure[] cases)
    {
        internal Closure[] Cases => cases;

        /// <summary>The case for arguments of these types, when the types alone decide.</summary>
        internal Closure? Select(Type a, Type? b)
        {
            if (!Kind.IsExact(a) || b != null && !Kind.IsExact(b)) return null;
            var types = Array.ConvertAll(b == null ? [a] : new[] { a, b }, t => t == typeof(string) ? "Text"
                : runtime.ArgumentType(RuntimeHelpers.GetUninitializedObject(t)));
            var scores = Array.ConvertAll(cases, c => c.Definition.Match(types));
            int best = scores.Max();
            return best >= 0 && scores.Count(s => s == best) == 1 ? cases[Array.IndexOf(scores, best)] : null;
        }

        internal object Call(object[] args)
        {
            var types = Array.ConvertAll(args, runtime.ArgumentType);
            int best = -1;
            Closure? selected = null;
            bool ambiguous = false;
            foreach (var candidate in cases)
            {
                runtime.Tick();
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
        }
    }

    private object Overload(object[] functions)
    {
        if (functions.Length < 2) throw new InvalidOperationException("overload expects at least two lambdas.");
        var cases = Array.ConvertAll(functions, f => f is Raw { Target: Closure closure } ? closure :
            throw new InvalidOperationException("overload expects SLG lambdas. Wrap a built-in in a lambda."));
        return (Raw)new OverloadSet(this, cases).Call;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Tick()
    {
        if (--remaining < pollAt) Pause();
    }

    private void Pause()
    {
        if (remaining < 0) throw new LimitException("Evaluation budget exceeded.");
        Poll();
        pollAt = Math.Max(0, remaining - TicksBetweenPolls);
    }

    /// <summary>End the evaluation when the host asks for it.</summary>
    internal void Poll()
    {
        if (stop == null) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (now - polled < PollInterval) return;
        polled = now;
        if (stop()) throw new OperationCanceledException("Stopped before the result was complete.");
    }

    /// <summary>Count calls of compiled functions. Each is one tick, however long its body.</summary>
    /// <param name="steps">Simple steps in one call, for deciding what the solve cache keeps.</param>
    internal void Charge(long count, int steps = 0)
    {
        compiledSteps += count * steps;
        ChargeTicks((int)Math.Min(count, Limit));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ChargeTicks(int count)
    {
        remaining -= count;
        if (remaining < 0) throw new LimitException("Evaluation budget exceeded.");
    }

    private static bool Boolean(object value, string op) => value is bool flag ? flag :
        throw new InvalidOperationException($"{op} expects a boolean, received {ValueKind(value)}.");

    internal Scope Bind(Let binding, Scope env, bool program)
    {
        // An outer value or a built-in function of the same name keeps its meaning inside the function.
        if (binding.Recursive && !env.ContainsKey(binding.Id) && !TryGlobal(binding.Id, out _))
        {
            var self = env.SetItem(binding.Id, CacheValues.Absent);
            self.Complete(binding.Id, Eval(binding.Value, self));
            return self;
        }
        return env.SetItem(binding.Id, program && cache != null && plan != null && plan.Slots.TryGetValue(binding, out var slot)
            ? EvalCachedSlot(slot, binding.Value, env, localBlock: false) : Eval(binding.Value, env));
    }

    internal object EvalProgram(Expr expr, Scope env)
    {
        Tick();
        if (depth >= MaxDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw TooDeep();
        depth++;
        if (depth > maxDepth) maxDepth = depth;
        try
        {
            while (expr is Let binding)
            {
                if (env.ContainsKey(binding.Id)) throw Duplicate(binding);
                env = Bind(binding, env, program: true);
                expr = binding.Body;
            }
            if (expr is Outputs outputs) return EvaluateOutputs(outputs, env);
            if (cache != null && plan != null && plan.Slots.TryGetValue(expr, out var slot))
                return EvalCachedSlot(slot, expr, env, localBlock: false);
            return EvalNode(expr, env);
        }
        finally { depth--; }
    }

    private object EvalCachedSlot(CacheSlot slot, Expr expr, Scope env, bool localBlock)
    {
        LoopSite? site = null;
        bool sameInputs = false;
        if (localBlock)
        {
            loopSites ??= new();
            if (!loopSites.TryGetValue(slot.Index, out site))
                loopSites[slot.Index] = site = new LoopSite(slot.Dependencies.Length);
            // Bound structural probes even when successive items have equal
            // contents but different identities, or the result cannot be stored.
            if (site.Probes >= 4) return Eval(expr, env, localBlock: true);
            sameInputs = site.SameInputs(slot.Dependencies, env);
            if (!sameInputs) site.Probes++;
        }
        if (cache!.TryGet(slot.Index, slot.Dependencies, env, this,
            sameInputs ? site!.LastValue : null, out var cached, out int tickCost, out long expansionCost, out int depthCost, out int sequenceCost))
        {
            if (depth + depthCost > MaxDepth)
                throw TooDeep();
            maxDepth = Math.Max(maxDepth, depth + depthCost);
            ChargeTicks(tickCost);
            if (sequenceCost > 0)
            {
                if (sequences != null) sequences.Charge(sequenceCost);
                else if (sequenceCost > DataOps.Instance.Limit - deferredSequenceCost)
                    throw new LimitException("Sequence budget exceeded.");
                else deferredSequenceCost += sequenceCost;
            }
            if (expansionCost > 0) ExpansionBudget.Reserve(expansionCost);
            if (site != null) site.LastValue = cached;
            return cached;
        }

        if (sameInputs) site!.Probes++; // uncacheable result
        int savedMaxDepth = maxDepth;
        maxDepth = depth;
        int beforeTicks = remaining;
        long beforeSteps = compiledSteps;
        long beforeExpansion = ExpansionBudget.Remaining;
        int beforeSequence = SequenceRemaining;
        try
        {
            var result = Eval(expr, env, localBlock);
            int usedDepth = Math.Max(0, maxDepth - depth);
            int usedTicks = Math.Max(1, beforeTicks - remaining);
            cache.Store(slot.Index, slot.Dependencies, env, this, result, localBlock, usedTicks, (compiledSteps - beforeSteps) / StepsPerTick, usedDepth, beforeExpansion - ExpansionBudget.Remaining, beforeSequence - SequenceRemaining);
            if (site != null) site.LastValue = result;
            return result;
        }
        finally
        {
            if (savedMaxDepth > maxDepth) maxDepth = savedMaxDepth;
        }
    }

    // Scripts can recurse until the stack runs out. The methods between one expression and the next
    // therefore keep small frames and leave everything else to methods that return before going deeper.
    private object EvaluateCall(Call call, Scope env)
    {
        try
        {
            // Keep user-defined functions with these names valid in old scripts.
            if (call.Target is Name op && (!op.IsIdentifier || !env.ContainsKey(op.Id)))
                switch (call.Operation)
                {
                    case Operation.Binary: return Operate(call, op.Id, Eval(call.Args[0], env), Eval(call.Args[1], env));
                    case Operation.Unary: return Operate(op.Id, Eval(call.Args[0], env));
                    case Operation.Logic: return Decide(call, op.Id, env);
                    case Operation.Try: return Attempt(call, env);
                    case Operation.Callback:
                        Tick();
                        return ApplyCallback(op.Id, Eval(call.Args[0], env), ResolveCallable(call.Args[1], env));
                    case Operation.At:
                        Tick();
                        return ApplyAt(Eval(call.Args[0], env), Eval(call.Args[1], env));
                    case Operation.Form: return EvaluateForm(op.Id, call.Args, env);
                }
            return CallFunction(call, env);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException
            && call.Site is { Line: > 0 } && !ex.Data.Contains(typeof(Runtime)))
        {
            throw Describe(ex, call, env);
        }
    }

    private object CallFunction(Call call, Scope env)
    {
        if (call.IsCache && call.Target is Lambda cacheLambda)
            return cache != null && plan != null && plan.Slots.TryGetValue(call, out var slot)
                ? EvalCachedSlot(slot, cacheLambda.Body, env, localBlock: true) : Eval(cacheLambda.Body, env, localBlock: true);
        var fn = ResolveCallable(call.Target, env);
        bool builtinRaw = fn is Raw && call.Target is Name opName && !(env.TryGetValue(opName.Id, out var own) && own is Delegate);
        if (call.Args.Length == 1 && fn is Raw { Target: Closure singleClosure })
            return singleClosure.CallOne(builtinRaw && call.IsCallback(0) ? ResolveCallable(call.Args[0], env) : Eval(call.Args[0], env));

        var args = call.Args.Length == 0 ? Array.Empty<object>() : new object[call.Args.Length];
        for (int i = 0; i < args.Length; i++)
            args[i] = builtinRaw && call.IsCallback(i)
                ? ResolveCallable(call.Args[i], env) : Eval(call.Args[i], env);
        return Invoke(fn, args);
    }

    private static InvalidOperationException Describe(Exception ex, Call call, Scope env)
    {
        // Keep the innermost location when a map or other higher-order function calls a lambda.
        var name = call.Site!;
        string reason = ex.Message;
        if (name.Id is "==" or "!=" && call.Args[0] is Call { Target: Name { Id: "==" or "!=" } })
            reason += " Compare in two steps, e.g. a == b and b == c.";
        else if ((reason.StartsWith("Expected", StringComparison.Ordinal) || reason.Contains("Number", StringComparison.Ordinal)) && call.Args.Select(Axis).FirstOrDefault(axis => axis != null) is string axis)
            reason += $" Here {axis} is the world {axis.ToUpperInvariant()} axis. To use it as a number, define {axis} or declare it with in {{ {axis}: Number }}.";
        string message = call.Operation == Operation.Form ? $"{name.Location}: {reason}"
            : call.Operation == Operation.Binary || name.Id == "-" ? $"{reason} {name.Location}: '{name.Id}'"
            : $"{name.Location}: {name.Id}: {reason}";
        return Located(message + (call.IsPipe ? " (pipe supplies the first argument)" : ""), ex);

        // People from shaders and mathematics expect x to be a number.
        string? Axis(Expr expr) => expr switch
        {
            Name { Id: "x" or "y" or "z" } axis when !env.ContainsKey(axis.Id) => axis.Id,
            Call { Operation: Operation.Binary or Operation.Unary } inner => inner.Args.Select(Axis).FirstOrDefault(axis => axis != null),
            _ => null
        };
    }

    // Scalar operators avoid an argument array and a delegate.
    private object Operate(Call call, string id, object left, object right)
    {
        if (left is double x && right is double y)
        {
            ChargeTicks(2);
            return id switch
            {
                "+" => x + y, "-" => x - y, "*" => x * y,
                "/" or "%" when y == 0 => throw new InvalidOperationException("Division by zero."),
                "/" => x / y, "%" => x % y, "^" => NumericMatching.Power(x, y),
                "==" => x == y ? BoxedTrue : BoxedFalse,
                "!=" => x != y ? BoxedTrue : BoxedFalse,
                ">" => x > y ? BoxedTrue : BoxedFalse,
                "<" => x < y ? BoxedTrue : BoxedFalse,
                ">=" => x >= y ? BoxedTrue : BoxedFalse,
                "<=" => x <= y ? BoxedTrue : BoxedFalse,
                _ => throw new InvalidOperationException()
            };
        }
        if (left is string ls && right is string rs)
        {
            ChargeTicks(2);
            int order = string.CompareOrdinal(ls, rs);
            return id switch
            {
                "+" => ls + rs,
                "==" => order == 0 ? BoxedTrue : BoxedFalse,
                "!=" => order != 0 ? BoxedTrue : BoxedFalse,
                "<" => order < 0 ? BoxedTrue : BoxedFalse,
                "<=" => order <= 0 ? BoxedTrue : BoxedFalse,
                ">" => order > 0 ? BoxedTrue : BoxedFalse,
                ">=" => order >= 0 ? BoxedTrue : BoxedFalse,
                _ => throw new InvalidOperationException($"'{id}' is not defined for text.")
            };
        }
        if (left is bool lb && right is bool rb && id is "==" or "!=")
        {
            ChargeTicks(2);
            return (id == "==" ? lb == rb : lb != rb) ? BoxedTrue : BoxedFalse;
        }
        Tick();
        var scalarOperator = (Native)GetOperator(id);
        if ((left is object[] or Tree || right is object[] or Tree) && NumericMatching.TryParseOp(id, out var numericOp))
            return NumericMatching.LiftBinary(numericOp, left, right, scalarOperator, ref remaining);
        return Invoke(scalarOperator, [left, right]);
    }

    private object Operate(string id, object arg)
    {
        switch (id)
        {
            case "-u":
                if (arg is double x) { ChargeTicks(2); return -x; }
                Tick();
                var neg = (Native)GetOperator("-u");
                return arg is object[] or Tree ? NumericMatching.LiftUnary(NumericOp.Neg, arg, neg, ref remaining)
                    : Invoke(neg, [arg]);
            case "not":
                if (arg is bool flag) { ChargeTicks(2); return !flag ? BoxedTrue : BoxedFalse; }
                Tick();
                return Invoke(StaticBuiltins["not"], [arg]);
        }
        Tick();
        Func<object[], object> apply = id switch
        {
            "len" => static b => (double)b.Length,
            "sum" => ApplySumItems,
            "average" => ApplyAverageItems,
            _ => static b => { ExpansionBudget.Reserve(b.Length); return ApplyReverseItems(b); }
        };
        return arg is Tree t ? EachBranch(t, apply) : apply(arg as object[] ?? [arg]);
    }

    private object ApplyCallback(string id, object source, object fn) =>
        id == "map" ? ApplyMap(source, fn) : id == "filter" ? ApplyFilter(source, fn) : ApplySortBy(source, fn);

    // Evaluates only the branch or the operand that decides.
    private object Decide(Call call, string id, Scope env)
    {
        if (id == "if") return Choose(call, env, out var value) is Expr branch ? Eval(branch, env) : value!;
        Arity(id, call.Args, 2);
        var first = Eval(call.Args[0], env);
        bool list = first is object[] or Tree;
        if (!list && Boolean(first, id) == (id == "or")) return first;
        var second = Eval(call.Args[1], env);
        if (list || second is object[] or Tree) return Lift(id == "and" ? Both : Either, [first, second]);
        return Boolean(second, id) ? BoxedTrue : BoxedFalse;
    }

    /// <summary>The branch of an if to evaluate next, or its value when a list of conditions needed both branches.</summary>
    private Expr? Choose(Call call, Scope env, out object? value)
    {
        Arity("if", call.Args, 3);
        value = null;
        var test = Eval(call.Args[0], env);
        if (test is not (object[] or Tree)) return call.Args[Boolean(test, "if") ? 1 : 2];
        value = Lift(Choose, [test, Eval(call.Args[1], env), Eval(call.Args[2], env)]);
        return null;
    }

    private object Attempt(Call call, Scope env)
    {
        Arity("try", call.Args, 2);
        try { return Eval(call.Args[0], env); }
        catch (Exception error) when (!LimitException.Caused(error)) { }
        return Eval(call.Args[1], env);
    }

    // Data never hides a function. A socket named offset can supply the distance
    // in offset(profile, offset). Callable locals take precedence over built-ins.
    private object ResolveCallable(Expr expr, Scope env)
    {
        if (expr is not Name name) return Eval(expr, env);
        if (env.TryGetValue(name.Id, out var fn) && fn is Delegate || TryGlobal(name.Id, out fn) && fn is Delegate)
        {
            Tick();
            return fn;
        }
        return Eval(expr, env);
    }

    private static InvalidOperationException Located(string message, Exception? cause = null)
    {
        var error = new InvalidOperationException(message, cause);
        if (cause?.Data.Contains(typeof(ParentMatching)) == true) error.Data[typeof(ParentMatching)] = true;
        error.Data[typeof(Runtime)] = true;
        return error;
    }

    private InvalidOperationException Unknown(Name name, Scope env) =>
        Located(UnknownMessage(name, Names.Concat(env.Keys)));

    internal static string BareConditional(Name name) =>
        $"{name.Location}: '{name.Id}' cannot be passed as a value. Use a lambda such as " +
        (name.Id == "if" ? "flag -> if(flag, 1, 0)." : $"(a, b) -> a {name.Id} b.");

    internal static string UnknownMessage(Name name, IEnumerable<string> available)
    {
        if (name.Id is "if" or "and" or "or") return BareConditional(name);
        string prefix = name.Line == 0 ? "" : name.Location + ": ";
        if (Foreign.Name(name.Id, available) is string foreign) return prefix + foreign;
        bool member = name.Id.StartsWith('.');
        var candidates = available
            .Where(k => k.StartsWith('.') == member && k.Length > 0 &&
                (member ? k.Length > 1 && char.IsAsciiLetter(k[1]) : char.IsAsciiLetter(k[0]) || k[0] == '_'))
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

    private Dictionary<string, object> EvaluateOutputs(Outputs outputs, Scope env)
    {
        var results = new Dictionary<string, object>(outputs.Labels.Length, StringComparer.Ordinal);
        for (int i = 0; i < outputs.Labels.Length; i++)
        {
            var label = outputs.Labels[i];
            var valueExpr = outputs.Values[i];
            try
            {
                var value = cache != null && plan != null && plan.Slots.TryGetValue(valueExpr, out var slot)
                    ? EvalCachedSlot(slot, valueExpr, env, localBlock: false)
                    : Eval(valueExpr, env);
                results.Add(label, value);
            }
            catch (Exception e) when (e is not OperationCanceledException) { throw new InvalidOperationException($"Output '{label}': {e.Message}", e); }
        }
        return results;
    }

    public object Eval(Expr expr, Scope env, bool localBlock = false)
    {
        Tick();
        // A higher-order callback can traverse many native/managed frames
        // per expression. The host thread may have only a 1 MB stack.
        if (depth >= MaxDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw TooDeep();
        depth++;
        if (depth > maxDepth) maxDepth = depth;
        try
        {
            while (true)
            {
                if (expr is Let binding)
                {
                    if (!localBlock && env.ContainsKey(binding.Id)) throw Duplicate(binding);
                    env = Bind(binding, env, program: false);
                    expr = binding.Body;
                }
                // The chosen branch continues here, so a recursion grows by its call alone.
                else if (expr is Call { Operation: Operation.Logic, Target: Name { Id: "if" } } test && !env.ContainsKey("if"))
                {
                    if (Branch(test, env, out var value) is not Expr branch) return value!;
                    Tick();
                    expr = branch;
                    localBlock = false;
                }
                else return expr is Call call ? EvaluateCall(call, env) : EvalNode(expr, env);
            }
        }
        finally { depth--; }
    }

    private static InvalidOperationException Duplicate(Let binding) => new($"Duplicate name '{binding.Id}'.");

    private Expr? Branch(Call call, Scope env, out object? value)
    {
        try { return Choose(call, env, out value); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException
            && call.Site is { Line: > 0 } && !ex.Data.Contains(typeof(Runtime)))
        {
            throw Describe(ex, call, env);
        }
    }

    private object EvalNode(Expr expr, Scope env) => expr switch
    {
        Text t => t.Value,
        Number n => ValueOf(n),
        Name n => env.TryGetValue(n.Id, out var local) ?
            local is MissingInput missing
                ? throw Located($"{n.Location}: Missing input: {missing.Id}. Connect data or reapply after changing lib.")
                : local is InvalidInput invalid ? throw Located($"{n.Location}: {invalid.Message}")
                : local is GuardedInput guarded ? guarded.Guard.Value : local :
            TryGlobal(n.Id, out var global) ? global :
            throw Unknown(n, env),
        Outputs outputs => EvaluateOutputs(outputs, env),
        Items items => items.Spreads ? EvalSpread(items.Values, env) : EvalItems(items.Values, env),
        Call call => EvaluateCall(call, env),
        Lambda lambda => (Raw)new Closure(this, lambda, env).Call,
        OpExpr operation => operation.Op.Callable,
        _ => throw new InvalidOperationException("Unknown expression.")
    };

    internal double ValueOf(Number n) => n.Unit.Length == 0 ? n.Value : n.Value * Number.Scale(n.Unit, meter)!.Value;

    /// <summary>The value of a name around a lambda, or null when there is none to compile with.</summary>
    internal static object? Captured(Scope env, string name) => !env.TryGetValue(name, out var value) || value is MissingInput or InvalidInput
        ? null : value is GuardedInput guarded ? guarded.Guard.Value : value;

    private object[] EvalItems(Expr[] values, Scope env)
    {
        if (values.Length == 0) return Array.Empty<object>();
        var result = new object[values.Length];
        for (int i = 0; i < values.Length; i++) result[i] = Eval(values[i], env);
        return result;
    }

    // Immutable lexical scope optimized for small lambda blocks (linked frames)
    // while collapsing deeper chains into a flat Ordinal dictionary for O(1) lookup.
    internal sealed class Scope : IReadOnlyDictionary<string, object>
    {
        private const int MaxChain = 12;
        internal static readonly Scope Empty = new();

        private readonly Scope? parent;
        private readonly string? key;
        private object? value;
        private readonly Dictionary<string, object>? map;
        private readonly int chainLength;

        private Scope() { }
        private Scope(Dictionary<string, object> map) => this.map = map;
        private Scope(Scope parent, string key, object value, int chainLength)
        {
            this.parent = parent;
            this.key = key;
            this.value = value;
            this.chainLength = chainLength;
        }

        internal static Scope FromDictionary(Dictionary<string, object> map) =>
            map.Count == 0 ? Empty : new(map);

        internal Scope SetItem(string name, object val)
        {
            if (chainLength < MaxChain) return new Scope(this, name, val, chainLength + 1);
            var collapsed = Materialize();
            collapsed[name] = val;
            return new Scope(collapsed);
        }

        /// <summary>Sets the value of the name that was added last. A function needs its own name in its scope.</summary>
        internal void Complete(string name, object val)
        {
            if (key != null) value = val;
            else map![name] = val;
        }

        private Dictionary<string, object> Materialize()
        {
            var frames = new List<(string Key, object Value)>(chainLength);
            Dictionary<string, object>? baseMap = null;
            for (var node = this; node != null; node = node.parent)
            {
                if (node.key != null) frames.Add((node.key, node.value!));
                else if (node.map != null) { baseMap = node.map; break; }
            }
            var dict = baseMap != null
                ? new Dictionary<string, object>(baseMap, StringComparer.Ordinal)
                : new Dictionary<string, object>(frames.Count + 1, StringComparer.Ordinal);
            for (int i = frames.Count - 1; i >= 0; i--)
                dict[frames[i].Key] = frames[i].Value;
            return dict;
        }

        public bool TryGetValue(string name, [MaybeNullWhen(false)] out object val)
        {
            for (var node = this; node != null; node = node.parent)
            {
                if (node.key != null)
                {
                    if (ReferenceEquals(node.key, name) || string.Equals(node.key, name, StringComparison.Ordinal))
                    {
                        val = node.value!;
                        return true;
                    }
                }
                else if (node.map != null)
                {
                    return node.map.TryGetValue(name, out val);
                }
            }
            val = default!;
            return false;
        }

        public bool ContainsKey(string name) => TryGetValue(name, out _);
        public object this[string name] => TryGetValue(name, out var val) ? val : throw new KeyNotFoundException(name);
        public IEnumerable<string> Keys => Materialize().Keys;
        public IEnumerable<object> Values => Materialize().Values;
        public int Count => Materialize().Count;
        public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => Materialize().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
