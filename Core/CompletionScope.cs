using System.Collections.Immutable;

namespace Slg;

public static partial class Editing
{
    /// <summary>A parsed editor snapshot. Invalid modules still report through draft validation.</summary>
    public sealed class ModuleInfo
    {
        internal string Source { get; }
        internal Expr? Program { get; }
        internal CompletionScope Exports { get; } = new();
        internal ImmutableDictionary<string, TypeProbe.Hint>? Env { get; private set; }

        public ModuleInfo(string source)
        {
            Source = source;
            try { Program = Parser.ParseModule(source); }
            catch (FormatException) { return; }
            Initialize(Program);
        }

        internal ModuleInfo(string source, Expr program)
        {
            Source = source;
            Program = program;
            Initialize(program);
        }

        private void Initialize(Expr program)
        {
            for (var node = program; node is Let binding; node = binding.Body)
                Exports.Bind(binding.Id, binding.Value);
            foreach (var key in Exports.Symbols.Keys.Where(k => k[0] is '_' or '$').ToArray())
                Exports.Symbols.Remove(key);
            // Probe once per module snapshot, under the same bounded abstract
            // interpreter used for hover. No user function or geometry runs here.
            var returns = new Dictionary<Lambda, string>(ReferenceEqualityComparer.Instance);
            Env = TypeProbe.AnalyzeModule(program, returns);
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
            && (choices.Length != 0 || !IsFunction(name));
        public bool IsCallback(string op, int index) => index >= 0 && (Symbols.TryGetValue(op, out var choices)
            ? choices.Any(f => index < f.Types.Length && f.Types[index] == "Function")
            : op == "overload" || Call.IsCallback(op, index));
    }

    private static bool MayHaveLocalBindings(ReadOnlySpan<char> code)
    {
        var trimmed = code.TrimStart();
        if (trimmed.StartsWith("in", StringComparison.Ordinal) &&
            trimmed.Length > 2 && !IsWordChar(trimmed[2]) &&
            trimmed[2..].TrimStart().StartsWith("{", StringComparison.Ordinal))
            return true;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '-' && i + 1 < code.Length && code[i + 1] == '>') return true;
            if (c == '=')
            {
                bool prevOp = i > 0 && code[i - 1] is '=' or '!' or '<' or '>';
                bool nextEq = i + 1 < code.Length && code[i + 1] == '=';
                if (!prevOp && !nextEq) return true;
            }
        }
        return false;
    }

    // Follow the path to the synthetic caret. Only bindings enclosing that
    // path are visible, including all parameters of a multi-argument lambda.
    private static CompletionScope ScopeAt(string code, ModuleInfo? module)
    {
        if (!MayHaveLocalBindings(code.AsSpan()))
            return module?.Exports ?? EmptyScope;
        return ScopeAt(ProbeExpression(code), module);
    }

    private static CompletionScope ScopeAt(Expr? root, ModuleInfo? module)
    {
        var scope = new CompletionScope(module);
        if (root is null) return scope;
        var bindings = new List<(string Name, Expr? Value)>();
        bool Find(Expr expr)
        {
            while (expr is Let let)
            {
                // A function can call itself.
                if (let.Value is Lambda) bindings.Add((let.Id, let.Value));
                if (Find(let.Value)) return true;
                if (let.Value is not Lambda) bindings.Add((let.Id, let.Value));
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
            foreach (var (name, value) in bindings)
                if (!name.StartsWith('$')) scope.Bind(name, value);
        return scope;
    }

    private static readonly CompletionScope EmptyScope = new();
}
