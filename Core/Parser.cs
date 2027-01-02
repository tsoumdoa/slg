namespace Slg;

public sealed partial class Parser
{
    internal readonly record struct Token(string Text, int Line, int Column, int Position = 0, TokenKind Kind = TokenKind.Symbol)
    {
        internal int End => Position + Text.Length;
        internal bool IsValue => Kind is TokenKind.Number or TokenKind.Text or TokenKind.Color or TokenKind.TextEnd
            || Kind == TokenKind.Name && Text is not ("and" or "or" or "not") || Text is ")" or "]" or "}";
    }

    private readonly List<Token> tokens = [];
    private readonly bool module;
    // For every opening bracket the index of its closing one, or 0.
    private readonly int[] closing;
    private readonly bool placeholders;
    private int index;
    private int depth;
    private Token Current => tokens[index];

    private Parser(string source, bool module = false)
    {
        this.module = module;
        ArgumentNullException.ThrowIfNull(source);
        int line = 1, start = 0;
        var lexer = new Lexer(source);
        while (lexer.Next())
        {
            int at = lexer.Start;
            if (lexer.Kind is TokenKind.Space or TokenKind.Comment) continue;
            if (lexer.Kind == TokenKind.NewLine)
            {
                line++;
                start = at + lexer.Length;
                continue;
            }
            var text = source.AsSpan(at, lexer.Length);
            if ((lexer.Kind == TokenKind.Unknown || text is "=" or "*") && Foreign.Symbol(source.AsSpan(at)) is string help)
                throw Error(new("", line, at - start + 1), help);
            tokens.Add(new(Symbol(text) ?? text.ToString(), line, at - start + 1, at, lexer.Kind));
            if (tokens.Count > 16384)
                throw Error(tokens[^1], "Too many tokens");
        }
        tokens.Add(new("", line, source.Length - start + 1, source.Length));
        closing = Pair();
        placeholders = tokens.Exists(token => token.Text == "_");
    }

    // Symbols are compared and copied often, so they share their text.
    private static readonly string[] Symbols = "( ) [ ] { } , ; : . .. = + - * / % ^ < > <= >= == != -> |>".Split(' ');
    private static string? Symbol(ReadOnlySpan<char> text)
    {
        if (text.Length > 2 || char.IsAsciiLetterOrDigit(text[0])) return null;
        foreach (string symbol in Symbols)
            if (text.SequenceEqual(symbol)) return symbol;
        return null;
    }

