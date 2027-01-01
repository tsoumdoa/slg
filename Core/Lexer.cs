namespace Slg;

public enum TokenKind : byte
{
    Space, NewLine, Comment, Name, Number, Text, Color, Symbol,
    /// <summary>$"Room { up to the first value of interpolated text.</summary>
    TextStart,
    /// <summary>} of { between two values, including a format such as :0.00 before the brace.</summary>
    TextMiddle,
    /// <summary>} m2" after the last value.</summary>
    TextEnd,
    /// <summary>A character outside the language, or text without its closing quote.</summary>
    Unknown
}

/// <summary>Splits source into tokens for the parser, the formatter and the highlighter. Every character
/// belongs to exactly one token and no input is rejected, so it also works on unfinished drafts.</summary>
public ref struct Lexer
{
    private readonly ReadOnlySpan<char> source;
    private int position;
    // Bracket depth inside each open brace of interpolated text. Text can nest: $"{join(xs, $"{a}")}".
    private List<int>? holes;
    // After a value, a colon in interpolated text starts its format. Elsewhere it is an axis such as :Z.
    private bool operand;

    public Lexer(ReadOnlySpan<char> source) => this.source = source;

    public TokenKind Kind { get; private set; }
    public int Start { get; private set; }
    public readonly int Length => position - Start;

    /// <summary>Every token except spaces and line breaks.</summary>
    public static List<(TokenKind Kind, int Start, string Text)> Tokens(string source)
    {
        var tokens = new List<(TokenKind, int, string)>();
        var lexer = new Lexer(source);
        while (lexer.Next())
            if (lexer.Kind is not (TokenKind.Space or TokenKind.NewLine))
                tokens.Add((lexer.Kind, lexer.Start, source.Substring(lexer.Start, lexer.Length)));
        return tokens;
    }

    public bool Next()
    {
        if (position >= source.Length) return false;
        int start = Start = position;
        char c = source[start];
        if (c is ' ' or '\t')
        {
            while (Peek(0) is ' ' or '\t') position++;
            Kind = TokenKind.Space;
            return true;
        }
        if (c is '\n' or '\r')
        {
            position += c == '\r' && Peek(1) == '\n' ? 2 : 1;
            Kind = TokenKind.NewLine;
            // Text ends with its line, so a missing quote never recolors the rest of the script.
            holes?.Clear();
            operand = false;
            return true;
        }
        if (c == '/' && Peek(1) == '/')
        {
            while (position < source.Length && source[position] is not ('\n' or '\r')) position++;
            Kind = TokenKind.Comment;
            return true;
        }
        if (char.IsAsciiLetter(c) || c == '_')
        {
            while (char.IsAsciiLetterOrDigit(Peek(0)) || Peek(0) == '_') position++;
            Kind = TokenKind.Name;
            operand = source[start..position] is not ("and" or "or" or "not" or "if" or "then" or "else" or "by");
        }
        else if (char.IsAsciiDigit(c) || c == '.' && char.IsAsciiDigit(Peek(1)))
        {
            Number();
            Kind = TokenKind.Number;
            operand = true;
        }
        else if (c == '"')
        {
            position++;
            while (position < source.Length && source[position] is not ('"' or '\n' or '\r'))
                position += source[position] == '\\' && Peek(1) is not ('\n' or '\r' or '\0') ? 2 : 1;
            Kind = Peek(0) == '"' ? TokenKind.Text : TokenKind.Unknown;
            if (Kind == TokenKind.Text) position++;
            operand = true;
        }
        else if (c == '$' && Peek(1) == '"')
        {
            position += 2;
            Kind = Piece() switch { '{' => TokenKind.TextStart, '"' => TokenKind.Text, _ => TokenKind.Unknown };
            if (Kind == TokenKind.TextStart) (holes ??= []).Add(0);
        }
        else if (c == '#')
        {
            position++;
            while (char.IsAsciiLetterOrDigit(Peek(0))) position++;
            Kind = TokenKind.Color;
            operand = true;
        }
        else if (holes is { Count: > 0 } && holes[^1] == 0 && (c == '}' || c == ':' && operand))
        {
            if (c == ':')
                while (Peek(0) is not ('}' or '"' or '\n' or '\r' or '\0')) position++;
            if (Peek(0) == '}') position++;
            Kind = source[position - 1] != '}' ? TokenKind.Unknown
                : Piece() switch { '{' => TokenKind.TextMiddle, '"' => TokenKind.TextEnd, _ => TokenKind.Unknown };
            if (Kind != TokenKind.TextMiddle) holes.RemoveAt(holes.Count - 1);
        }
        else
        {
            char next = Peek(1);
            position += (c, next) is ('|', '>') or ('-', '>') or ('=', '=') or ('!', '=') or ('<', '=') or ('>', '=') or ('.', '.') ? 2 : 1;
            Kind = Length == 2 || c is '+' or '-' or '*' or '/' or '%' or '^' or '(' or ')' or '[' or ']' or '{' or '}'
                or ',' or ';' or ':' or '.' or '=' or '<' or '>' ? TokenKind.Symbol : TokenKind.Unknown;
            operand = c is ')' or ']' or '}';
            if (holes is { Count: > 0 } && Length == 1)
                holes[^1] += c is '(' or '[' or '{' ? 1 : operand ? -1 : 0;
        }
        return true;
    }

    private readonly char Peek(int ahead) => position + ahead < source.Length ? source[position + ahead] : '\0';

    // 1_000, 2.5e-3mm, .5tau. Two dots end a number, since 0..5 is a range.
    private void Number()
    {
        Digits();
        if (Peek(0) == '.' && Peek(1) != '.') { position++; Digits(); }
        if (Peek(0) is 'e' or 'E' && (char.IsAsciiDigit(Peek(1)) || Peek(1) is '+' or '-' && char.IsAsciiDigit(Peek(2))))
        {
            position += 2;
            Digits();
        }
        while (char.IsAsciiLetter(Peek(0))) position++;
    }

    private void Digits()
    {
        while (char.IsAsciiDigit(Peek(0)) || Peek(0) == '_' && position > Start && char.IsAsciiDigit(source[position - 1])
            && char.IsAsciiDigit(Peek(1))) position++;
    }

    // Literal text up to and including the next brace that opens a value or the closing quote.
    private char Piece()
    {
        operand = false;
        while (position < source.Length)
        {
            char c = source[position];
            if (c is '\n' or '\r') break;
            if (c == '\\' && Peek(1) is not ('\n' or '\r' or '\0') || c is '{' or '}' && Peek(1) == c) { position += 2; continue; }
            position++;
            if (c == '"') operand = true;
            if (c is '"' or '{') return c;
        }
        return '\0';
    }
}
