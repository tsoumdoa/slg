using System.Globalization;
using System.Text.Json;

namespace Slg;

// New forms become the calls, lambdas and bindings that exist, so evaluation, caching, inference and
// port edits need to know few of them. A call to a name that is not an identifier, such as ".." or
// "[]", is an operator. No script can define or hide it.
public sealed partial class Parser
{
    private const int Or = 2, Equality = 4, Comparison = 5, RangeLevel = 6, Unary = 9;

    private static int Precedence(string op) => op switch
    {
        "|>" => 1,
        "or" => Or,
        "and" => 3,
        "==" or "!=" => Equality,
        "<" or "<=" or ">" or ">=" => Comparison,
        ".." => RangeLevel,
        "+" or "-" => 7,
        "*" or "/" or "%" => 8,
        "^" => Unary,
        _ => 0
    };

    /// <summary>What "|> out(name)" means at the end of an expression.</summary>
    private enum Tail
    {
        None,
        /// <summary>It declares an output.</summary>
        Output,
        /// <summary>It belongs to the whole conditional, not to its last branch.</summary>
        Branch
    }

    private Expr Expression(int min = 1, Tail tail = Tail.None)
    {
        Nest();
        Expr left;
        if (min == 1 && IsLambda()) left = ReadLambda();
        // "not a == b" reads as "not (a == b)" and stops before "and" / "or".
        // A bare "not" in map(items, not) is the same first-class predicate.
        else if (Current.Text == "not" && tokens[index + 1].Text is not ("" or ")" or "]" or "}" or "," or ";" or "|>"))
            left = new Call(Located(tokens[index++]), [Expression(Equality)]);
        else if (Take("-"))
        {
            // The operator must not resolve a user binding named "neg".
            var minus = tokens[index - 1];
            left = new Call(Located(minus, "-u"), [Expression(Unary)]) { Site = Located(minus) };
        }
        else if (Take("+")) left = Expression(Unary);
        else left = Postfix(Atom(tail));

        while (Precedence(Current.Text) >= min)
        {
            if (tail == Tail.Branch && Current.Text == "|>" && tokens[index + 1].Text == "out" && tokens[index + 2].Text == "(") break;
            var op = tokens[index++];
            if (op.Text == "|>") { left = Stage(left, tail); continue; }
            if (op.Text == "..") { left = Range(op, left); continue; }
            if (Current.Text is "" or ")" or "]" or "}" or "," or ";")
                throw Error(Current, $"Expected a value after '{op.Text}'");
            left = op.Text is "<" or "<=" or ">" or ">=" ? Compare(left, op)
                // 2^3^2 is 2^(3^2).
                : new Call(Located(op), [left, Expression(op.Text == "^" ? Unary : Precedence(op.Text) + 1, tail)]);
        }
        depth--;
        return left;
    }

