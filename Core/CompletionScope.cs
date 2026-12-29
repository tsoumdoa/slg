namespace Slg;

public static partial class Editing
{
    /// <summary>A parsed editor snapshot. Invalid modules still report through draft validation.</summary>
    public sealed class ModuleInfo
    {
        internal Expr? Program { get; }
        internal CompletionScope Exports { get; } = new();

        public ModuleInfo(string source)
        {
            try { Program = Parser.ParseModule(source); }
            catch (FormatException) { return; }
            for (var node = Program; node is Let binding; node = binding.Body)
                Exports.Bind(binding.Id, binding.Value);
            foreach (var key in Exports.Symbols.Keys.Where(k => k.StartsWith('_')).ToArray())
                Exports.Symbols.Remove(key);
            // Probe once per editor, under the same bounded abstract interpreter
            // used for hover. No user function or geometry is executed here.
            var returns = new Dictionary<Lambda, string>(ReferenceEqualityComparer.Instance);
            new TypeProbe(null, probing: true, declaredReturn: (fn, type) => returns[fn] = type).Analyze(Program);
            Exports.Returns = returns;
        }
    }

    public sealed class CompletionScope
    {
        internal Dictionary<string, Lambda[]> Symbols { get; }
        internal IReadOnlyDictionary<Lambda, string>? Returns { get; set; }
        internal CompletionScope(ModuleInfo? module = null)
        {
            Symbols = module == null ? new(StringComparer.Ordinal) : new(module.Exports.Symbols, StringComparer.Ordinal);
            Returns = module?.Exports.Returns;
        }

        internal void Bind(string name, Expr? value)
        {
            Lambda[] Resolve(Expr? expr) => expr switch
            {
                Lambda lambda => [lambda],
                Name id when Symbols.TryGetValue(id.Id, out var alias) => alias,
                _ => []
            };
            if (value is Call { Target: Name { Id: "overload" } } group)
            {
                // Runtime overloads accept individual lambdas only. Never expand
                // nested overload aliases into an exponentially growing list.
                var cases = new Lambda[group.Args.Length];
                for (int i = 0; i < cases.Length; i++)
                {
                    if (Resolve(group.Args[i]) is not [var lambda]) { Symbols[name] = []; return; }
                    cases[i] = lambda;
                }
                Symbols[name] = cases;
            }
            else Symbols[name] = Resolve(value);
        }

        public bool IsCustom(string name) => Symbols.TryGetValue(name, out var choices)
            && (choices.Length != 0 || name is not ("offset" or "plane" or "mesh"));
        public bool IsCallback(string op, int index) => index >= 0 && (Symbols.TryGetValue(op, out var choices)
            ? choices.Any(f => index < f.Types.Length && f.Types[index] == "Function")
            : op == "overload" || Call.IsCallback(op, index));
    }

    // Follow the path to the synthetic caret. Only bindings enclosing that
    // path are visible, including all parameters of a multi-argument lambda.
    private static CompletionScope ScopeAt(string code, ModuleInfo? module)
    {
        if (!code.Contains('=') && !code.Contains("->") && !code.AsSpan().TrimStart().StartsWith("in"))
            return module?.Exports ?? EmptyScope;
        var scope = new CompletionScope(module);
        if (ProbeExpression(code) is not Expr root) return scope;
        var bindings = new List<(string Name, Expr? Value)>();
        bool Find(Expr expr)
        {
            while (expr is Let let)
            {
                if (Find(let.Value)) return true;
                bindings.Add((let.Id, let.Value));
                expr = let.Body;
            }
            switch (expr)
            {
                case Name n: return n.Id is TypeProbe.Cursor or "." + TypeProbe.Cursor;
                case InputBlock input:
                    foreach (var port in input.Ports) bindings.Add((port.Id, null));
                    return Find(input.Body);
                case Lambda lambda:
                    int saved = bindings.Count;
                    for (int i = 0; i < lambda.Parameters.Length; i++)
                    {
                        if (lambda.Defaults[i] is Expr fallback && Find(fallback)) return true;
                        bindings.Add((lambda.Parameters[i], null));
                    }
                    if (Find(lambda.Body)) return true;
                    bindings.RemoveRange(saved, bindings.Count - saved);
                    return false;
                case Call call: return Find(call.Target) || Array.Exists(call.Args, Find);
                case Items items: return Array.Exists(items.Values, Find);
                case Outputs outputs: return Array.Exists(outputs.Values, Find);
                default: return false;
            }
        }
        if (Find(root))
            foreach (var (name, value) in bindings) scope.Bind(name, value);
        return scope;
    }

    private static readonly CompletionScope EmptyScope = new();
}
