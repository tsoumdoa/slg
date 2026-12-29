using System.Globalization;
using System.Text.RegularExpressions;

namespace Slg;

public sealed class Parser
{
    private readonly record struct Token(string Text, int Line, int Column);
    private static readonly Regex Lexeme = new(
        @"\G(?:[ \t]+|\r\n?|\n|//[^\r\n]*|[A-Za-z_][A-Za-z_0-9]*|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?[A-Za-z]*|\|>|->|==|!=|<=|>=|[-+*/%(),;.=<>{}:\[\]])",
        RegexOptions.CultureInvariant);

    private readonly List<Token> tokens = [];
    private int index;
    private int depth;
    private Token Current => tokens[index];

    private Parser(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        int line = 1, start = 0, pos = 0;
        while (pos < source.Length)
        {
            var match = Lexeme.Match(source, pos);
            if (!match.Success)
                throw Error(new(source[pos].ToString(), line, pos - start + 1), $"Unexpected character '{source[pos]}'");
            string text = match.Value;
            if (text[0] is '\n' or '\r')
            {
                line++;
                start = pos + text.Length;
            }
            else if (text[0] is not (' ' or '\t') && !text.StartsWith("//", StringComparison.Ordinal))
            {
                tokens.Add(new(text, line, pos - start + 1));
                if (tokens.Count > 16384)
                    throw Error(tokens[^1], "Too many tokens");
            }
            pos += text.Length;
        }
        tokens.Add(new("", line, pos - start + 1));
    }

    private static Exception Error(Token token, string message) =>
        new FormatException($"Line {token.Line}, column {token.Column}: {message}.");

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

    private Expr Program()
    {
        var bindings = new List<(string Id, Expr Value)>();
        var defined = new HashSet<string>(StringComparer.Ordinal);
        while (Identifier(Current.Text) && tokens[index + 1].Text == "=")
        {
            var name = Current;
            if (!defined.Add(name.Text)) throw Error(name, $"Duplicate binding '{name.Text}'");
            index += 2;
            bindings.Add((name.Text, Expression()));
            if (!Take(";") && Current.Text != "" && Current.Line == tokens[index - 1].Line)
                throw Error(Current, "Expected a newline or ';' after binding");
        }

        if (Current.Text == "") throw Error(Current, "Expected a result expression");
        var result = Current.Text == "out" && tokens[index + 1].Text == "{"
            ? ReadOutputs() : Expression();
        Take(";");
        if (Current.Text != "") throw Error(Current, $"Unexpected token '{Current.Text}'");
        for (int i = bindings.Count - 1; i >= 0; i--)
            result = new Let(bindings[i].Id, bindings[i].Value, result);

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
                    pending.Push((let.Value, level + 1));
                    pending.Push((let.Body, level + 1));
                    break;
                case Lambda lambda:
                    pending.Push((lambda.Body, level + 1));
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
        return result;
    }

    private Outputs ReadOutputs()
    {
        index += 2;
        var names = new HashSet<string>(StringComparer.Ordinal);
        var labels = new List<string>();
        var values = new List<Expr>();
        do
        {
            var token = Current;
            var label = ReadName();
            if (!names.Add(label)) throw Error(token, $"Duplicate output '{label}'");
            labels.Add(label);
            Expect(":");
            values.Add(Expression());
        } while (Take(",") && Current.Text != "}");
        Expect("}");
        return new Outputs(labels.ToArray(), values.ToArray());
    }

    private static int Precedence(string op) => op switch
    {
        "|>" => 1,
        "==" or "!=" => 2,
        "<" or "<=" or ">" or ">=" => 3,
        "+" or "-" => 4,
        "*" or "/" or "%" => 5,
        _ => 0
    };

    private Expr Expression(int min = 1)
    {
        if (++depth > 128) throw Error(Current, "Too many nested expressions");
        Expr left;
        if (min == 1 && IsLambda())
        {
            string[] parameters;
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
                    } while (Take(","));
                    Expect(")");
                }
                parameters = names.ToArray();
            }
            else parameters = [ReadName()];
            Expect("->");
            left = new Lambda(parameters, Expression());
        }
        else if (Take("-")) left = new Call(new Name("neg"), [Expression(6)]);
        else if (Take("+")) left = Expression(6);
        else left = Postfix(Atom());

        while (Precedence(Current.Text) >= min)
        {
            var op = tokens[index++].Text;
            if (op == "|>")
            {
                var target = Atom();
                Expr[] args = Current.Line == tokens[index - 1].Line && Take("(") ? Arguments(")") : [];
                left = Postfix(new Call(target, [left, .. args]));
            }
            else left = new Call(new Name(op), [left, Expression(Precedence(op) + 1)]);
        }
        depth--;
        return left;
    }

    private bool IsLambda()
    {
        if (Identifier(Current.Text)) return tokens[index + 1].Text == "->";
        if (Current.Text != "(") return false;
        int i = index + 1;
        if (tokens[i].Text != ")")
        {
            while (Identifier(tokens[i].Text))
            {
                i++;
                if (tokens[i].Text != ",") break;
                i++;
            }
        }
        return tokens[i].Text == ")" && tokens[i + 1].Text == "->";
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
        if (Identifier(token.Text)) return new Name(ReadName()) { Line = token.Line, Column = token.Column };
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
            if (Current.Line == tokens[index - 1].Line && Take("(")) value = new Call(value, Arguments(")"));
            else if (Take("."))
            {
                var token = Current;
                value = new Call(new Name("." + ReadName()) { Line = token.Line, Column = token.Column }, [value]);
            }
            else return value;
        }
    }

    private Expr[] Arguments(string close)
    {
        if (Take(close)) return [];
        var args = new List<Expr>();
        do args.Add(Expression()); while (Take(",") && Current.Text != close);
        Expect(close);
        return args.ToArray();
    }
}