    private void Nest()
    {
        if (++depth > 128 || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw Error(Current, "Too many nested expressions");
    }

    // A value that is used twice but evaluated once gets a name that no script can write.
    private int hidden;
    private Name Hidden() => new($"${++hidden}");

    // 0 < x <= 10 is 0 < x and x <= 10.
    private Expr Compare(Expr left, Token op)
    {
        Nest();
        var right = Expression(RangeLevel);
        var next = Current;
        Expr result;
        if (next.Text is not ("<" or "<=" or ">" or ">=")) result = new Call(Located(op), [left, right]);
        else
        {
            index++;
            if (Current.Text is "" or ")" or "]" or "}" or "," or ";") throw Error(Current, $"Expected a value after '{next.Text}'");
            var shared = right is Name or Number ? null : Hidden();
            var middle = shared ?? right;
            result = new Call(Located(next, "and"), [new Call(Located(op), [left, middle]), Compare(middle, next)]);
            if (shared != null) result = new Let(shared.Id, right, result);
        }
        depth--;
        return result;
    }

    // One step of a pipe. It receives the value on its left as its first argument.
    private Expr Stage(Expr left, Tail tail)
    {
        if (Current.Text is "" or ")" or "]" or "}" or "," or ";" or "|>")
            throw Error(Current, "Expected a function after '|>', e.g. |> move(z)");
        var start = Current;
        if (Take(".")) return Postfix(Member(left) with { IsPipe = true });
        if (tail == Tail.Output && start.Text == "out" && tokens[index + 1].Text == "(") return ReadPipeOutput(left);
        if (Places())
        {
            var outer = place;
            place = left is Number || left is Name { Id: ['$', ..] } ? left : Hidden();
            var body = Expression(Or, tail);
            var placed = place;
            place = outer;
            return ReferenceEquals(placed, left) ? body : new Let(((Name)placed).Id, left, body);
        }
        // Direction stages need a second pipe and a distance. Keep ordinary
        // calls such as |> sample().x on the normal postfix path.
        if (start.Text == ":" || Identifier(start.Text) && tokens[index + 1].Text == "."
            && tokens[index + 2].Text is "x" or "y" or "z" && tokens[index + 3].Text == "|>")
        {
            var direction = Postfix(Atom());
            if (!Take("|>") || Current.Text is "" or "," or ")" or "]" or "}" or ";")
                throw Error(Current, "Expected a distance after the direction, e.g. |> :Z |> 60mm");
            return new Call(Located(start, "move"), [left, direction, Expression(Or)]) { IsPipe = true };
        }
        var target = Atom();
        Expr[] args = Current.Line == tokens[index - 1].Line && Take("(") ? Arguments(target, 1) : [];
        return Postfix(new Call(target, [left, .. args])
        {
            IsPipe = true, Site = target as Name ?? Located(start, "pipe target")
        });
    }

    // What _ stands for in the current stage.
    private Expr? place;
    // _ names a parameter or a binding here, as in _ -> 1, so it is no placeholder.
    private bool plain;

    /// <summary>Whether the stage ahead has a _ of its own, outside a function and outside a pipe inside it.</summary>
    private bool Places()
    {
        if (plain || !placeholders) return false;
        return Find(index, tokens.Count - 1, 0);

        bool Find(int from, int to, int level)
        {
            int conditions = 0;
            for (int i = from; i < to; i++)
            {
                var token = tokens[i];
                // A new statement, or a word such as "then" that belongs to a form around the pipe.
                if (level == 0 && i > from && tokens[i - 1].IsValue && Begins(i) && (conditions == 0 || token.Text is not ("then" or "else"))) return false;
                if (token.Text == "if") conditions++;
                if (token.Text == "else") conditions--;
                if (level == 0 && token.Text is "," or ";" or "|>" or ")" or "]" or "}" || level == 0 && token.Kind is TokenKind.TextMiddle or TokenKind.TextEnd) return false;
                bool function = token.Text == "->";
                if (function || token.Text == "|>")
                {
                    while (i + 1 < to && tokens[i + 1].Text != "," && (level > 0 || tokens[i + 1].Text is not (")" or "]" or "}" or ";" or "|>")))
                        for (i++; closing[i] > 0; ) i = closing[i];
                    continue;
                }
                if (token.Text == "_" && tokens[i + 1].Text != "->") return true;
                if (token.Text == "(" && tokens[closing[i] + 1].Text == "->") i = closing[i];
                // Interpolated text has several pairs in a row.
                for (; closing[i] > 0; i = closing[i])
                    if (level < 128 && Find(i + 1, closing[i], level + 1)) return true;
            }
            return false;
        }

        bool Begins(int i) => tokens[i - 1].Text is not ("if" or "then" or "else" or "by") && tokens[i].Kind switch
        {
            TokenKind.Name => tokens[i].Text is not ("and" or "or" or "by"),
            TokenKind.Symbol => tokens[i].Text is "(" or "[" or "{" && tokens[i].Line != tokens[i - 1].Line,
            TokenKind.TextMiddle or TokenKind.TextEnd => false,
            _ => true
        };
    }

    // xs[2..] ends with the list. Only an index can leave out the end, so its reader takes this back.
    private Call? openRange;

    private Call Range(Token op, Expr start)
    {
        // xs[.. by 2] has a step and no end. In xs[..by] the name "by" is the end.
        bool open = Current.Text == "]" || Current.Text == "by" && tokens[index + 1].Kind is TokenKind.Number or TokenKind.Name;
        if (!open && Current.Text is "" or ")" or "}" or "," or ";") throw Error(Current, "Expected the end of the range, e.g. 0..10");
        Expr[] bounds = [start, open ? new Number(double.PositiveInfinity) : Expression(RangeLevel + 1)];
        if (Current.Text == "by" && Current.Line == tokens[index - 1].Line)
        {
            Word();
            if (Current.Text is "" or ")" or "]" or "}" or "," or ";") throw Error(Current, "Expected a step after 'by', e.g. 0..1 by 0.25");
            bounds = [.. bounds, Expression(RangeLevel + 1)];
        }
        if (Current.Text == "..") throw Error(Current, "A range has one start and one end. Set the step with 'by', e.g. 0..10 by 2");
        var range = new Call(Located(op), bounds);
        if (open) openRange = range;
        return range;
    }

    private void CheckOpenRange()
    {
        if (openRange?.Target is Name op)
            throw Error(new("", op.Line, op.Column + 2), "Expected the end of the range, e.g. 0..10");
    }

    private bool IsLambda()
    {
        if (Current.Kind == TokenKind.Name) return tokens[index + 1].Text == "->";
        return Current.Text == "(" && closing[index] is > 0 and int close && tokens[close + 1].Text == "->";
    }

    private Lambda ReadLambda()
    {
        var types = new List<string?>();
        var defaults = new List<Expr?>();
        string[] parameters;
        // The item and the placeholder of the code around a function mean nothing inside it.
        var (outerItem, outerPlace, outerPlain) = (item, place, plain);
        (item, place) = (null, null);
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
        plain |= parameters.Contains("_");
        var body = Take("{") ? LambdaBlock(parameters) : Expression();
        CheckItem();
        (item, place, plain) = (outerItem, outerPlace, outerPlain);
        var lambda = new Lambda(parameters, body) { Types = types.ToArray(), Defaults = defaults.ToArray() };
        declarations?.Add(lambda, sites!.ToArray());
        return lambda;
    }

    // The last value in parentheses. [(0..3), 4] keeps the range as a list of its own.
    private Expr? grouped;

    private Expr Atom(Tail tail = Tail.None)
    {
        var token = Current;
        if (Take("("))
        {
            var value = Expression();
            if (Current.Text == ",") return Point(token, value);
            Expect(")");
            return grouped = value;
        }
        if (Take("[")) return List();
        if (Take(":"))
        {
            if (Current.Text is not ("X" or "Y" or "Z")) throw Error(Current, "Expected a world axis :X, :Y or :Z");
            return Located(token, ":" + tokens[index++].Text);
        }
        if (token.Kind is TokenKind.Text or TokenKind.TextStart) return ReadText();
        if (token.Kind == TokenKind.Color) return Color();
        if (token.Text == "cache" && tokens[index + 1].Text == "{")
        {
            index += 2;
            return CacheBlock();
        }
        if (token.Text == "if" && IsConditional()) return Conditional(tail);
        if (token.Text == "_" && place != null)
        {
            index++;
            return place is Name shared ? shared with { Line = token.Line, Column = token.Column } : place;
        }
        if (token.Kind == TokenKind.Name) return Located(tokens[index++]);
        if (Take("."))
        {
            item ??= token;
            return Member(new Name(Item));
        }
        if (token.Kind != TokenKind.Number)
            throw Error(token, token.Text == "=" && index > 0 && Precedence(tokens[index - 1].Text) > 0
                ? "A name keeps its value. Give the new value a new name" : "Expected an expression");

        index++;
        int end = token.Text.Length;
        while (end > 0 && char.IsAsciiLetter(token.Text[end - 1])) end--;
        var unit = token.Text[end..];
        if (Number.Scale(unit, 1) == null)
            throw Error(token, $"Unknown unit '{unit}'. Use {Number.Units.Replace(" ", ", ")}, or write {token.Text[..end]} * {unit} to multiply");
        if (!double.TryParse(token.Text[..end].Replace("_", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            || !double.IsFinite(number))
            throw Error(token, $"Invalid number '{token.Text}'");
        return new Number(number, unit);
    }

    // (1, 2, 3) is point(1, 2, 3).
    private Call Point(Token open, Expr first)
    {
        var values = new List<Expr> { first };
        while (Take(",")) values.Add(Expression());
        if (!Take(")")) throw Error(Current, "Expected ',' between coordinates or ')'");
        if (values.Count > 3) throw Error(open, "A point has two or three coordinates. Use [ ] for a list");
        return new Call(Located(open, "point"), values.ToArray());
    }

    // In sort_by(.z) the dot is the item, as in it -> it.z. The nearest argument around it that takes
    // a function becomes that function. Until then this is the first dot without one.
    private Token? item;
    private const string Item = "$it";

    private void CheckItem()
    {
        if (item is not Token dot) return;
        string member = "." + tokens[tokens.FindIndex(t => t.Position == dot.Position) + 1].Text;
        throw Error(dot, $"'{member}' needs something in front of it. Only an argument that takes a function can start with a dot. Write p -> p{member} here");
    }

    private Call Member(Expr value)
    {
        var token = Current;
        if (!Identifier(token.Text)) throw Error(token, "Expected a member name after '.', e.g. .center");
        return new Call(Located(token, "." + ReadName()), [value]);
    }

    // if(c, a, b) is a function call. Only after a space can a list in parentheses be a point that is compared.
    private bool IsConditional()
    {
        var next = tokens[index + 1];
        if (next.Text != "(") return next.Kind is not TokenKind.Symbol and not TokenKind.TextEnd and not TokenKind.TextMiddle
            && next.Text is not ("and" or "or" or "then" or "else") || next.Text is "[" or "-" or "+" or "." or ":";
        bool list = false;
        int close = closing[index + 1];
        for (int i = index + 2; i < close && !list; i++)
        {
            while (closing[i] > 0) i = closing[i];
            list = tokens[i].Text == ",";
        }
        if (list && (next.Position == Current.End || tokens[close + 1].Text == "then")) return false;
        for (int i = index + 1; ; i++)
        {
            if (closing[i] > 0)
            {
                while (closing[i] > 0) i = closing[i];
                continue;
            }
            if (tokens[i].Text == "then") return tokens[i + 1].Text is not ("=" or "->");
            if (tokens[i].Text is "" or "," or ";" or "=" or "if" or "else" or ")" or "]" or "}" || tokens[i].Kind is TokenKind.TextMiddle or TokenKind.TextEnd)
                // if (x > 0) x else y lacks only its "then".
                return !list && next.Position != Current.End;
        }
    }

    // if c then a else b is the same call as if(c, a, b).
    private Call Conditional(Tail tail)
    {
        int start = index;
        Word();
        var site = Located(tokens[start]);
        var condition = Expression();
        // The editor analyzes a draft up to the caret, where the branches are still missing.
        if (Current.Position >= syntheticStart) return new Call(site, [condition, new Number(0), new Number(0)]);
        int then = index;
        if (Current.Text == "=") throw Error(Current, "Use '==' to compare");
        if (Current.Text != "then") throw Error(Current, "Expected 'then' after the condition, e.g. if x > 0 then x else 0");
        Word();
        var yes = Expression();
        if (Current.Position >= syntheticStart) return new Call(site, [condition, yes, new Number(0)]);
        int otherwise = index;
        if (Current.Text == "elif") throw Error(Current, "Use 'else if' instead of 'elif'");
        if (Current.Text != "else") throw Error(Current, "Expected 'else'. An if always gives a value, e.g. if x > 0 then x else 0");
        Word();
        var no = Expression(1, tail == Tail.None ? Tail.None : Tail.Branch);
        layout?.Conditionals.Add(start, (then, otherwise, index - 1));
        return new Call(site, [condition, yes, no]);
    }

    // #ff8800cc has its alpha last.
    private Call Color()
    {
        var token = tokens[index++];
        string hex = token.Text[1..];
        if (hex.Length is not (3 or 6 or 8) || !hex.All(char.IsAsciiHexDigit))
            throw Error(token, "A color has 3, 6 or 8 digits from 0 to f, e.g. #f80 or #ff8800");
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => new string(c, 2)));
        if (hex.Length == 6) hex += "ff";
        return new Call(Located(token, "#"), Enumerable.Range(0, 4)
            .Select(i => (Expr)new Number(Convert.ToInt32(hex.Substring(i * 2, 2), 16))).ToArray());
    }

    // $"Room {n:0.0} m" becomes $("Room ", n, "0.0", " m"): texts with a value and its format between them.
    private Expr ReadText()
    {
        var token = tokens[index++];
        if (token.Text[0] == '"') return new Text(Unescape(token, token.Text[1..^1]));
        var parts = new List<Expr> { new Text(Plain(token, token.Text[2..^1])) };
        if (token.Kind == TokenKind.Text) return parts[0];
        do
        {
            if (Current.Kind is TokenKind.TextMiddle or TokenKind.TextEnd) throw Error(Current, "Expected a value between { and }. Write {{ for a brace in the text");
            parts.Add(Expression());
            var piece = Current;
            if (piece.Kind is not (TokenKind.TextMiddle or TokenKind.TextEnd)) throw Error(piece, "Expected '}' after the value in the text");
            index++;
            int brace = piece.Text.IndexOf('}');
            parts.Add(new Text(piece.Text[0] == ':' ? piece.Text[1..brace] : ""));
            parts.Add(new Text(Plain(piece, piece.Text[(brace + 1)..^1])));
        } while (tokens[index - 1].Kind == TokenKind.TextMiddle);
        return new Call(Located(token, "$"), parts.ToArray());
    }

    private static string Plain(Token token, string literal)
    {
        string text = Unescape(token, literal.Replace("{{", "{").Replace("}}", "\\u007d"));
        return !literal.Replace("}}", "").Contains('}') ? text : throw Error(token, "Write }} for a brace in the text");
    }

    private static string Unescape(Token token, string literal)
    {
        try { return JsonSerializer.Deserialize<string>($"\"{literal}\"")!; }
        catch (JsonException) { throw Error(token, @"Invalid text escape. Use \n, \t, \"" or \\"); }
    }

    private Expr Postfix(Expr value)
    {
        while (true)
        {
            if (Current.Text == "[" && Current.Line == tokens[index - 1].Line)
            {
                if (Current.Position != tokens[index - 1].End)
                    throw Error(Current, "Remove the space before '[' to read an item, e.g. xs[0]");
                value = Index(value);
            }
            else if (Current.Line == tokens[index - 1].Line && Take("("))
            {
                var site = value as Name ?? Located(tokens[index - 1], "call");
                value = new Call(value, Arguments(value, 0)) { Site = site };
            }
            else if (Take(".")) value = Member(value);
            else return value;
        }
    }

    // xs[0] reads one item. xs[1..3] takes a slice, which has its own meaning for negative and missing ends.
    private Call Index(Expr source)
    {
        layout?.Joined.Add(index);
        var site = Located(tokens[index++], "[]");
        var outer = openRange;
        openRange = null;
        Expr at;
        if (Current.Text == "..") at = Range(tokens[index++], new Number(0));
        else if (Current.Text == "]") throw Error(Current, "Expected an index, e.g. xs[0] or xs[1..3]");
        else at = Expression();
        if (!ReferenceEquals(at, openRange)) CheckOpenRange();
        openRange = outer;
        if (!Take("]")) throw Error(Current, "Expected ']' after the index");
        return new Call(site, at is Call { Target: Name { Id: ".." } } slice && !ReferenceEquals(at, grouped)
            ? [source, .. slice.Args] : [source, at]);
    }

    // [..xs, 1, 0..3] adds the items of xs and the numbers of the range.
    private Items List()
    {
        var values = new List<Expr>();
        bool spreads = false;
        while (!Take("]"))
        {
            if (Current.Text is "," or ")" or "}" or "") throw Error(Current, "Expected a value or ']'");
            var site = Current;
            bool spread = Take("..");
            var value = Expression();
            CheckOpenRange();
            if (!spread && value is Call { Target: Name { Id: ".." } range } && !ReferenceEquals(value, grouped))
                (spread, site) = (true, new("", range.Line, range.Column));
            spreads |= spread;
            values.Add(spread ? new Call(Located(site, "..."), [value]) : value);
            if (!Take(",") && Current.Text != "]") throw Error(Current, Current.Text == ";" ? Commas : "Expected ',' between values or ']'");
        }
        return new Items(values.ToArray()) { Spreads = spreads };
    }

    private const string Commas = "Use ',' between values. ';' ends a statement";

    /// <param name="offset">How many arguments a pipe has supplied.</param>
    private Expr[] Arguments(Expr function, int offset)
    {
        if (Take(")")) return [];
        var args = new List<Expr>();
        do
        {
            if (Current.Text is "," or ")" or "]" or "}" or "") throw Error(Current, "Expected a value or ')'");
            var outer = item;
            item = null;
            var value = Expression();
            if (item != null && function is Name op && Call.IsCallback(op.Id, args.Count + offset))
            {
                value = new Lambda([Item], value);
                item = null;
            }
            item = outer ?? item;
            args.Add(value);
        } while (Take(",") && Current.Text != ")");
        if (!Take(")")) throw Error(Current, Current.Text == ";" ? Commas : "Expected ',' between values or ')'");
        return args.ToArray();
    }

    // Words such as "by" are names everywhere except where a form expects them.
    private void Word()
    {
        layout?.Words.Add(index);
        index++;
    }

    /// <summary>What the formatter needs to know about tokens beyond their text.</summary>
    internal sealed class Layout
    {
        /// <summary>Names that are part of a form, such as "by".</summary>
        internal HashSet<int> Words { get; } = [];
        /// <summary>Brackets of an index, which touch the value before them.</summary>
        internal HashSet<int> Joined { get; } = [];
        /// <summary>For the "if" of each conditional its "then", its "else" and its last token.</summary>
        internal Dictionary<int, (int Then, int Else, int End)> Conditionals { get; } = [];
    }

    private Layout? layout;
    internal static (List<Token> Tokens, Layout Layout) ParseForFormat(string source)
    {
        var parser = new Parser(source) { layout = new() };
        parser.Program();
        return (parser.tokens, parser.layout);
    }
}