    private int[] Pair()
    {
        int[] pairs = new int[tokens.Count];
        var open = new Stack<int>();
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind is not (TokenKind.Symbol or >= TokenKind.TextStart)) continue;
            if ((token.Text is ")" or "]" or "}" || token.Kind is TokenKind.TextMiddle or TokenKind.TextEnd) && open.TryPop(out int start))
                pairs[start] = i;
            if (token.Text is "(" or "[" or "{" || token.Kind is TokenKind.TextStart or TokenKind.TextMiddle) open.Push(i);
        }
        return pairs;
    }

    private static Exception Error(Token token, string message) =>
        new FormatException($"Line {token.Line}, column {token.Column}: {message}.");

    private Name Located(Token token, string? id = null) =>
        new(id ?? token.Text) { Line = token.Line, Column = token.Column, InModule = module };

    private static bool Identifier(string text) =>
        text.Length > 0 && (char.IsAsciiLetter(text[0]) || text[0] == '_');

    private bool Take(string text)
    {
        if (Current.Text != text) return false;
        index++;
        return true;
    }

    private void Expect(string text)
    {
        if (!Take(text)) throw Error(Current, $"Expected '{text}'");
    }

    private string ReadName()
    {
        if (!Identifier(Current.Text)) throw Error(Current, "Expected a name");
        return tokens[index++].Text;
    }

    public static Expr Parse(string source) => new Parser(source).Program();

    private int resultStart;
    internal static (Expr Program, List<Token> Tokens, int ResultStart) ParseForPorts(string source)
    {
        var parser = new Parser(source);
        var program = parser.Program();
        return (program, parser.tokens, parser.resultStart);
    }

    // Only closers inserted by the editor may stand in for a missing result.
    private int syntheticStart = int.MaxValue;
    internal static Expr ParseProbe(string source, int syntheticStart) =>
        new Parser(source) { syntheticStart = syntheticStart }.Program();

    // Keep editor-only declaration locations outside the syntax records.
    private Dictionary<Expr, Name[]>? declarations;
    internal static Expr ParseForHints(string source, Dictionary<Expr, Name[]> sites) =>
        new Parser(source) { declarations = sites }.Program();

    internal static Expr ParseModule(string source) => new Parser(source, module: true).Program();

    private Expr Program()
    {
        var defined = new HashSet<string>(StringComparer.Ordinal);
        var ports = new List<InputSpec>();
        if (!module && Current.Text == "in" && tokens[index + 1].Text == "{")
        {
            index += 2;
            var previous = new HashSet<string>(StringComparer.Ordinal);
            do
            {
                var site = Current;
                var name = ReadName();
                if (name is "lib" or "true" or "false" or "and" or "or" or "not")
                    throw Error(site, $"Reserved input name '{name}'");
                if (!defined.Add(name)) throw Error(site, $"Duplicate input '{name}'");
                plain |= name == "_";
                string? type = null, from = null;
                if (Take(":"))
                {
                    var at = Current;
                    type = SlgTypes.Canonical(ReadName());
                    if (!SlgTypes.Names.Contains(type)) throw Error(at, $"Unknown input type '{type}'. Try Number, Curve or Geometry");
                }
                var start = Current;
                int end = start.Position;
                if (Take("from"))
                {
                    var old = Current;
                    from = ReadName();
                    if (old.Line != start.Line || !previous.Add(from) || from == name || from == "lib")
                        throw Error(old, $"Invalid or repeated rename from '{from}'");
                    end = old.Position + from.Length;
                }
                Expr? value = null;
                if (Take("="))
                {
                    if (Current.Text is "" or "," or "}") throw Error(Current, $"Expected a value for '{name}', e.g. in {{ width: Number = 3000 }}");
                    value = Expression();
                    if (syntheticStart == int.MaxValue) CheckConstant(value, site);
                }
                ports.Add(new InputSpec(Located(site), type, from) { Start = start.Position, End = end, Default = value });
            } while (Take(",") && Current.Text != "}");
            Expect("}");
            if (previous.Count != 0)
                foreach (var port in ports)
                    if (port.From == null && previous.Contains(port.Id))
                        throw new FormatException($"{port.Site.Location}: Input '{port.Id}' is being renamed. Give it a different source with 'from' or remove it.");
            if (!Take(";") && Current.Line == tokens[index - 1].Line && Current.Text != "")
                throw Error(Current, "Start the expression after in { ... } on a new line");
        }
        var bindings = ReadBindings(defined);
        resultStart = index;
        Expr result;
        if (module)
        {
            if (Current.Text != "") throw Error(Current, "Only bindings are allowed in lib. Use name = expression");
            result = new Number(0);
        }
        else if (Current.Text == "" && syntheticStart != int.MaxValue)
            result = new Number(0);
        else
        {
            if (Current.Text == "") throw Error(Current, "Expected a result expression or out { name: value }");
            result = Current.Text == "out" && tokens[index + 1].Text == "{"
                ? ReadOutputs() : ReadResult(defined.Contains("out"));
            Take(";");
            if (Current.Text != "") throw Error(Current, $"Unexpected token '{Current.Text}'");
        }
        CheckOpenRange();
        CheckItem();
        result = Bind(bindings, result);

        // Flat chains of calls, pipes or operators can build deep trees without
        // ever hitting the recursive descent limit. Bound those before evaluation.
        var pending = new Stack<(Expr Node, int Depth)>();
        pending.Push((result, 1));
        while (pending.TryPop(out var item))
        {
            var (node, level) = item;
            if (level > 192) throw Error(Current, "Expression tree too deep");
            switch (node)
            {
                case Let let:
                    // Program bindings are a sequence. The evaluator advances
                    // through Body in a loop and only recurses into each Value.
                    pending.Push((let.Body, level));
                    pending.Push((let.Value, level + 1));
                    break;
                case Lambda lambda:
                    pending.Push((lambda.Body, level + 1));
                    foreach (var value in lambda.Defaults)
                        if (value != null) pending.Push((value, level + 1));
                    break;
                case Call call:
                    pending.Push((call.Target, level + 1));
                    foreach (var arg in call.Args) pending.Push((arg, level + 1));
                    break;
                case Outputs outputs:
                    foreach (var value in outputs.Values) pending.Push((value, level + 1));
                    break;
                case Items items:
                    foreach (var value in items.Values) pending.Push((value, level + 1));
                    break;
            }
        }
        return ports.Count == 0 ? result : new InputBlock(ports.ToArray(), result);
    }

    // Sockets have no order of calculation, so a default cannot depend on another one.
    private static void CheckConstant(Expr value, Token input)
    {
        switch (value)
        {
            case Number or Text: break;
            case Name name when Runtime.Constants.Contains(name.Id) || name.Id.StartsWith(':'): break;
            case Items list: foreach (var item in list.Values) CheckConstant(item, input); break;
            case Call { Target: Name { IsIdentifier: false } or Name { Id: "point" or "vector" } } call:
                foreach (var argument in call.Args) CheckConstant(argument, input);
                break;
            default:
                throw Error(input, $"The default of '{input.Text}' must be a fixed value such as 3000, 2m, \"A\" or (0, 0). Calculate the rest below the inputs");
        }
    }

    // A name and a value in a row are never valid, so "let x" and "for i" can only come from another language.
    private void CheckStatement()
    {
        var next = tokens[index + 1];
        bool value = next.Line == Current.Line && next.Kind is TokenKind.Name or TokenKind.Number or TokenKind.Text && next.Text is not ("and" or "or");
        if ((value || next.Text == "(" && Current.Text is "for" or "while" or "function" or "return")
            && Foreign.Statement(Current.Text, next.Text) is string help) throw Error(Current, help);
    }

    private List<(Token Name, Expr Value)> ReadBindings(HashSet<string> defined)
    {
        var bindings = new List<(Token Name, Expr Value)>();
        while (true)
        {
            if (Current.Text == "[" && tokens[closing[index] + 1].Text == "=")
            {
                Destructure(defined, bindings);
                continue;
            }
            if (!Identifier(Current.Text)) break;
            CheckStatement();
            if (tokens[index + 1].Text != "=") break;
            var name = Current;
            if (!defined.Add(name.Text)) throw Error(name, $"Duplicate binding '{name.Text}'");
            index += 2;
            plain |= name.Text == "_";
            if (Current.Text is "" or ";" or "}") throw Error(Current, $"Expected a value after '{name.Text} ='");
            bindings.Add((name, BindingValue()));
            EndBinding();
        }
        return bindings;
    }

    private void EndBinding()
    {
        if (!Take(";") && Current.Text is not ("" or "}") && Current.Line == tokens[index - 1].Line)
            throw Error(Current, "Expected a newline or ';' after binding");
    }

    // [low, high] = extent(xs) names the list, checks its length and then names its items.
    private void Destructure(HashSet<string> defined, List<(Token Name, Expr Value)> bindings)
    {
        var open = tokens[index++];
        var names = new List<Token>();
        do
        {
            var name = Current;
            ReadName();
            if (name.Text != "_" && !defined.Add(name.Text)) throw Error(name, $"Duplicate binding '{name.Text}'");
            names.Add(name);
        } while (Take(","));
        if (!Take("]")) throw Error(Current, "Expected ',' between names or ']', e.g. [low, high] = extent(xs)");
        index++;
        if (Current.Text is "" or ";" or "}") throw Error(Current, "Expected a list after '='");
        var list = Hidden();
        bindings.Add((open with { Text = list.Id }, new Call(Located(open, "[=]"), [Expression(), new Number(names.Count)])));
        for (int i = 0; i < names.Count; i++)
            if (names[i].Text != "_") bindings.Add((names[i], new Call(Located(names[i], "[]"), [list, new Number(i)])));
        EndBinding();
    }

    // Try multiline prefix negation first. If it swallowed the required
    // result, the newline ended a bare predicate binding instead. Remember
    // that decision so nested lambda blocks never retry the same split.
    private HashSet<int>? predicateAliases;
    private Expr BindingValue()
    {
        if (Current.Text != "not") return Expression();
        var next = tokens[index + 1];
        if (next.Line == Current.Line || next.Text is "" or "}" or ";" or "|>") return Expression();
        int start = index;
        bool declaration = Identifier(next.Text) && (tokens[index + 2].Text == "=" ||
            next.Text == "out" && tokens[index + 2].Text == "{");
        if (!declaration && predicateAliases?.Contains(start) != true)
        {
            var prefix = Expression();
            var end = Current.Text == ";" ? tokens[index + 1].Text : Current.Text;
            if (depth == 0 ? module || end != "" : end != "}") return prefix;
            (predicateAliases ??= []).Add(start);
            index = start;
        }
        return Located(tokens[index++]);
    }

    /// <summary>Whether evaluating this calls a function in any case, and not only in one branch or for some items.</summary>
    private static bool AlwaysCalls(Expr expr, string name) => expr switch
    {
        Let let => AlwaysCalls(let.Value, name) || let.Id != name && AlwaysCalls(let.Body, name),
        Call { Target: Name { Id: "if" or "and" or "or" or "try" } } call => AlwaysCalls(call.Args[0], name),
        Call call => call.Target is Name target && target.Id == name || AlwaysCalls(call.Target, name) || call.Args.Any(a => AlwaysCalls(a, name)),
        Items items => items.Values.Any(v => AlwaysCalls(v, name)),
        _ => false
    };

    private static readonly Comparer<Token> TokenOrder = Comparer<Token>.Create((a, b) => a.Position.CompareTo(b.Position));

    private Expr Bind(List<(Token Name, Expr Value)> bindings, Expr result)
    {
        for (int i = bindings.Count - 1; i >= 0; i--)
        {
            var (name, value) = bindings[i];
            bool recursive = false;
            if (value is Lambda)
            {
                int end = i + 1 < bindings.Count ? bindings[i + 1].Name.Position : Current.Position;
                for (int at = tokens.BinarySearch(name, TokenOrder) + 2; tokens[at].Position < end && !recursive; at++)
                    recursive = tokens[at].Text == name.Text;
            }
            // rec = (w, h) -> rec(origin, w, h) would never end, so there the name means the built-in function.
            if (recursive && Script.IsBuiltin(name.Text) && AlwaysCalls(((Lambda)value).Body, name.Text)) recursive = false;
            result = new Let(name.Text, value, result) { Recursive = recursive };
            declarations?.Add(result, [Located(bindings[i].Name)]);
        }
        return result;
    }

    private Expr LambdaBlock(string[] parameters)
    {
        var bindings = ReadBindings(new HashSet<string>(parameters, StringComparer.Ordinal));
        if (Current.Position >= syntheticStart && Take("}")) return Bind(bindings, new Number(0));
        if (Current.Text is "" or "}") throw Error(Current, "End the function block with a result expression");
        if (Current.Text is "in" or "out" && tokens[index + 1].Text == "{")
            throw Error(Current, "Port declarations belong at script level. End the function block with a result expression");
        var result = Expression();
        Take(";");
        if (!Take("}")) throw Error(Current, "Expected '}' after the function result");
        return Bind(bindings, result);
    }

    // Represent cache { ... } as an immediately invoked zero-arg lambda call
    // so hints, inference, completion, name checks and port edits stay transparent.
    private Expr CacheBlock()
    {
        var bindings = ReadBindings(new HashSet<string>(StringComparer.Ordinal));
        if (Current.Position >= syntheticStart && Take("}"))
            return new Call(new Lambda([], Bind(bindings, new Number(0))), []) { IsCache = true };
        if (Current.Text is "" or "}") throw Error(Current, "End the cache block with a result expression");
        if (Current.Text is "in" or "out" && tokens[index + 1].Text == "{")
            throw Error(Current, "Port declarations belong at script level. End the cache block with a result expression");
        var result = Expression();
        Take(";");
        if (!Take("}")) throw Error(Current, "Expected '}' after the cache expression");
        return new Call(new Lambda([], Bind(bindings, result)), []) { IsCache = true };
    }

    private Outputs ReadOutputs()
    {
        index += 2;
        var names = new HashSet<string>(StringComparer.Ordinal);
        var labels = new List<string>();
        List<OutputRename>? renames = null;
        HashSet<string>? previous = null;
        var sites = declarations == null ? null : new List<Name>();
        var values = new List<Expr>();
        do
        {
            var token = Current;
            if (!Identifier(token.Text)) throw Error(token, "Expected an output name, e.g. out { points: pts }");
            var label = ReadName();
            if (!names.Add(label)) throw Error(token, $"Duplicate output '{label}'");
            labels.Add(label);
            sites?.Add(Located(token));
            // A bare field reads the same name in the surrounding scope.
            if (Current.Text is "," or "}")
            {
                values.Add(Located(token));
                continue;
            }
            var start = Current;
            if (Take("from"))
            {
                var old = Current;
                var from = ReadName();
                previous ??= new(StringComparer.Ordinal);
                if (old.Line != start.Line || !previous.Add(from) || from == label)
                    throw Error(old, $"Invalid or repeated output rename from '{from}'");
                renames ??= [];
                renames.Add(new OutputRename(Located(token), from)
                    { Start = start.Position, End = old.Position + from.Length });
            }
            if (!Take(":")) throw Error(Current, $"Expected ':' after output '{label}'");
            if (Current.Text is "," or "}" or "") throw Error(Current, $"Expected a value for output '{label}'");
            values.Add(Expression());
        } while (Take(",") && Current.Text != "}");
        if (!Take("}")) throw Error(Current, "Expected ',' between outputs or '}' to close out");
        ValidateOutputRenames(names, renames);
        var output = new Outputs(labels.ToArray(), values.ToArray())
            { Renames = renames == null ? Array.Empty<OutputRename>() : renames.AsReadOnly() };
        declarations?.Add(output, sites!.ToArray());
        return output;
    }

    private static void ValidateOutputRenames(HashSet<string> names, List<OutputRename>? renames)
    {
        if (renames != null)
        {
            // A moved label can reappear only as an explicit destination, as in a swap.
            names.ExceptWith(renames.Select(p => p.Id));
            foreach (var port in renames)
                if (names.Contains(port.From))
                    throw new FormatException($"{port.Site.Location}: Output '{port.From}' is being renamed. Give it a different source with 'from' or remove it.");
        }
    }
}
