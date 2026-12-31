using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Slg;

public sealed partial class Parser
{
    internal readonly record struct Token(string Text, int Line, int Column, int Position = 0);
    internal static readonly Regex Lexeme = new(
        """\G(?:"(?:[^"\\\r\n]|\\[^\r\n])*"|[ \t]+|\r\n?|\n|//[^\r\n]*|[A-Za-z_][A-Za-z_0-9]*|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?[A-Za-z]*|\|>|->|==|!=|<=|>=|[-+*/%(),;.=<>{}:\[\]])""",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly List<Token> tokens = [];
    private readonly bool module;
    private int index;
    private int depth;
    private Token Current => tokens[index];

    private Parser(string source, bool module = false)
    {
        this.module = module;
        ArgumentNullException.ThrowIfNull(source);
        int line = 1, start = 0, pos = 0;
        var matches = Lexeme.EnumerateMatches(source.AsSpan());
        while (pos < source.Length)
        {
            var remaining = source.AsSpan(pos);
            string? suggestion = source[pos] switch
            {
                '=' when remaining.StartsWith("=>") => "Use '->' for a function, e.g. x -> x * 2",
                '&' when remaining.StartsWith("&&") => "Use 'and' instead of '&&'",
                '|' when remaining.StartsWith("||") => "Use 'or' instead of '||'",
                '^' => "Use pow(base, exponent) for powers, e.g. pow(x, 2)",
                _ => null
            };
            if (suggestion != null) throw Error(new("", line, pos - start + 1), suggestion);
            bool found = matches.MoveNext() && matches.Current.Index == pos;
            if (!found && source[pos] == '"')
                throw Error(new("\"", line, pos - start + 1), "Unterminated text literal. Close it with a double quote");
            if (!found)
                throw Error(new(source[pos].ToString(), line, pos - start + 1), $"Unexpected character '{source[pos]}'");
            var text = remaining[..matches.Current.Length];
            if (text[0] is '\n' or '\r')
            {
                line++;
                start = pos + text.Length;
            }
            else if (text[0] is not (' ' or '\t') && !text.StartsWith("//", StringComparison.Ordinal))
            {
                tokens.Add(new(text.ToString(), line, pos - start + 1, pos));
                if (tokens.Count > 16384)
                    throw Error(tokens[^1], "Too many tokens");
            }
            pos += text.Length;
        }
        tokens.Add(new("", line, pos - start + 1));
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
                ports.Add(new InputSpec(Located(site), type, from) { Start = start.Position, End = end });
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

    private List<(Token Name, Expr Value)> ReadBindings(HashSet<string> defined)
    {
        var bindings = new List<(Token Name, Expr Value)>();
        while (Identifier(Current.Text) && tokens[index + 1].Text == "=")
        {
            var name = Current;
            if (!defined.Add(name.Text)) throw Error(name, $"Duplicate binding '{name.Text}'");
            index += 2;
            if (Current.Text is "" or ";" or "}") throw Error(Current, $"Expected a value after '{name.Text} ='");
            bindings.Add((name, BindingValue()));
            if (!Take(";") && Current.Text is not ("" or "}") && Current.Line == tokens[index - 1].Line)
                throw Error(Current, "Expected a newline or ';' after binding");
        }
        return bindings;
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

    private Expr Bind(List<(Token Name, Expr Value)> bindings, Expr result)
    {
        for (int i = bindings.Count - 1; i >= 0; i--)
        {
            result = new Let(bindings[i].Name.Text, bindings[i].Value, result);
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

    private static int Precedence(string op) => op switch
    {
        "|>" => 1,
        "or" => 2,
        "and" => 3,
        "==" or "!=" => 4,
        "<" or "<=" or ">" or ">=" => 5,
        "+" or "-" => 6,
        "*" or "/" or "%" => 7,
        _ => 0
    };

    private Expr Expression(int min = 1, bool resultPipe = false)
    {
        if (++depth > 128 || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw Error(Current, "Too many nested expressions");
        Expr left;
        if (min == 1 && IsLambda())
        {
            var types = new List<string?>();
            var defaults = new List<Expr?>();
            string[] parameters;
            var sites = declarations == null ? null : new List<Name>();
            if (Take("("))
            {
                var names = new List<string>();
                if (!Take(")"))
                {
                    do
                    {
                        var token = Current;
                        var name = ReadName();
                        if (names.Contains(name)) throw Error(token, $"Duplicate parameter '{name}'");
                        names.Add(name);
                        sites?.Add(Located(token));
                        string? type = null;
                        if (Take(":"))
                        {
                            var typeToken = Current;
                            type = ReadName();
                            type = SlgTypes.Canonical(type);
                            if (!SlgTypes.Names.Contains(type))
                                throw Error(typeToken, $"Unknown parameter type '{type}'. Use a type such as Number, Point or Plane");
                        }
                        types.Add(type);
                        if (Take("=")) defaults.Add(Expression());
                        else if (defaults.Count > 0 && defaults[^1] != null)
                            throw Error(token, $"Required parameter '{name}' must precede optional parameters");
                        else defaults.Add(null);
                    } while (Take(","));
                    Expect(")");
                }
                parameters = names.ToArray();
            }
            else
            {
                sites?.Add(Located(Current));
                parameters = [ReadName()];
                types.Add(null);
                defaults.Add(null);
            }
            Expect("->");
            var body = Take("{") ? LambdaBlock(parameters) : Expression();
            left = new Lambda(parameters, body) { Types = types.ToArray(), Defaults = defaults.ToArray() };
            declarations?.Add(left, sites!.ToArray());
        }
        // "not a == b" reads as "not (a == b)" and stops before "and" / "or".
        // A bare "not" in map(items, not) is the same first-class predicate.
        else if (Current.Text == "not" && tokens[index + 1].Text is not ("" or ")" or "]" or "}" or "," or ";" or "|>"))
            left = new Call(Located(tokens[index++]), [Expression(4)]);
        else if (Take("-"))
        {
            // The operator must not resolve a user binding named "neg".
            var minus = tokens[index - 1];
            left = new Call(Located(minus, "-u"), [Expression(8)]) { Site = Located(minus) };
        }
        else if (Take("+")) left = Expression(8);
        else left = Postfix(Atom());

        while (Precedence(Current.Text) >= min)
        {
            var op = tokens[index++];
            if (op.Text == "|>")
            {
                if (Current.Text is "" or "." or ")" or "]" or "}" or "," or ";" or "|>")
                    throw Error(Current, "Expected a function after '|>', e.g. |> move(z)");
                var start = Current;
                if (resultPipe && start.Text == "out" && tokens[index + 1].Text == "(")
                {
                    left = ReadPipeOutput(left);
                    continue;
                }
                // Direction stages need a second pipe and a distance. Keep ordinary
                // calls such as |> sample().x on the normal postfix path.
                if (start.Text == ":" || Identifier(start.Text) && tokens[index + 1].Text == "."
                    && tokens[index + 2].Text is "x" or "y" or "z" && tokens[index + 3].Text == "|>")
                {
                    var direction = Postfix(Atom());
                    if (!Take("|>") || Current.Text is "" or "," or ")" or "]" or "}" or ";")
                        throw Error(Current, "Expected a distance after the direction, e.g. |> :Z |> 60mm");
                    left = new Call(Located(start, "move"), [left, direction, Expression(2)]) { IsPipe = true };
                    continue;
                }
                var target = Atom();
                Expr[] args = Current.Line == tokens[index - 1].Line && Take("(") ? Arguments(")") : [];
                left = Postfix(new Call(target, [left, .. args])
                {
                    IsPipe = true, Site = target as Name ?? Located(start, "pipe target")
                });
            }
            else
            {
                if (Current.Text is "" or ")" or "]" or "}" or "," or ";")
                    throw Error(Current, $"Expected a value after '{op.Text}'");
                left = new Call(Located(op), [left, Expression(Precedence(op.Text) + 1)]);
            }
        }
        depth--;
        return left;
    }

    private bool IsLambda()
    {
        if (Identifier(Current.Text)) return tokens[index + 1].Text == "->";
        if (Current.Text != "(") return false;
        // Defaults can contain nested calls and lambdas.
        int nesting = 1;
        for (int i = index + 1; i < tokens.Count - 1; i++)
        {
            if (tokens[i].Text == "(") nesting++;
            else if (tokens[i].Text == ")" && --nesting == 0) return tokens[i + 1].Text == "->";
        }
        return false;
    }

    private Expr Atom()
    {
        if (Take("("))
        {
            var value = Expression();
            Expect(")");
            return value;
        }
        if (Take("[")) return new Items(Arguments("]"));
        var token = Current;
        if (Take(":"))
        {
            if (Current.Text is not ("X" or "Y" or "Z")) throw Error(Current, "Expected a world axis :X, :Y or :Z");
            return Located(token, ":" + tokens[index++].Text);
        }
        if (token.Text.StartsWith('"'))
        {
            index++;
            try { return new Text(JsonSerializer.Deserialize<string>(token.Text)!); }
            catch (JsonException) { throw Error(token, @"Invalid text escape. Use \n, \t, \"" or \\"); }
        }
        if (token.Text == "cache" && tokens[index + 1].Text == "{")
        {
            index += 2;
            return CacheBlock();
        }
        if (Identifier(token.Text)) return Located(tokens[index++]);
        if (token.Text.Length == 0 || !(char.IsAsciiDigit(token.Text[0]) || token.Text[0] == '.'))
            throw Error(token, "Expected an expression");

        index++;
        int end = token.Text.Length;
        while (end > 0 && char.IsAsciiLetter(token.Text[end - 1])) end--;
        var unit = token.Text[end..];
        if (unit is not ("" or "mm" or "cm" or "m" or "deg" or "rad"))
            throw Error(token, $"Unknown unit '{unit}'");
        if (!double.TryParse(token.Text.AsSpan(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out var valueNumber)
            || !double.IsFinite(valueNumber))
            throw Error(token, $"Invalid number '{token.Text}'");
        return new Number(valueNumber, unit);
    }

    private Expr Postfix(Expr value)
    {
        while (true)
        {
            if (Current.Text == "[" && Current.Line == tokens[index - 1].Line)
                throw Error(Current, "Use at(items, index) for indexing, e.g. at(xs, 0)");
            if (Current.Line == tokens[index - 1].Line && Take("("))
            {
                var site = value as Name ?? Located(tokens[index - 1], "call");
                value = new Call(value, Arguments(")")) { Site = site };
            }
            else if (Take("."))
            {
                var token = Current;
                if (!Identifier(token.Text)) throw Error(token, "Expected a member name after '.', e.g. .center");
                value = new Call(Located(token, "." + ReadName()), [value]);
            }
            else return value;
        }
    }

    private Expr[] Arguments(string close)
    {
        if (Take(close)) return [];
        var args = new List<Expr>();
        do
        {
            if (Current.Text is "," or ")" or "]" or "}" or "")
                throw Error(Current, $"Expected a value or '{close}'");
            args.Add(Expression());
        } while (Take(",") && Current.Text != close);
        if (!Take(close)) throw Error(Current, $"Expected ',' between values or '{close}'");
        return args.ToArray();
    }
}
